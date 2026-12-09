using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using TapdWeComMcpServer.Services;
using WeCom.AiBot.Extensions.Hosting;
using WeCom.AiBot.Streaming;
using static System.Collections.Specialized.BitVector32;

namespace TapdWeComMcpServer;

/// <summary>
/// 处理企微文本消息：校验发送人、唤醒 Codex Desktop，并建立结果回传任务映射。
/// </summary>
public sealed class WeBotHandler : IWeComAiBotHandler
{
    /// <summary>
    /// 负责通过 CDP 将消息输入到 Codex Desktop 会话
    /// </summary>
    private readonly CodexDesktopBridge _codexDesktop;

    /// <summary>
    /// 记录任务编号对应企微会话，供 Codex 完成后回传结果
    /// </summary>
    private readonly WeComTaskRegistry _tasks;

    /// <summary>
    /// 允许启动本机 Codex 任务的企微用户 ID 集合
    /// </summary>
    private readonly HashSet<string> _allowedUserIds;

    /// <summary>
    /// 记录任务唤醒失败等事件的日志对象
    /// </summary>
    private readonly ILogger<WeBotHandler> _logger;

    /// <summary>构造企微消息处理器，并从配置读取发送人白名单。</summary>
    /// <param name="codexDesktop">Codex Desktop CDP 桥接器。</param>
    /// <param name="tasks">任务编号与企微会话映射注册表。</param>
    /// <param name="configuration">用于读取企微发送人白名单的配置。</param>
    /// <param name="logger">处理器日志对象。</param>
    public WeBotHandler(
        CodexDesktopBridge codexDesktop,
        WeComTaskRegistry tasks,
        IConfiguration configuration,
        ILogger<WeBotHandler> logger)
    {
        _codexDesktop = codexDesktop;
        _tasks = tasks;
        _logger = logger;
        // 从 appsettings.json 读取白名单，支持逗号、分号和换行分隔多个企微账号。
        _allowedUserIds = (configuration["CodexDesktop:AllowedUserIds"] ?? string.Empty)
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 接收企微文本，提交给桌面 Codex，并立即回复受理或失败状态
    /// </summary>
    /// <param name="ctx">企微消息上下文，包含发送人、会话 ID 和消息内容。</param>
    /// <param name="ct">企微消息处理取消令牌。</param>
    public async Task OnTextAsync(TextMessageContext ctx, CancellationToken ct)
    {
        // 立即建立企微流式回复，向用户返回受理结果或配置错误。
        await using StreamSession session = ctx.BeginStream();

        // 白名单为空时默认拒绝，避免机器人配置后被任意会话用来控制本机 Codex。
        if (_allowedUserIds.Count == 0)
        {
            // 白名单未配置时默认拒绝，避免意外开放本机代码执行入口。
            await session.AppendAsync("管理员尚未配置企微用户白名单，暂时不能启动 Codex 任务。", ct);
            await session.CompleteAsync(ct);
            return;
        }

        if (!_allowedUserIds.Contains(ctx.UserId))
        {
            // 只信任企微上下文提供的 userid，不从消息正文推断发送人身份。
            await session.AppendAsync("你没有权限通过这个机器人启动 Codex 任务。", ct);
            await session.CompleteAsync(ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(ctx.ChatId))
        {
            // 缺少 chatId 时无法将异步结果准确发回原会话。
            await session.AppendAsync("无法确定当前企微会话，任务未提交。", ct);
            await session.CompleteAsync(ct);
            return;
        }

        // 先保存任务与企微会话的对应关系，Codex 完成后凭任务编号回传结果。
        var taskId = Guid.NewGuid().ToString("N");
        _tasks.Register(taskId, ctx.ChatId);

        // 在任务提示末尾附上固定回传指令，结果工具只接受本进程登记过的任务编号。
        var prompt = $"{ctx.Content}\n\n---\n本任务由企微触发，任务编号为 `{taskId}`。完成或遇到阻塞后，请调用 MCP 工具 `send_wecom_task_result`，将任务编号和面向用户的简短结果发回企微。结果应说明完成了什么、做过哪些验证，或当前阻塞在哪里。不要在任务结束前发送完成通知。";

        try
        {
            // WakeAsync 只负责把消息提交到桌面会话，不等待 Codex 完成整项开发任务。
            await _codexDesktop.WakeAsync(prompt, ct);
            await session.AppendAsync($"已提交给 Codex Desktop。任务编号：`{taskId}`。处理结果会在完成后发回此企微会话。", ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 企微宿主取消处理时清理任务映射，并将取消继续交给上层。
            _tasks.Remove(taskId);
            throw;
        }
        catch (OperationCanceledException)
        {
            // 非宿主取消来自 CDP 调用超时，此时任务尚未确认提交。
            _tasks.Remove(taskId);
            await session.AppendAsync("Codex Desktop 的本机调试端点响应超时，任务未提交。", ct);
        }
        catch (Exception exception)
        {
            // 桌面唤醒失败时撤销映射，避免留下无法完成的任务记录。
            _tasks.Remove(taskId);
            _logger.LogWarning(exception, "Could not wake Codex Desktop for WeCom task {TaskId}.", taskId);
            await session.AppendAsync($"无法提交给 Codex Desktop：{exception.Message}", ct);
        }

        await session.CompleteAsync(ct);
    }

    /*
    public Task OnMessageAsync(MessageContext context, CancellationToken cancellationToken) 
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"OnMessageAsync：{JsonSerializer.Serialize(context)}");
        Console.ResetColor();
        return Task.CompletedTask;
    }
    */


    /// <summary>
    /// 回复用户首次进入会话时的欢迎消息
    /// </summary>
    /// <param name="ctx">企微事件上下文。</param>
    /// <param name="ct">事件处理取消令牌。</param>
    /// <returns>发送欢迎消息的任务。</returns>
    public Task OnEnterChatAsync(EventContext ctx, CancellationToken ct) =>
        ctx.ReplyWelcomeAsync("您好！发送任务后，我会把它提交给本机 Codex Desktop。", ct);
}
