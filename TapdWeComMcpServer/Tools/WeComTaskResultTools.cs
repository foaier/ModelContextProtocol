using System.ComponentModel;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Server;

namespace TapdWeComMcpServer.Tools;

/// <summary>
/// 注册给 Codex Desktop 的 MCP 工具。工具通过命名管道把任务结果交给常驻企微进程发送。
/// </summary>
public sealed class WeComTaskResultTools
{
    /// <summary>
    /// 未配置其他名称时使用的 Bot/MCP 进程间管道名称
    /// </summary>
    public const string DefaultPipeName = "TapdWeComMcpServer-WeComBridge";

    /// <summary>
    /// 保证 MCP 工具与企微 Bot 使用一致的 JSON 字段命名方式
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// 当前 MCP 子进程连接的本机命名管道名称
    /// </summary>
    private readonly string _pipeName;

    /// <summary>
    /// 读取与企微 Bot 进程相同的命名管道配置
    /// </summary>
    /// <param name="configuration">应用配置；未配置时使用默认管道名称。</param>
    public WeComTaskResultTools(IConfiguration configuration)
    {
        _pipeName = configuration["WeComBridge:PipeName"] ?? DefaultPipeName;
    }

    /// <summary>
    /// 将 Codex 任务结果发送到创建该任务的企微会话
    /// </summary>
    /// <param name="taskId">企微任务提示中提供的任务编号。</param>
    /// <param name="message">面向用户的结果摘要、验证情况或阻塞说明。</param>
    /// <param name="cancellationToken">MCP 调用取消令牌。</param>
    /// <returns>企微进程确认后的发送状态。</returns>
    [McpServerTool(Name = "send_wecom_task_result")]
    [Description("将当前企微触发的 Codex 任务结果发回发起任务的企微会话。只能使用任务提示中提供的任务编号。")]
    public async Task<string> SendWecomTaskResult(
        [Description("企微任务提示中提供的任务编号。此编号决定结果发回哪个企微会话。")] string taskId,
        [Description("给用户看的简短结果，说明完成内容、验证情况或遇到的阻塞。")] string message,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(taskId) || string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("任务编号和结果内容不能为空。");
        }

        // MCP stdio 子进程不持有企微长连接，只负责把结果转交给常驻 Bot 进程。
        // 使用仅限本机当前用户访问的命名管道，不通过网络暴露企微推送接口。
        await using var pipe = new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        await pipe.ConnectAsync(5000, cancellationToken);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 1024, leaveOpen: true)
        {
            AutoFlush = true
        };
        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);

        // 发送后等待企微进程确认；没有收到成功确认时让 MCP 调用明确失败。
        var request = JsonSerializer.Serialize(new { taskId, message }, JsonOptions);
        await writer.WriteLineAsync(request.AsMemory(), cancellationToken);
        var responseJson = await reader.ReadLineAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(responseJson))
        {
            throw new InvalidOperationException("企微桥接服务返回了空响应。");
        }

        using var response = JsonDocument.Parse(responseJson);
        var root = response.RootElement;
        // Bot 进程只有在企微主动推送成功后才会返回 ok=true。
        if (!root.GetProperty("ok").GetBoolean())
        {
            throw new InvalidOperationException(root.GetProperty("error").GetString() ?? "企微消息推送失败。");
        }

        return "任务结果已发回企微会话。";
    }
}
