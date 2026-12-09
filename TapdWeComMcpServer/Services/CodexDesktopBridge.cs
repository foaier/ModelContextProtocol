using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace TapdWeComMcpServer.Services;

/// <summary>
/// 通过本机 Chromium DevTools Protocol（CDP）端点，向已有的 Codex Desktop 会话发送消息。
/// </summary>
public sealed class CodexDesktopBridge
{
    /// <summary>用于请求本机 DevTools 页面列表的 HTTP 客户端。</summary>
    private readonly HttpClient _httpClient;

    /// <summary>经过回环地址校验的 DevTools HTTP 基础地址。</summary>
    private readonly Uri _devToolsBaseUri;

    /// <summary>要唤醒的 Codex Desktop 会话 UUID。</summary>
    private readonly string _threadId;

    /// <summary>记录 CDP 连接与会话激活过程的日志对象。</summary>
    private readonly ILogger<CodexDesktopBridge> _logger;

    /// <summary>
    /// 读取桌面调试端点和目标会话，并拒绝非本机的调试地址
    /// </summary>
    /// <param name="httpClient">用于查询 DevTools 页面列表的 HTTP 客户端。</param>
    /// <param name="configuration">包含 <c>CodexDesktop:DevToolsUrl</c> 和 <c>CodexDesktop:ThreadId</c> 的配置。</param>
    /// <param name="logger">用于记录桥接状态的日志对象。</param>
    public CodexDesktopBridge(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<CodexDesktopBridge> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _threadId = configuration["CodexDesktop:ThreadId"]?.Trim() ?? string.Empty;

        var endpoint = configuration["CodexDesktop:DevToolsUrl"] ?? "http://127.0.0.1:9229";
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out _devToolsBaseUri!) ||
            _devToolsBaseUri.Scheme != Uri.UriSchemeHttp ||
            !_devToolsBaseUri.IsLoopback)
        {
            throw new InvalidOperationException(
                "CodexDesktop:DevToolsUrl 必须是本机回环 HTTP 地址，例如 http://127.0.0.1:9229。");
        }
    }

    /// <summary>
    /// 把消息提交到配置的 Codex Desktop 会话
    /// </summary>
    /// <param name="message">要作为新一轮任务提交的文本。</param>
    /// <param name="cancellationToken">调用方取消令牌；整个 CDP 操作最多等待 20 秒。</param>
    /// <exception cref="ArgumentException">消息为空时抛出。</exception>
    /// <exception cref="InvalidOperationException">会话配置无效、页面未找到、会话繁忙或输入框不可用时抛出。</exception>
    public async Task WakeAsync(string message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("要提交给 Codex Desktop 的消息不能为空。", nameof(message));
        }

        if (!Guid.TryParseExact(_threadId, "D", out _))
        {
            throw new InvalidOperationException(
                "CodexDesktop:ThreadId 必须是已有 Codex Desktop 会话的 UUID。");
        }

        // 限制本机调试端点的等待时间，避免企微被动回复一直挂起。
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(20));
        var operationToken = timeoutSource.Token;

        // 从 DevTools 获取页面列表，只连接 Codex Desktop 的 app:// 页面目标。
        var targetsUri = new Uri(_devToolsBaseUri, "/json/list");
        using var response = await _httpClient.GetAsync(targetsUri, operationToken);
        response.EnsureSuccessStatusCode();

        await using var responseStream = await response.Content.ReadAsStreamAsync(operationToken);
        using var targets = await JsonDocument.ParseAsync(responseStream, cancellationToken: operationToken);

        // 按页面类型和 app:// 协议筛掉 DevTools 自身页面及其他窗口。
        var page = targets.RootElement.EnumerateArray()
            .FirstOrDefault(target =>
                target.TryGetProperty("type", out var type) && type.GetString() == "page" &&
                target.TryGetProperty("url", out var url) && url.GetString()?.StartsWith("app://", StringComparison.OrdinalIgnoreCase) == true);

        if (page.ValueKind == JsonValueKind.Undefined ||
            !page.TryGetProperty("webSocketDebuggerUrl", out var webSocketUrlElement) ||
            !Uri.TryCreate(webSocketUrlElement.GetString(), UriKind.Absolute, out var webSocketUri) ||
            webSocketUri.Scheme != "ws" || !webSocketUri.IsLoopback)
        {
            throw new InvalidOperationException(
                "没有找到 Codex Desktop 页面目标。请启动已开放本机 DevTools 端点的 Codex Desktop。");
        }

        // CDP 使用 WebSocket 收发 JSON 命令；所有连接都限制在本机回环地址。
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(webSocketUri, operationToken);
        var cdp = new CdpConnection(socket);

        // 开启页面脚本执行域，并确保页面允许接收后续模拟输入。
        await cdp.CallAsync("Runtime.enable", new { }, operationToken);
        await cdp.CallAsync("Input.setIgnoreInputEvents", new { ignore = false }, operationToken);

        // 激活指定会话，并等待侧边栏标记该会话为当前会话。
        var threadIdJson = JsonSerializer.Serialize(_threadId);
        var activateExpression = "new Promise((resolve) => {" +
            $"const threadId = {threadIdJson};" +
            "const selector = '[data-app-action-sidebar-thread-id=\"local:' + CSS.escape(threadId) + '\"]';" +
            "const row = document.querySelector(selector);" +
            "if (!row) return resolve({ ok: false, reason: 'thread_row_not_found', threadId });" +
            "row.scrollIntoView({ block: 'center', inline: 'nearest' }); row.click();" +
            "const startedAt = Date.now();" +
            "const timer = setInterval(() => {" +
            "const current = document.querySelector(selector);" +
            "if (current?.getAttribute('data-app-action-sidebar-thread-active') === 'true') {" +
            "clearInterval(timer); resolve({ ok: true, threadId }); return; }" +
            "if (Date.now() - startedAt > 5000) {" +
            "clearInterval(timer); resolve({ ok: false, reason: 'thread_activation_timeout', threadId }); }" +
            "}, 100); })";

        // activation 脚本返回结构化状态；出错时在 C# 侧转换成可读异常。
        var activation = await cdp.EvaluateAsync(activateExpression, awaitPromise: true, operationToken);
        EnsureOk(activation, "无法激活配置的 Codex Desktop 会话");
        await Task.Delay(TimeSpan.FromMilliseconds(250), operationToken);

        // 找到输入框；若当前轮仍在运行，则不打断任务，也不向输入框塞入新消息。
        var composerExpression = "(() => {" +
            "const input = document.querySelector('.ProseMirror[contenteditable=\"true\"], .ProseMirror');" +
            "const stopLabels = new Set(['停止', 'Stop']);" +
            "const stopButton = [...document.querySelectorAll('button')].find(button => stopLabels.has(button.getAttribute('aria-label')));" +
            "if (!input) return { ok: false, reason: 'composer_not_found' };" +
            "if (stopButton) return { ok: false, reason: 'turn_active_stop_button_visible' };" +
            "const rect = input.getBoundingClientRect();" +
            "return { ok: true, rect: { x: rect.x, y: rect.y, width: rect.width, height: rect.height } }; })()";

        var composer = await cdp.EvaluateAsync(composerExpression, awaitPromise: false, operationToken);
        EnsureOk(composer, "Codex Desktop 正忙，或找不到消息输入框");

        // 取得输入框屏幕位置，后续通过 CDP 鼠标事件把焦点放到编辑器里。
        var rect = composer.GetProperty("rect");
        var x = (int)Math.Floor(rect.GetProperty("x").GetDouble() + Math.Min(rect.GetProperty("width").GetDouble() - 8, 24));
        var y = (int)Math.Floor(rect.GetProperty("y").GetDouble() + Math.Min(rect.GetProperty("height").GetDouble() - 8, 20));
        await cdp.CallAsync("Input.dispatchMouseEvent", new { type = "mousePressed", x, y, button = "left", clickCount = 1 }, operationToken);
        await cdp.CallAsync("Input.dispatchMouseEvent", new { type = "mouseReleased", x, y, button = "left", clickCount = 1 }, operationToken);

        // 清空输入框后填入企微消息。macOS 使用 Command+A，其他平台使用 Ctrl+A。
        var selectAllModifier = RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? 4 : 2;
        var isMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
        await DispatchKeyAsync(cdp, "rawKeyDown", "a", "KeyA", 65, isMac ? 0 : 65, selectAllModifier, operationToken);
        await DispatchKeyAsync(cdp, "keyUp", "a", "KeyA", 65, isMac ? 0 : 65, selectAllModifier, operationToken);
        await DispatchKeyAsync(cdp, "rawKeyDown", "Backspace", "Backspace", 8, isMac ? 51 : 8, 0, operationToken);
        await DispatchKeyAsync(cdp, "keyUp", "Backspace", "Backspace", 8, isMac ? 51 : 8, 0, operationToken);
        await cdp.CallAsync("Input.insertText", new { text = message }, operationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(150), operationToken);
        await DispatchKeyAsync(cdp, "rawKeyDown", "Enter", "Enter", 13, isMac ? 36 : 13, 0, operationToken);
        await DispatchKeyAsync(cdp, "keyUp", "Enter", "Enter", 13, isMac ? 36 : 13, 0, operationToken);

        _logger.LogInformation("已将企微任务提交到 Codex Desktop 会话 {ThreadId}。", _threadId);
    }

    /// <summary>
    /// 向 DevTools 发送一组键盘按下或抬起事件
    /// </summary>
    /// <param name="cdp">当前页面的 CDP 连接。</param>
    /// <param name="type">事件类型，例如 <c>rawKeyDown</c> 或 <c>keyUp</c>。</param>
    /// <param name="key">逻辑按键名称。</param>
    /// <param name="code">物理按键代码。</param>
    /// <param name="virtualKeyCode">Windows 虚拟键码。</param>
    /// <param name="nativeVirtualKeyCode">当前平台使用的原生键码。</param>
    /// <param name="modifiers">修饰键掩码，例如 Ctrl 或 Command。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static async Task DispatchKeyAsync(
        CdpConnection cdp,
        string type,
        string key,
        string code,
        int virtualKeyCode,
        int nativeVirtualKeyCode,
        int modifiers,
        CancellationToken cancellationToken)
    {
        await cdp.CallAsync("Input.dispatchKeyEvent", new
        {
            type,
            key,
            code,
            modifiers,
            windowsVirtualKeyCode = virtualKeyCode,
            nativeVirtualKeyCode
        }, cancellationToken);
    }

    /// <summary>
    /// 检查页面脚本返回的 <c>ok</c> 字段，并把失败原因转换为异常
    /// </summary>
    /// <param name="value">页面脚本返回的 JSON 对象。</param>
    /// <param name="message">未提供具体失败原因时使用的默认错误说明。</param>
    private static void EnsureOk(JsonElement value, string message)
    {
        if (value.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
        {
            return;
        }

        var reason = value.TryGetProperty("reason", out var reasonElement)
            ? reasonElement.GetString()
            : null;
        throw new InvalidOperationException(string.IsNullOrWhiteSpace(reason) ? message : $"{message}: {reason}");
    }

    /// <summary>
    /// 封装一个 WebSocket CDP 连接，并按请求编号匹配命令响应
    /// </summary>
    private sealed class CdpConnection(ClientWebSocket socket)
    {
        /// <summary>当前连接已发送的最后一个命令编号。</summary>
        private int _nextId;

        /// <summary>发送 CDP 命令，并等待对应编号的响应帧。</summary>
        /// <param name="method">CDP 方法名，例如 <c>Runtime.evaluate</c>。</param>
        /// <param name="parameters">该 CDP 方法的参数对象。</param>
        /// <param name="cancellationToken">等待响应时使用的取消令牌。</param>
        /// <returns>响应中的 <c>result</c> JSON 对象。</returns>
        public async Task<JsonElement> CallAsync(string method, object parameters, CancellationToken cancellationToken)
        {
            var id = Interlocked.Increment(ref _nextId);
            var request = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters });
            await socket.SendAsync(request, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);

            // CDP 也会主动推送事件。这里只返回当前命令编号对应的响应帧。
            while (true)
            {
                using var message = new MemoryStream();
                var buffer = new byte[8192];
                ValueWebSocketReceiveResult receiveResult;
                do
                {
                    receiveResult = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                    if (receiveResult.MessageType == WebSocketMessageType.Close)
                    {
                        throw new WebSocketException("Codex Desktop 已关闭 DevTools 连接。");
                    }

                    message.Write(buffer, 0, receiveResult.Count);
                }
                while (!receiveResult.EndOfMessage);

                using var payload = JsonDocument.Parse(message.ToArray());
                var root = payload.RootElement;
                // 忽略没有请求编号的 CDP 事件，以及其他请求的响应。
                if (!root.TryGetProperty("id", out var responseId) || responseId.GetInt32() != id)
                {
                    continue;
                }

                if (root.TryGetProperty("error", out var error))
                {
                    throw new InvalidOperationException($"DevTools 命令 {method} 执行失败：{error.GetRawText()}");
                }

                return root.GetProperty("result").Clone();
            }
        }

        /// <summary>
        /// 执行页面 JavaScript，并返回脚本按值序列化后的结果
        /// </summary>
        /// <param name="expression">要在页面上下文执行的 JavaScript 表达式。</param>
        /// <param name="awaitPromise">是否等待表达式返回的 Promise 完成。</param>
        /// <param name="cancellationToken">等待脚本执行结果时使用的取消令牌。</param>
        /// <returns>脚本返回的 JSON 值。</returns>
        public async Task<JsonElement> EvaluateAsync(string expression, bool awaitPromise, CancellationToken cancellationToken)
        {
            var result = await CallAsync("Runtime.evaluate", new
            {
                expression,
                awaitPromise,
                returnByValue = true
            }, cancellationToken);

            if (result.TryGetProperty("exceptionDetails", out var exceptionDetails))
            {
                throw new InvalidOperationException($"Codex Desktop 页面脚本执行失败：{exceptionDetails.GetRawText()}");
            }

            return result.GetProperty("result").GetProperty("value").Clone();
        }
    }
}
