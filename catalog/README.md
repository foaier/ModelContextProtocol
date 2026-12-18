# 市场目录抓取结果

抓取日期：2026-12-18。CSV 文件只收录目录条目中明确提供的开源仓库地址；官方网站、在线托管入口、文档页和无法确认源码的链接均被排除。

- [合并去重清单](./open-source-mcp-repositories.csv)
- [MCP Market 清单](./mcp-market-open-source.csv)
- [ModelScope MCP 清单](./modelscope-open-source.csv)
- [抓取元数据](./metadata.json)

字段：`catalog`、`name`、`url`、`description`、`categories`、`stars`、`license`、`source`。

ModelScope 清单受接口每个筛选条件 300 条的返回上限影响，目前不是全量；详情见 [抓取元数据](./metadata.json)。