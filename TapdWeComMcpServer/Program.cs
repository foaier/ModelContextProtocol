using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using TapdWeComMcpServer;
using TapdWeComMcpServer.Services;
using TapdWeComMcpServer.Tools;
using WeCom.AiBot;

// 企微长连接与 stdio MCP 服务分开运行。Codex 会把 MCP 服务作为子进程启动，
// 因此 MCP 模式不能再建立同一个机器人的第二条长连接。
// 只有显式传入 --bot 才启动企微侧；默认模式和 --mcp 都启动 stdio MCP 服务。
var botMode = args.Contains("--bot", StringComparer.OrdinalIgnoreCase);

// 避免把模式开关作为普通命令行配置项传入 Generic Host。
var hostArgs = args.Where(argument =>
    !string.Equals(argument, "--bot", StringComparison.OrdinalIgnoreCase) &&
    !string.Equals(argument, "--mcp", StringComparison.OrdinalIgnoreCase)).ToArray();

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = hostArgs,
    // Codex 启动 MCP 时的工作目录可能是其他项目，固定从本程序目录加载配置。
    ContentRootPath = AppContext.BaseDirectory
});

// 业务配置统一来自 appsettings.json，清除默认来源，避免环境变量覆盖文件中的值。
// 配置修改后重启对应进程生效，确保单例服务使用同一份配置。
builder.Configuration.Sources.Clear();
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false);

// MCP 协议消息占用标准输出，应用日志统一写入标准错误。
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

if (botMode)
{
    // 启动长连接前校验必填项，直接提示配置文件中缺少的字段。
    var botId = builder.Configuration["WeCom:BotId"];
    var botSecret = builder.Configuration["WeCom:Secret"];
    if (string.IsNullOrWhiteSpace(botId))
    {
        throw new InvalidOperationException("请在 appsettings.json 中填写 WeCom:BotId。");
    }
    if (string.IsNullOrWhiteSpace(botSecret))
    {
        throw new InvalidOperationException("请在 appsettings.json 中填写 WeCom:Secret。");
    }

    // 注册唯一的企微长连接客户端和消息处理器。
    builder.Services.AddWeComAiBot(options =>
    {
        options.BotId = botId;
        options.Secret = botSecret;
    });

    // 回传服务复用企微客户端，通过本机命名管道接收 MCP 子进程的任务结果。
    builder.Services.AddSingleton<HttpClient>();
    builder.Services.AddSingleton<CodexDesktopBridge>();
    builder.Services.AddSingleton<WeComTaskRegistry>();
    builder.Services.AddHostedService<WeComResultPipeServer>();
    builder.Services.AddWeComAiBotHandler<WeBotHandler>();
}
else
{
    // Codex Desktop 通过 stdio 启动此模式。这里注册 TAPD 和企微结果回传工具，
    // 但不建立企微长连接。
    // stdio 模式只公开 MCP 工具，不连接企微，避免与 --bot 实例互相顶线。
    builder.Services.AddSingleton<HttpClient>();
    builder.Services.AddSingleton<TapdTools>();
    builder.Services.AddSingleton<WeComTaskResultTools>();

    builder.Services
        .AddMcpServer()
        .WithStdioServerTransport()
        .WithTools<TapdTools>()
        .WithTools<WeComTaskResultTools>();
}

// 根据模式分支运行企微长连接服务或 stdio MCP 服务。
await builder.Build().RunAsync();
