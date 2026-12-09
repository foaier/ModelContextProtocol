# TAPD + 企微 + Codex Desktop 使用操作手册

本项目将企业微信智能机器人的 **WebSocket 长连接**、**TAPD 查询工具**和 **Codex Desktop 桌面会话**连接起来：你在企微向机器人发送文本任务，程序把任务提交到指定的 Codex 会话；Codex 可以查询 TAPD、处理该会话所属项目的代码，并在结束后通过 MCP 工具把结果发回原企微会话。

桌面桥接直接用 C# 实现 Chromium DevTools Protocol（CDP），不需要安装 `codex-desktop-channel` npm 包。当前使用**固定的已有会话**，不会自动创建新会话。

本文以 **Windows 同机运行**为例，命令使用 PowerShell。示例源码路径为 `D:\MyCode\ModelContextProtocol\TapdWeComMcpServer`，请根据实际位置修改。凭据、账号和编号示例均为占位值。

## 目录

- [1. 工作流程与运行模式](#1-工作流程与运行模式)
- [2. 环境与前提](#2-环境与前提)
- [3. 填写 appsettings.json](#3-填写-appsettingsjson)
- [4. 准备 Codex Desktop 和固定会话](#4-准备-codex-desktop-和固定会话)
- [5. 发布并运行 EXE](#5-发布并运行-exe)
- [6. 在 Codex Desktop 中配置 MCP](#6-在-codex-desktop-中配置-mcp)
- [7. 从源码调试运行](#7-从源码调试运行)
- [8. 首次联调与日常使用](#8-首次联调与日常使用)
- [9. MCP 工具说明](#9-mcp-工具说明)
- [10. 停止、重启与配置更新](#10-停止重启与配置更新)
- [11. 常见问题与故障排查](#11-常见问题与故障排查)
- [12. IIS、Docker 与长期运行](#12-iisdocker-与长期运行)
- [13. 当前能力边界与项目文件](#13-当前能力边界与项目文件)

第一次使用建议按第 2～6 节完成配置，再按第 8 节逐步联调；修改源码时使用第 7 节。

## 1. 工作流程与运行模式

```text
你在企微发送文本任务
        │
        ▼
TapdWeComMcpServer.exe --bot       ← 手动启动并保持运行
  校验发送人白名单，登记任务编号
        │
        │ 本机 CDP：选择固定会话，填入文本并发送
        ▼
Codex Desktop 中已有的会话
        │
        │ stdio MCP 工具调用
        ▼
TapdWeComMcpServer.exe --mcp       ← 由 Codex 自动启动
  ├─ tapd_search_stories          → TAPD API 查询需求
  └─ send_wecom_task_result       → 本机命名管道
                                      │
                                      ▼
                                  --bot 进程
                                      │
                                      ▼
                                原企微会话收到结果
```

### 1.1 同一个程序，两个不同职责的进程

| 模式 | 如何启动 | 负责什么 | 是否连接企微 |
| --- | --- | --- | --- |
| `--bot` | 手动运行，或由登录后的计划任务启动 | 接收企微消息、提交给桌面 Codex、发送任务结果 | 是，建立机器人长连接 |
| `--mcp` | 在 Codex 中配置后，由 Codex 启动 | 提供 TAPD 查询和企微结果回传工具 | 否，通过命名管道交给 Bot 发送 |
| 不带参数 | 等同于 MCP 模式 | 等待 MCP 客户端通过标准输入输出通信 | 否 |

完整使用时会有两个职责不同的服务进程。**只需要手动启动 `--bot`，`--mcp` 交给 Codex 管理。** 不要把 Codex 的 MCP 启动参数写成 `--bot`，也不要为同一个机器人重复启动多个 Bot 实例。

MCP 模式使用 stdio，不提供 HTTP 接口、网页或供 IIS 托管的站点。应用日志写入标准错误，标准输出保留给 MCP 协议。

### 1.2 提交任务与完成任务

企微收到“已提交给 Codex Desktop”，表示桥接已执行桌面输入和发送操作，**不代表代码已经修好或测试已经通过**。当前桥接没有进一步确认 Codex 后端是否成功接受这一轮任务，首次联调还要在桌面确认消息确实出现并开始处理。

最终结果依靠 Codex 调用 `send_wecom_task_result` 回传。程序会在任务提示后附上任务编号和回传要求，但没有自动监听桌面最终回答并转发的功能。

## 2. 环境与前提

| 项目 | 要求 |
| --- | --- |
| 操作系统 | 本文按 Windows 操作；完整链路需要可运行 Codex Desktop 的桌面环境 |
| 编译环境 | 项目目标框架为 `net11.0`，安装支持它的 .NET 11 SDK；只有 .NET 8 或 .NET 10 SDK 不够 |
| 发布运行 | 按本文发布的自包含 EXE 带有 .NET 运行时，目标机器无需另外安装 SDK 或共享运行时 |
| Codex Desktop | 已安装、登录，能够在目标代码项目中正常执行任务 |
| 桌面调试 | Codex Desktop 开放本机 CDP 端点，默认 `http://127.0.0.1:9229` |
| 企微机器人 | 使用支持长连接的智能机器人，取得 `BotId` 和 `Secret`；普通群机器人 Webhook 地址不能代替它们 |
| TAPD | 如需查询，准备 API Basic Auth 凭据和要查询的项目 ID |
| 运行身份 | Bot 与 Codex 启动的 MCP 子进程位于同一台机器，并使用同一个 Windows 用户 |
| 网络 | 能访问企微长连接服务、`https://api.tapd.cn`，以及 Codex 正常工作所需的服务 |

开发机器检查 SDK：

```powershell
dotnet --list-sdks
```

应能看到支持 `net11.0` 的 SDK。首次构建还需要恢复项目的 NuGet 依赖。

企微入口采用出站长连接，**不需要为当前 Bot 配置公网回调 URL、内网穿透或 IIS 网站**。这不表示它会收到企微账号中的所有聊天消息：机器人只能处理平台向该机器人投递的消息。

## 3. 填写 appsettings.json

### 3.1 配置文件放在哪里

文件名是 **`appsettings.json`**，注意 `settings` 末尾有 `s`。仓库不提交包含真实凭据的本地配置；克隆项目后，先将 `appsettings.example.json` 复制为 `appsettings.json`，再填写自己的配置。`appsettings.json` 已加入 `.gitignore`，请勿将真实密钥提交到远端。

- 从源码运行：编辑项目根目录的文件，然后重新构建或执行 `dotnet run`，构建会把配置复制到输出目录。
- 从发布目录运行：编辑 EXE 同目录下的文件。
- 程序实际读取 `AppContext.BaseDirectory` 下的配置，即程序目录，不是 PowerShell 的当前目录。
- 当前只加载这一个业务配置文件，环境变量、`appsettings.Development.json` 和命令行配置值不会覆盖其中的业务设置。
- 配置文件必须存在，不会自动生成；修改后需要重启相应进程。

### 3.2 完整配置模板

复制以下结构，将占位值换成实际信息：

```json
{
  "WeCom": {
    "BotId": "填写企微智能机器人的 BotId",
    "Secret": "填写企微智能机器人的 Secret"
  },
  "Tapd": {
    "ApiUser": "填写 TAPD API 用户名",
    "ApiPassword": "填写与该用户名配套的 API 密码"
  },
  "CodexDesktop": {
    "DevToolsUrl": "http://127.0.0.1:9229",
    "ThreadId": "填写已有 Codex 会话的 UUID",
    "AllowedUserIds": "zhangsan,lisi"
  },
  "WeComBridge": {
    "PipeName": "TapdWeComMcpServer-WeComBridge"
  }
}
```

### 3.3 配置项说明

| 配置项 | 作用与填写方式 | 使用方 |
| --- | --- | --- |
| `WeCom.BotId` | 智能机器人的 ID；不是企业 CorpId，也不是自建应用 AgentId | Bot |
| `WeCom.Secret` | 与该 BotId 配套的 Secret；不是群机器人 Webhook 的 key | Bot |
| `Tapd.ApiUser` | TAPD API Basic Auth 用户名，不能直接用网页登录账号代替 | MCP 的 TAPD 工具 |
| `Tapd.ApiPassword` | 与 ApiUser 配套的 API 密码，详见下一小节 | MCP 的 TAPD 工具 |
| `CodexDesktop.DevToolsUrl` | 本机调试 HTTP 基础地址，例如 `http://127.0.0.1:9229`；不要附加 `/json/list` 或 WebSocket 路径 | Bot |
| `CodexDesktop.ThreadId` | 已有本地会话的 UUID，例如 `12345678-1234-1234-1234-123456789abc`；示例不能直接使用 | Bot |
| `CodexDesktop.AllowedUserIds` | 允许触发任务的企微成员 userid；不是昵称、手机号或群聊 ID | Bot |
| `WeComBridge.PipeName` | 本机结果回传管道名；两边必须一致，通常保持默认值 | Bot 和 MCP |

白名单支持英文逗号、分号或换行分隔，去掉账号前后的空白，比较时不区分大小写。**留空会拒绝所有任务**，不是允许所有人。实际成员 userid 可请企微管理员在企业通讯录或对应成员接口中确认。

`DevToolsUrl` 只接受本机回环 HTTP 地址，不能填写另一台电脑的 IP，也不能使用 `https://` 或 `ws://`。

`ThreadId`、企微成员 userid、TAPD 项目 ID、每次任务的 taskId 是四种不同编号，不能互换。taskId 由程序生成，无需写入配置。

### 3.4 ApiPassword 是 TAPD 个人访问令牌吗

**本项目按 TAPD API 的 Basic Auth 用户名和密码方式实现。** 实际发送的认证头是：

```text
Authorization: Basic Base64(ApiUser:ApiPassword)
```

应填写 TAPD 为 API 接入提供的成对凭据。不能仅凭“个人访问令牌”这个名称就把令牌填入 `ApiPassword` 并假定可用；如果拿到的是 Bearer Token，当前代码没有实现该认证方式。请在 TAPD 的 API 接入配置中核实，或向管理员索取适用于 Basic Auth 的凭据。

`ApiPassword` 也不是 TAPD 网页登录密码。不要把真实凭据粘贴到 README、任务消息或公开日志中。

### 3.5 配置读取和生效时间

`config["Tapd:ApiUser"]` 对应 JSON 中 `Tapd` 节点下的 `ApiUser`，是 .NET 配置系统的正常写法。键不存在时通常返回 `null`，本项目会检查所需值；整个文件缺失或 JSON 格式错误则会导致配置加载失败。

Bot 启动时检查企微凭据；TAPD 工具实例化时检查 TAPD 凭据，通常发生在调用该工具时。Bot 连接成功不代表 TAPD 配置已经验证成功。

配置随构建和发布复制，发布包可能包含真实凭据。交付给他人前应替换为占位值，实际部署时再填写；重新发布后也要确认部署目录仍使用正确配置。

## 4. 准备 Codex Desktop 和固定会话

### 4.1 创建或选择目标会话

1. 打开 Codex Desktop 并登录。
2. 打开希望处理的代码项目，创建一个会话或选择已有会话。
3. 手动发送简单任务，确认该会话能访问项目、正常运行工具。
4. 完成后保持会话空闲，在侧边栏展开它所在的项目，确保会话条目可见。

后续所有获准的企微消息都会进入这个会话，沿用它的工作目录、上下文和执行权限。不会自动切换仓库或为每个人创建独立会话。更换项目时，先准备正确的目标会话，再更新 `ThreadId`。

### 4.2 开启桌面远程调试端点

桥接需要 **HTTP/WebSocket 远程调试端口**。只按 F12 或打开开发者工具窗口，不等于已开放 `9229` 端口。

对支持 Chromium 远程调试参数的 Codex Desktop 版本，可按以下方式启动。不同安装渠道、版本可能限制这些参数，最终以第 4.3 节检查结果为准。

1. 等当前任务完成，正常退出 Codex Desktop，确认应用完全退出。只关闭窗口可能仍有主进程运行，后续启动参数可能不生效。
2. 找到**桌面应用**的实际 EXE。不要误用 `app\resources\codex.exe`，那通常是随应用携带的命令行程序。
3. 修改下列路径后在 PowerShell 中执行：

```powershell
$codexDesktopExe = 'C:\实际安装目录\app\Codex.exe'
Start-Process -FilePath $codexDesktopExe -ArgumentList @(
    '--remote-debugging-address=127.0.0.1',
    '--remote-debugging-port=9229'
)
```

这里启动的是需要显示并使用的桌面应用。如果通过 Microsoft Store 安装，可先查安装目录，再核实桌面 EXE 的实际位置：

```powershell
Get-AppxPackage -Name '*Codex*' | Select-Object Name, InstallLocation
```

安装目录通常包含版本号，更新后路径可能变化。若安装包限制直接启动或未开放调试能力，需要使用该版本支持的启动方式；修改本项目的 JSON 不会替 Codex 开启端口。

### 4.3 验证 DevTools 端点

浏览器访问 `http://127.0.0.1:9229/json/list`，或运行：

```powershell
$targets = Invoke-RestMethod -Uri 'http://127.0.0.1:9229/json/list'
$targets | Select-Object id, type, url, webSocketDebuggerUrl
```

应至少有一个目标同时满足：

- `type` 为 `page`。
- `url` 以 `app://` 开头。
- `webSocketDebuggerUrl` 是本机回环地址上的 `ws://...` 连接。

能打开开发者工具、端口有监听、或返回了其他应用的页面，都不足以证明桥接就绪。当前实现选择列表中第一个符合条件的页面，初次联调建议只保留一个 Codex 主窗口。

调试端点可以控制桌面页面，只在本机回环地址使用，无需对外开放防火墙端口。可检查监听地址：

```powershell
Get-NetTCPConnection -LocalPort 9229 -State Listen |
    Select-Object LocalAddress, LocalPort, OwningProcess
```

### 4.4 获取 ThreadId

如果桌面版本提供复制会话链接或 ID 功能，可优先使用。链接中如包含 `.../threads/<UUID>`，只取 UUID 部分，不要填完整链接。

也可通过已开启的 DevTools 查看当前本地会话：

1. 在 Codex 中选中目标会话，并展开侧边栏。
2. 在 Edge 打开 `edge://inspect/#devices`，或在 Chrome 打开 `chrome://inspect/#devices`。
3. 在网络目标配置中添加 `127.0.0.1:9229`，找到 Codex 的 `app://` 页面后点 `inspect`。
4. 在该页面的 Console 执行以下只读表达式：

```javascript
document.querySelector(
  '[data-app-action-sidebar-thread-active="true"]'
)?.getAttribute('data-app-action-sidebar-thread-id')?.replace(/^local:/, '')
```

将返回的 UUID 填入 `CodexDesktop.ThreadId`。如果返回 `undefined`，检查页面是否正确、会话条目是否已加载，以及桌面版本的页面属性是否变化。

这段表达式与桥接依赖同一套页面属性，并非稳定的官方接口。桥接只查找 `local:<UUID>` 对应的侧边栏条目，不会自动打开已归档或尚未加载的会话。目标会话输入框不要保留未发送草稿，桥接会清空输入框后填入企微任务。

## 5. 发布并运行 EXE

日常使用建议发布一次，让 Bot 和 Codex MCP 使用同一发布目录，减少配置不一致的问题。

### 5.1 发布 Windows x64 版本

先完成源码目录配置，再执行：

```powershell
Set-Location 'D:\MyCode\ModelContextProtocol\TapdWeComMcpServer'
dotnet publish .\TapdWeComMcpServer.csproj -c Release -r win-x64 --self-contained true -o .\publish\win-x64
```

Windows ARM64 机器可将 `win-x64` 改为 `win-arm64`，同步修改后文路径。发布架构要与运行环境匹配。

发布目录中至少应有：

```text
publish\win-x64\
├─ TapdWeComMcpServer.exe
└─ appsettings.json
```

项目启用了自包含、单文件发布，但配置特意保留为外部文件。部署时建议复制整个发布目录，不能只拷贝 EXE 后遗漏配置。

### 5.2 启动企微 Bot

确认 Codex 已开启调试端口，再执行：

```powershell
Set-Location 'D:\MyCode\ModelContextProtocol\TapdWeComMcpServer\publish\win-x64'
.\TapdWeComMcpServer.exe --bot
```

保持窗口运行，按 `Ctrl+C` 停止 Bot。从任意目录启动可使用完整路径：

```powershell
& 'D:\MyCode\ModelContextProtocol\TapdWeComMcpServer\publish\win-x64\TapdWeComMcpServer.exe' --bot
```

**不要直接双击 EXE 来启动机器人**：不带参数会进入 MCP 模式，不建立企微长连接。创建快捷方式时，在“目标”的完整 EXE 路径后追加 `--bot`。

如果程序立即退出，先在 PowerShell 中运行并查看错误，检查同目录配置是否存在、JSON 是否有效，以及 BotId 和 Secret 是否填写。

## 6. 在 Codex Desktop 中配置 MCP

### 6.1 使用发布后的 EXE

在 Codex Desktop 的 MCP 配置入口添加 stdio 服务，或编辑其使用的 `config.toml`。默认用户配置通常位于 `%USERPROFILE%\.codex\config.toml`；如果使用自定义配置目录，以桌面实际使用的文件为准。

把下面的内容**合并到已有配置**，不要覆盖其他服务。如果已经存在 `[mcp_servers.tapd-wecom]`，修改原有条目，不要添加同名表。

```toml
[mcp_servers.tapd-wecom]
command = "D:/MyCode/ModelContextProtocol/TapdWeComMcpServer/publish/win-x64/TapdWeComMcpServer.exe"
args = ["--mcp"]
```

TOML 使用 `/` 可避免 Windows 反斜杠转义问题。`command` 只填写程序路径，模式开关放在 `args`。

保存后通过桌面支持的方式重新加载 MCP；如果没有单独重载入口，等任务结束后重启 Codex。**重启仍需带上第 4 节的远程调试参数。**

### 6.2 确认工具可用

在 MCP 状态或工具列表中确认服务连接成功，并提供：

- `tapd_search_stories`：按名称参数查询指定 TAPD 项目的需求。
- `send_wecom_task_result`：把当前企微任务的结果发回原会话。

客户端可能给显示名加服务名前缀，以实际工具列表为准。

Bot 和 MCP 必须使用相同的 `WeComBridge.PipeName`，并以同一 Windows 用户运行。建议使用同一发布目录。不要一个以桌面账号运行，另一个以 IIS 应用池或系统服务账号运行。

**不要把 MCP 的 stdout 重定向到日志文件。** Codex 通过它接收协议消息；诊断信息查看 stderr 或客户端 MCP 日志。

## 7. 从源码调试运行

修改代码时使用本节；日常部署无需同时配置源码版和发布版。

### 7.1 构建和启动 Bot

```powershell
Set-Location 'D:\MyCode\ModelContextProtocol\TapdWeComMcpServer'
dotnet build .\TapdWeComMcpServer.csproj -c Debug -r win-x64
dotnet run --project .\TapdWeComMcpServer.csproj -c Debug -r win-x64 --no-build -- --bot
```

`--` 分隔 `dotnet run` 参数与应用参数，后面的 `--bot` 才会交给本程序。修改代码或根目录配置后先重新构建；`--no-build` 不会更新输出目录的配置副本。

### 7.2 让 Codex 使用调试程序

构建后将 MCP 配置指向对应输出目录：

```toml
[mcp_servers.tapd-wecom]
command = "D:/MyCode/ModelContextProtocol/TapdWeComMcpServer/bin/Debug/net11.0/win-x64/TapdWeComMcpServer.exe"
args = ["--mcp"]
```

直接使用已构建的程序，可避免每次启动 MCP 都构建，以及构建输出干扰 stdio 协议。修改源码后，停止相关实例、重新构建，再启动 Bot 并重载 MCP。

### 7.3 单独运行 MCP 的含义

可在终端启动 MCP 观察启动错误：

```powershell
& 'D:\MyCode\ModelContextProtocol\TapdWeComMcpServer\bin\Debug\net11.0\win-x64\TapdWeComMcpServer.exe' --mcp
```

它等待的是 MCP 协议消息，不是普通聊天文本。没有客户端时安静等待属正常现象；单独启动它不能验证企微回传成功。完整验证应让 Codex 连接 MCP，再从企微发起任务。

## 8. 首次联调与日常使用

### 8.1 推荐启动顺序

1. 确认部署目录配置已填写，特别是白名单和 ThreadId。
2. 带调试参数启动 Codex，确认 `/json/list` 中存在正确页面。
3. 打开目标会话，确认空闲、侧边栏条目已显示、输入框无草稿。
4. 确认 `tapd-wecom` MCP 已连接，两个工具可用。
5. 启动一次 `TapdWeComMcpServer.exe --bot`，确认没有启动或连接错误。
6. 用白名单中的企微账号向机器人发送文本。群聊场景按企微要求 `@` 机器人。

### 8.2 第一条测试：消息往返

先发送不改代码、不依赖 TAPD 的任务：

```text
请回复“企微与 Codex 连通测试成功”，并通过任务提示中的回传工具把结果发回企微。本次不要修改文件。
```

正常应观察到：

1. 企微出现“已提交给 Codex Desktop”和任务编号。
2. 指定 Codex 会话出现对应消息，末尾附有任务编号与回传要求。
3. Codex 执行 `send_wecom_task_result`。
4. 原企微会话收到结果摘要。

如果只到第 1 步，去桌面确认任务是否开始；如果已经完成但第 4 步未出现，检查回传工具调用和管道，不要直接认定开发任务失败并重复提交。

### 8.3 第二条测试：查询 TAPD 需求

```text
请使用 tapd_search_stories 查询 TAPD 项目 12345678 中名称为“登录”的需求，整理结果后发回企微。不要修改代码。
```

将 `12345678` 换成实际 workspace ID，可从项目地址或项目设置核对；它不是需求 ID 或缺陷 ID。

当前只调用需求接口 `/stories`，把关键词作为 `name` 参数传给 TAPD，匹配规则以 TAPD API 为准，不保证全文模糊搜索。没有实现分页遍历，返回范围受 TAPD 接口默认行为限制。

### 8.4 第三条测试：处理代码任务

```text
请在当前会话绑定的项目中排查登录失败问题。
复现步骤：输入有效账号密码，点击登录，页面提示服务器错误。
预期：登录成功后跳转首页。
请先定位原因，再修复并执行相关验证，最后把修改内容、验证结果和未解决事项发回企微。
```

修复能力来自 Codex 及其项目访问权限，本项目负责转发和提供 MCP 工具。它不会绕过 Codex 的执行审批；如果桌面等待审批、补充信息或登录，需要在桌面处理，机器人没有实现审批转发。

如果任务来自 TAPD 缺陷，请将复现步骤、预期结果、实际结果和必要日志写进文本。当前没有缺陷查询工具，不能承诺只发 Bug 编号或链接就能自动取回详情。

### 8.5 日常使用习惯

- 一次提交一个清晰任务，等结果返回或确认目标会话空闲后，再提交下一条。
- 桥接检测到桌面停止按钮时会拒绝新任务；没有队列、并发调度或自动重试。
- 同时操作桌面或多人同时发消息可能互相影响，目前没有完整的并发提交保护，先按单人、串行方式使用。
- 获准用户共享同一个目标会话及上下文，没有按用户隔离工作目录和历史消息的功能。
- 保持 Bot、Codex 和登录桌面会话运行；电脑休眠、注销或关闭应用会中断链路。
- 回传通常是一条简短 Markdown 结果，不是实时执行日志。

## 9. MCP 工具说明

### 9.1 tapd_search_stories

查询指定 workspace 的 TAPD 需求，返回响应中 `data` 字段的 JSON。

| 参数 | 类型 | 说明 |
| --- | --- | --- |
| `keyword` | string | 传给 TAPD `name` 参数的名称条件 |
| `workspaceId` | string | TAPD 项目 ID |

参数示例：

```json
{
  "keyword": "登录",
  "workspaceId": "12345678"
}
```

请求地址固定为 `https://api.tapd.cn/stories`，HTTP 超时 30 秒，没有可配置的 API 基础地址。该工具不查询缺陷，也不修改需求状态或写入 TAPD。

### 9.2 send_wecom_task_result

发送当前企微任务的最终结果或阻塞说明。

| 参数 | 类型 | 说明 |
| --- | --- | --- |
| `taskId` | string | 使用该次企微任务自动附加的任务编号 |
| `message` | string | 面向用户的完成内容、验证结果或阻塞原因 |

参数结构示例，实际调用要替换为当前编号：

```json
{
  "taskId": "使用当前企微任务提示中的编号",
  "message": "已完成登录异常排查并修复，相关验证通过。"
}
```

回传规则：

- 只能使用 Bot 已登记且仍有效的任务，不能指定任意收件人。
- 任务映射仅存于 Bot 内存，最长有效 **24 小时**；重启 Bot 会丢失旧映射。
- 推送成功后删除映射，同一编号不能继续发送第二条结果。
- 正文上限为 **12000 个字符**；管道序列化大小及企微平台限制也可能使更短的消息失败，应只发简短摘要。
- MCP 连接命名管道最多等待 **5 秒**。Bot 未启动、管道名不同或用户身份不同，都会导致失败。
- 成功表示企微发送接口确认成功，不表示接收人已读。

不要在普通桌面会话中编造 taskId 测试；应从第 8.2 节的企微任务开始，建立有效映射。

## 10. 停止、重启与配置更新

### 10.1 停止与日常启动

停止前先等待任务完成并回传，再在 Bot 终端按 `Ctrl+C`。MCP 由 Codex 管理，可通过服务管理或退出桌面停止。

关闭 Bot 不会自动取消已提交给 Codex 的工作，但会丢失待回传映射；需要中止工作时，在 Codex 中单独停止任务。

日常恢复顺序：带调试参数启动 Codex → 确认目标会话和 MCP → 启动 Bot。

### 10.2 修改配置后重启谁

| 修改项 | 需要重启 |
| --- | --- |
| BotId、Secret、AllowedUserIds、ThreadId | Bot |
| DevToolsUrl | Bot；同时确保 Codex 实际调试端口与之对应 |
| Tapd.ApiUser、Tapd.ApiPassword | Codex 管理的 MCP 子进程 |
| WeComBridge.PipeName | Bot 和 MCP |
| Codex MCP 的 command 或 args | 重载 MCP，必要时重启 Codex |
| 程序代码或发布版本 | 停止占用文件的 Bot/MCP，重新发布后启动两者 |

源码模式需先构建，将配置复制到输出目录。发布模式直接编辑发布目录，不能只改源码配置后期望已部署 EXE 自动生效。

升级前保存部署配置，等任务完成，再停止 Bot/MCP、发布新版本、核对配置并恢复运行。Bot 重启前未回传的任务不能通过原编号继续回传。

## 11. 常见问题与故障排查

### 11.1 按链路定位

依次检查：**企微是否投递消息 → 白名单是否通过 → CDP 页面是否可用 → 目标会话是否执行 → MCP 是否调用成功 → 管道及企微结果是否发送成功**。

| 现象或错误 | 常见原因 | 处理方法 |
| --- | --- | --- |
| 双击 EXE 后机器人没反应 | 默认 MCP 模式 | 在 PowerShell 加 `--bot` 启动 |
| 找不到 `appsettings.json` | 未放在程序目录 | 检查正在运行的 EXE 同目录，不要只看源码目录 |
| JSON 加载失败 | 引号、逗号或转义错误 | 对照模板修复并重启 |
| 提示填写 `WeCom:BotId` / `WeCom:Secret` | 配置缺失或读取了另一份文件 | 检查实际 EXE 路径和同目录配置 |
| 企微完全无回复 | Bot 未运行、认证或网络失败、消息未投递 | 查看 Bot 日志，确认机器人类型、凭据、群聊中的 `@` 对象；排除重复 Bot 实例 |
| “管理员尚未配置企微用户白名单” | AllowedUserIds 为空 | 填写成员 userid 并重启 Bot |
| “你没有权限” | userid 不在白名单 | 核对成员账号，不能用昵称代替 |
| “无法确定当前企微会话” | 上下文缺少 chatId | 核对消息来源和 SDK 支持的会话场景 |
| ThreadId 必须是 UUID | 填了标题、链接或其他编号 | 只保留本地会话 UUID，不带 `local:` 前缀 |
| DevToolsUrl 必须是回环 HTTP 地址 | 填了远程 IP、HTTPS 或 WebSocket URL | 改为本机 HTTP 基础地址 |
| 调试端点连接失败或超时 | 未开调试、端口不同或页面无响应 | 检查 `/json/list`；完全退出后带参数启动；整个桥接最多等待 20 秒 |
| “没有找到 Codex Desktop 页面目标” | 没有符合条件的页面 | 核对 `app://` 页面和 WebSocket 地址，确认端口属于 Codex |
| `thread_row_not_found` | ID 错误、侧边栏未展开、条目未加载或窗口不对 | 打开目标本地会话并显示条目，初次测试只保留一个主窗口 |
| `thread_activation_timeout` | 5 秒内未标记为活动会话 | 手动打开会话，检查桌面响应和版本兼容性 |
| `turn_active_stop_button_visible` | 会话仍在执行 | 等结束后再发，当前不排队 |
| `composer_not_found` | 编辑器不存在或页面结构变化 | 确认会话页面，检查桥接代码中的选择器 |
| 提示已提交但桌面没有执行 | 发送动作完成，未确认后端受理 | 检查目标窗口、输入框和桌面错误，确认后再决定重试 |
| Codex 看不到 MCP 工具 | 路径/参数错误、配置未加载或进程失败 | 检查 command、`--mcp`、同目录 JSON 和 MCP stderr |
| TAPD 提示凭据为空 | MCP 实际读取的配置未填写 | 修改 MCP 程序目录配置并重载 |
| TAPD 返回 401 / 403 | 认证失败或权限不足 | 检查 Basic Auth 凭据、API 授权与项目权限 |
| TAPD 返回空结果 | 项目、名称条件或可见权限不符 | 核对 workspace ID，按 TAPD API 规则调整查询条件 |
| TAPD 缺少 `data` 或解析错误 | 响应格式不符，也可能是业务错误 | 检查响应和 API 授权；当前未完整展开业务错误信息 |
| 回传管道超时或拒绝访问 | Bot 未运行、管道名或用户不同 | 确认同机同用户运行，PipeName 一致 |
| “任务编号不存在或已过期” | 编号错误、已发送、超过 24 小时或 Bot 重启 | 不要编造编号；丢失的映射不能靠重试恢复 |
| “企微消息推送失败” | 连接、会话权限、消息大小或平台限制 | 查看 Bot 日志，缩短摘要并检查连接 |
| Codex 已结束但没有企微结果 | 未调用回传工具或调用失败 | 查看该轮工具记录，当前没有自动转发最终回答的兜底 |

### 11.2 日志在哪里看

当前未配置持久化日志。Bot 日志在启动终端，MCP 日志在 Codex 的相应日志入口。

需要临时保存 Bot 日志时，在发布目录执行：

```powershell
.\TapdWeComMcpServer.exe --bot 2>> .\bot-error.log
```

这会追加 stderr；普通应用日志也写入 stderr，因此文件中不只包含错误。使用此方式时终端可能不再显示日志，需查看文件。日志不自动轮转，应定期清理；分享前检查是否包含任务内容或内部项目数据。

## 12. IIS、Docker 与长期运行

### 12.1 IIS

**当前不是 ASP.NET 网站，不能按普通网站发布到 IIS 后直接获得这套能力。** 它是控制台 Bot 加 stdio MCP，桌面桥接依赖登录用户的 Codex Desktop。

Windows 主机可以同时运行 IIS 和本项目，但本项目仍作为独立进程运行。IIS 应用池的账号、回收机制和桌面环境与当前运行前提不同，不应把应用池启动当成桌面桥接启动方式。

### 12.2 Docker

当前仓库没有 Dockerfile，也未验证完整容器链路。将 .NET 程序装进容器，不能直接获得现有“宿主机 Codex Desktop + 本机管道”的效果：

- 容器内 `127.0.0.1` 通常指向自身，当前桥接又只接受回环地址。
- 回传使用同机、当前用户限定的命名管道，不能直接当作容器与宿主机的通用通信协议。
- Codex Desktop 需要桌面环境，不能当作普通无界面容器进程运行。

**现有代码建议完整链路运行在同一台 Windows 桌面主机。** 单独隔离 TAPD 查询可另行设计，但需处理 stdio 客户端连接和结果回传，不是当前的一键部署能力。

### 12.3 长期运行

先在终端跑通，再考虑通过 Windows 任务计划程序，在用户登录后启动 Bot：

| 计划任务项目 | 建议值 |
| --- | --- |
| 运行用户 | 与 Codex Desktop 相同的 Windows 账号 |
| 登录选项 | 仅在该用户登录时运行 |
| 触发器 | 用户登录时，可延迟启动，为桌面应用留出准备时间 |
| 程序 | 发布目录的 `TapdWeComMcpServer.exe` 完整路径 |
| 参数 | `--bot` |
| 起始于 | 发布目录 |
| 已有任务正在运行 | 不启动新实例 |

该计划任务只启动 Bot。Codex 仍需独立启动、登录并开启调试端口，MCP 由 Codex 管理。当前没有 Windows Service 集成，不应直接注册为系统服务并假定可用。后台运行前应安排日志保存方式。

## 13. 当前能力边界与项目文件

### 13.1 TAPD 推送给我的消息，机器人能直接拿到吗

**当前不能自动读取 TAPD 应用推送到你个人企微会话里的通知。** 智能机器人的长连接是该机器人的入口，不是整个企微账号的消息订阅。

目前可把通知相关文本复制到机器人会话，或在支持的群聊发送文本并 `@` 机器人。项目只处理文本任务；转发的卡片、图片或附件没有解析流程，直接转发卡片不保证触发任务。

若要实现“收到 TAPD 缺陷分配通知后自动工作”，需另行接入 TAPD 支持的事件/Webhook 或轮询，并补充事件校验、去重、项目映射和调度。当前没有这些入口，也没有自动监听 TAPD 推送。

### 13.2 支持范围

| 能力 | 当前状态 |
| --- | --- |
| 企微智能机器人 WebSocket 长连接 | 支持 |
| 企微文本触发现有 Codex 本地会话 | 支持，受白名单和桌面状态限制 |
| 自动创建或按用户分配会话 | 未实现，固定使用 ThreadId |
| 查询 TAPD 需求 | 支持，通过 `/stories` 名称参数查询 |
| 查询缺陷、修改 TAPD 状态、写回评论 | 未实现 |
| 读取个人企微全部消息、自动接收 TAPD 通知 | 未实现 |
| 结果发回原企微会话 | 支持，需 Codex 调用回传工具 |
| 图片、语音、文件、卡片任务解析 | 未实现 |
| 排队、并发隔离、持久化和断点恢复 | 未实现 |
| 远程审批、实时进度同步 | 未实现 |
| 无桌面环境独立运行完整链路 | 当前不支持 |

桥接依赖 Codex Desktop 的 DOM 属性、编辑器和按钮行为，桌面更新后可能需要调整。它不是 Codex 官方稳定的远程任务接口，也不会自动安装、启动或登录 Codex。

### 13.3 项目文件

| 文件 | 作用 |
| --- | --- |
| [Program.cs](Program.cs) | 加载 JSON 配置、选择运行模式、注册服务和工具 |
| [WeBotHandler.cs](WeBotHandler.cs) | 接收企微文本、校验白名单、生成任务编号、提交桌面任务 |
| [Services/CodexDesktopBridge.cs](Services/CodexDesktopBridge.cs) | 通过 CDP 定位已有会话并模拟输入发送 |
| [Services/WeComTaskRegistry.cs](Services/WeComTaskRegistry.cs) | 在内存保存任务与企微会话映射，限制有效期 |
| [Services/WeComResultPipeServer.cs](Services/WeComResultPipeServer.cs) | 接收管道结果并通过企微长连接发送 |
| [Tools/TapdTools.cs](Tools/TapdTools.cs) | TAPD 需求查询工具 |
| [Tools/WeComTaskResultTools.cs](Tools/WeComTaskResultTools.cs) | 结果回传工具，通过管道联系 Bot |
| [TapdWeComMcpServer.csproj](TapdWeComMcpServer.csproj) | 目标框架、依赖、发布及配置复制规则 |
| `appsettings.json` | 本地业务配置，包含敏感凭据，应妥善保管 |




