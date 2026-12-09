using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace TapdWeComMcpServer.Tools
{
    /// <summary>
    /// 封装 TAPD API 查询能力，并将其作为 MCP 工具提供给 Codex
    /// </summary>
    public class TapdTools
    {
        /// <summary>
        /// 用于向 TAPD API 发送 HTTP 请求的客户端
        /// </summary>
        private readonly HttpClient _httpClient;

        /// <summary>
        /// TAPD API Basic Auth 用户名
        /// </summary>
        private readonly string _apiUser;

        /// <summary>
        /// TAPD API Basic Auth 密码
        /// </summary>
        private readonly string _apiPassword;

        /// <summary>
        /// 配置 TAPD API 地址和 Basic Auth 请求头
        /// </summary>
        /// <param name="httpClient">发送 TAPD 请求的 HTTP 客户端。</param>
        /// <param name="config">提供 <c>Tapd:ApiUser</c> 与 <c>Tapd:ApiPassword</c> 的配置。</param>
        public TapdTools(HttpClient httpClient, IConfiguration config)
        {
            _httpClient = httpClient;
            _apiUser = config["Tapd:ApiUser"] ?? string.Empty;
            _apiPassword = config["Tapd:ApiPassword"] ?? string.Empty;

            // 模板中凭据默认为空；查询前明确提示需要填写的配置项，避免发送空凭据。
            if (string.IsNullOrWhiteSpace(_apiUser))
            {
                throw new InvalidOperationException("请在 appsettings.json 中填写 Tapd:ApiUser。");
            }
            if (string.IsNullOrWhiteSpace(_apiPassword))
            {
                throw new InvalidOperationException("请在 appsettings.json 中填写 Tapd:ApiPassword。");
            }

            // TAPD 使用 HTTP Basic Auth；凭据统一由 appsettings.json 提供。
            var authString = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_apiUser}:{_apiPassword}"));
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", authString);
            _httpClient.BaseAddress = new Uri("https://api.tapd.cn");
            _httpClient.Timeout = TimeSpan.FromSeconds(30);
        }

        /// <summary>
        /// 按关键词查询指定 workspace 中的 TAPD 需求。
        /// </summary>
        /// <param name="keyword">搜索关键词</param>
        /// <param name="workspaceId">TAPD 项目 ID</param>
        /// <param name="cancellationToken">MCP 调用取消令牌</param>
        /// <returns>需求列表的 JSON 字符串</returns>        
        [McpServerTool] // 向 MCP 客户端声明这是一个工具
        [Description("按关键词搜索指定 workspace 中的 TAPD 需求，并返回 JSON 数据。")]
        public async Task<string> TapdSearchStories(string keyword, string workspaceId, CancellationToken cancellationToken = default)
        {
            // 对查询参数进行 URL 编码，避免关键词中的空格或特殊字符破坏请求地址。
            var response = await _httpClient.GetAsync(
                $"/stories?workspace_id={Uri.EscapeDataString(workspaceId)}&name={Uri.EscapeDataString(keyword)}",
                cancellationToken);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(cancellationToken);

            // 只返回 TAPD 响应里的 data 字段，让 Codex 不必处理外围状态包装。
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("data").GetRawText();
        }
    }
}
