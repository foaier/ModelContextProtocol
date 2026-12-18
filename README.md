# Awesome-MCP

精选 MCP（Model Context Protocol）服务器与工具合集，覆盖浏览器自动化、Unity 与 Godot 游戏开发、Blender 创作、像素美术、音频与音乐、视频后期、创意工具和业务集成。这里收录本仓库维护的项目，也整理值得关注的上游开源项目；条目按用途分类，方便快速找到合适的 MCP。

> 这是社区项目清单，不代表与所列项目存在官方合作或背书。使用前请阅读各项目的文档、许可证和安全说明。

## 收录项目

### 浏览器自动化与调试

- [Chrome DevTools MCP](https://github.com/ChromeDevTools/chrome-devtools-mcp) — Chrome DevTools 官方团队维护的 MCP 服务，让 AI 编程助手控制并检查正在运行的 Chrome，可用于浏览器自动化、调试、网络分析和性能诊断。
- [Playwright MCP](https://github.com/microsoft/playwright-mcp) — Microsoft 的 Playwright MCP 服务，通过结构化的页面可访问性信息让 AI 与网页交互，适用于浏览器操作、页面探索和自动化测试。

### Unity 与游戏开发

- [Unity MCP（CoplayDev）](https://github.com/CoplayDev/unity-mcp) — 将 AI 助手连接到 Unity Editor，可管理资源、操作场景、编辑脚本并自动化 Unity 工作流。
- [Unity-MCP（IvanMurzak）](https://github.com/IvanMurzak/Unity-MCP) — 面向 Unity Engine 的 AI 开发与测试工具集，提供 MCP 工具、CLI 和 Skills，支持扩展 Unity 方法为 AI 可调用工具。
- [MCP for Unity（CoderGamester）](https://github.com/CoderGamester/mcp-unity) — Unity Editor MCP 插件，可连接 Cursor、Claude Code、Codex、Windsurf 等 AI 开发工具。

### Godot 与游戏开发

- [godot-mcp（Coding-Solo）](https://github.com/Coding-Solo/godot-mcp) — 提供启动 Godot 编辑器、运行项目和读取调试输出等工具。
- [godot-ai（hi-godot）](https://github.com/hi-godot/godot-ai) — 面向 Godot Engine 的 MCP 服务与 AI 工具集，提供简化的安装和使用体验。
- [Godot-MCP（IvanMurzak）](https://github.com/IvanMurzak/Godot-MCP) — 使用 C# 为 Godot Editor 提供 AI 工具，并支持连接 ai-game.dev 云服务。
- [Godot MCP Toolkit](https://github.com/NPGameDev/godot-mcp-toolkit) — Godot 4.2+ 编辑器插件，通过 MCP 操作场景、脚本、节点和 Playtest，并支持用 GDScript 扩展工具。
- [godot-mcp-runtime（Erodenn）](https://github.com/Erodenn/godot-mcp-runtime) — 使用 TypeScript 实现的轻量 MCP 服务，可驱动 Godot 4.x 游戏引擎。
- [godot-mcp（hybridindie）](https://github.com/hybridindie/godot-mcp) — 由 Godot 插件和 MCP 服务组成，可让 AI Agent 操作运行中的 Godot 编辑器。
- [godot-mcp-runtime（satelliteofloveabout）](https://github.com/satelliteofloveabout/godot-mcp-runtime) — 用户推荐的 Godot MCP 项目；目前该 GitHub 地址返回 404，项目能力暂无法核实。
- [meow-godot-mcp](https://github.com/MeowMeowZi/meow-godot-mcp) — 使用零依赖 GDExtension 插件实现的 Godot MCP 服务，用于 AI 驱动的编辑器控制。

### Blender 与 3D 创作

- [MCP for Blender（原 Blender MCP）](https://github.com/ahujasid/mcp-for-blender) — 将 Blender 连接到 AI 助手，可通过提示词辅助 3D 建模、创建场景和编辑场景内容。旧仓库地址 [ahujasid/blender-mcp](https://github.com/ahujasid/blender-mcp) 已重定向到此项目。
- [MeshMuse](https://github.com/liebridunin1973/meshmuse) — 用户推荐的 Blender/3D MCP 项目；目前该 GitHub 地址返回 404，项目能力暂无法核实。
- [Rust Blender MCP](https://github.com/EL4CTEO/rust-blender-mcp) — 使用 Rust 实现的 Blender MCP 服务，为 AI 助手提供与 Blender 交互的工具。

### 创意与设计工具

- [Photoshop MCP](https://github.com/alisaitteke/photoshop-mcp) — 将 Adobe Photoshop 的操作能力接入 MCP，可从支持的 AI 客户端调用 Photoshop 功能并完成图像编辑工作流。具体工具和运行要求请查看上游文档。

### 视频后期制作

- [DaVinci Resolve MCP](https://github.com/samuelgursky/davinci-resolve-mcp) — DaVinci Resolve Studio 的 MCP 集成，可让 AI 助手通过 MCP 调用 Resolve 工作流。
- [Premiere Pro MCP](https://github.com/leancoderkavy/premiere-pro-mcp) — 面向 Adobe Premiere Pro 的本地优先 MCP 服务，通过本机 CEP 桥接连接 Claude、Codex、Cursor 等客户端。
- [Shotcut MCP](https://github.com/matrodrigs/shotcut-mcp) — 面向 Shotcut 项目的事务型 MCP 服务，支持创建、编辑、校验、预览和渲染视频项目。

### 音频与音乐创作

- [MCP Muse](https://github.com/alextrzyna/mcp-muse) — 为 AI Agent 提供音乐创作相关能力；具体工具与运行要求请查看项目文档。
- [SFXMint MCP](https://github.com/sfxmint/sfxmint-mcp) — 搜索、试听和获取可免费用于应用与游戏的 CC0 音效，支持 WAV 和 MP3。
- [Orb Audio](https://github.com/stdevMac/orb-audio) — 面向 AI Agent 的文本转音效引擎，通过结构化规格生成 48 kHz 音频。
- [16bits Audio MCP](https://github.com/Matuyuhi/16bits-audio-mcp) — 使用 Zig 实现的轻量 MCP 服务，为游戏生成 16-bit WAV 格式的背景音乐、音效和提示音。
- [Audio Studio MCP](https://github.com/kanaworksai-hue/audio-studio-mcp) — 本地 AI 音频生成工具，可创作带人声歌曲、背景音乐和音效，并通过 MCP 接入客户端。

### 游戏音频与中间件

- [FMOD Studio MCP](https://github.com/EYamanS/fmod-studio-mcp) — 通过 FMOD Studio 脚本终端连接并操作 FMOD Studio，提供对应 Scripting API 的 MCP 工具。
- [Wwise-MCP](https://github.com/BilkentAudio/Wwise-MCP) — 通过 WAAPI 连接 Wwise Authoring，让 AI 客户端自动化和编排 Wwise 工作流。
- [UE-AUDIO-MCP](https://github.com/koshimazaki/UE-AUDIO-MCP) — 面向 Unreal Engine 的游戏音频系统生成工具，覆盖 Wwise、MetaSounds 和 Blueprint 工作流。

### 像素美术

- [Pixelbolt](https://github.com/skulitom/Pixelbolt) — 面向 AI Agent 的像素画与动画工具包，支持通过 JSON 配方生成 PNG、APNG 和精灵图集，并提供 CLI、MCP 服务和本地 Studio。
- [Aseprite MCP](https://github.com/diivi/aseprite-mcp) — 面向 Aseprite API 的 MCP 服务，可将像素画编辑器能力接入 AI 工作流。
- [Aseprite MCP Live](https://github.com/greenlogs/aseprite-mcp-live) — 支持实时读取和编辑 Aseprite 未保存画布、预览图像、撤销重做与基础动画，也提供 CLI 批处理能力。

### 业务与开发工作流

- [TapdWeComMcpServer](./TapdWeComMcpServer/README.md) — 本仓库维护的 C# MCP 项目，将企业微信智能机器人长连接、TAPD 需求查询与 Codex Desktop 会话桥接起来。可通过企微文本消息触发固定的 Codex 会话，并把任务结果回传到原会话。

## 项目导航

本仓库采用集合仓库结构，每个 MCP 项目放在独立子目录中：

```text
ModelContextProtocol/
└── TapdWeComMcpServer/
    ├── README.md
    └── TapdWeComMcpServer.csproj
```

本仓库维护的项目各自放在独立子目录中，并维护自己的使用说明。请从对应子项目的 README 查看配置、安装、运行方式及当前限制；清单中的外部项目请查看其上游仓库。

## 收录与维护约定

新增条目时，请提供：

- 项目名称和可访问的项目链接。
- 一句话说明它提供的 MCP 能力及主要使用场景。
- 合适的分类；本仓库内维护的项目优先链接到对应子目录 README。

描述应以项目自身文档为准。项目状态、工具能力和安装步骤可能随上游更新，使用前请回到原项目核实。
