using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TapdWeComMcpServer.Tools;
using WeCom.AiBot;

namespace TapdWeComMcpServer.Services;

/// <summary>
/// 接收独立 stdio MCP 进程发来的任务结果，并通过已认证的企微长连接主动推送。
/// </summary>
public sealed class WeComResultPipeServer : BackgroundService
{
    /// <summary>
    /// 限制单条 Codex 结果的最大字符数，防止管道接收异常大的消息
    /// </summary>
    private const int MaxMessageLength = 12000;

    /// <summary>
    /// 管道双方统一使用 Web 默认命名规则进行 JSON 序列化
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// 负责通过现有企微长连接主动发送消息的客户端
    /// </summary>
    private readonly WeComAiBotClient _client;

    /// <summary>
    /// 保存任务编号与企微目标会话对应关系的注册表
    /// </summary>
    private readonly WeComTaskRegistry _tasks;

    /// <summary>
    /// Bot 进程与独立 MCP 子进程共用的命名管道名称
    /// </summary>
    private readonly string _pipeName;

    /// <summary>
    /// 记录管道收发和企微推送错误的日志对象
    /// </summary>
    private readonly ILogger<WeComResultPipeServer> _logger;

    /// <summary>
    /// 初始化结果回传服务，并读取可选的命名管道名称
    /// </summary>
    /// <param name="client">企微长连接客户端。</param>
    /// <param name="tasks">企微任务映射注册表。</param>
    /// <param name="configuration">用于覆盖默认管道名称的应用配置。</param>
    /// <param name="logger">后台服务日志对象。</param>
    public WeComResultPipeServer(
        WeComAiBotClient client,
        WeComTaskRegistry tasks,
        IConfiguration configuration,
        ILogger<WeComResultPipeServer> logger)
    {
        _client = client;
        _tasks = tasks;
        _logger = logger;
        _pipeName = configuration["WeComBridge:PipeName"] ?? WeComTaskResultTools.DefaultPipeName;
    }

    /// <summary>
    /// 持续等待 MCP 子进程回传结果，并将结果发到对应的企微会话
    /// </summary>
    /// <param name="stoppingToken">宿主停止时触发的取消令牌。</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // 每次只处理一个回传请求，处理完后重新创建管道等待下一条结果。
                await using var pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await pipe.WaitForConnectionAsync(stoppingToken);
                using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 1024, leaveOpen: true)
                {
                    AutoFlush = true
                };

                var line = await reader.ReadLineAsync(stoppingToken);
                if (string.IsNullOrWhiteSpace(line) || line.Length > MaxMessageLength + 2048)
                {
                    // 在反序列化前先限制整条请求大小，拒绝空请求和异常长请求。
                    await WriteResponseAsync(writer, new PipeResponse(false, "请求无效或内容过长。"), stoppingToken);
                    continue;
                }

                PipeRequest? request;
                try
                {
                    // 使用 Web 默认选项，使 JSON 中的 taskId/message 与 C# 属性对应。
                    request = JsonSerializer.Deserialize<PipeRequest>(line, JsonOptions);
                }
                catch (JsonException)
                {
                    await WriteResponseAsync(writer, new PipeResponse(false, "请求中的 JSON 格式无效。"), stoppingToken);
                    continue;
                }

                if (request is null || string.IsNullOrWhiteSpace(request.TaskId) || string.IsNullOrWhiteSpace(request.Message))
                {
                    await WriteResponseAsync(writer, new PipeResponse(false, "任务编号和结果内容不能为空。"), stoppingToken);
                    continue;
                }

                if (request.Message.Length > MaxMessageLength)
                {
                    await WriteResponseAsync(writer, new PipeResponse(false, $"结果内容不能超过 {MaxMessageLength} 个字符。"), stoppingToken);
                    continue;
                }

                if (!_tasks.TryGetChatId(request.TaskId, out var chatId))
                {
                    // 任务编号不可由 MCP 任意指定收件人；只允许发送到已登记的企微会话。
                    await WriteResponseAsync(writer, new PipeResponse(false, "任务编号不存在或已过期。"), stoppingToken);
                    continue;
                }

                try
                {
                    // 推送成功后删除映射，避免同一任务结果被重复发送。
                    await _client.SendMarkdownAsync(chatId, request.Message, stoppingToken);
                    _tasks.Remove(request.TaskId);
                    await WriteResponseAsync(writer, new PipeResponse(true, "任务结果已推送到企微。"), stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogError(exception, "任务 {TaskId} 的 Codex 结果推送到企微失败。", request.TaskId);
                    await WriteResponseAsync(writer, new PipeResponse(false, "企微消息推送失败。"), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // 宿主正常停止时退出循环，不将取消记作管道故障。
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "企微结果回传管道异常，将在短暂等待后重新启动。");
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }

    /// <summary>
    /// 将处理状态编码为一行 JSON，并通过命名管道返回给 MCP 子进程
    /// </summary>
    /// <param name="writer">当前客户端连接对应的管道写入器。</param>
    /// <param name="response">包含成功状态或错误说明的响应对象。</param>
    /// <param name="cancellationToken">宿主停止取消令牌。</param>
    /// <returns>写入完成任务。</returns>
    private static Task WriteResponseAsync(StreamWriter writer, PipeResponse response, CancellationToken cancellationToken) =>
        writer.WriteLineAsync(JsonSerializer.Serialize(response, JsonOptions).AsMemory(), cancellationToken);

    /// <summary>
    /// 命名管道收到的一条任务结果请求
    /// </summary>
    /// <param name="TaskId">企微处理器登记的任务编号。</param>
    /// <param name="Message">Codex 生成并要求推送给用户的结果文本。</param>
    public sealed record PipeRequest(string TaskId, string Message);

    /// <summary>
    /// 返回给 MCP 工具调用方的处理状态
    /// </summary>
    /// <param name="Ok">企微结果是否成功发送。</param>
    /// <param name="Error">成功状态或失败原因。</param>
    private sealed record PipeResponse(bool Ok, string Error);
}
