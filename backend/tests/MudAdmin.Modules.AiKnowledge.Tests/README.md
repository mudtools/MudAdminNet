# MudAdmin.Modules.AiKnowledge.Tests

按 AIKnowledge 模块的生产目录归档（`modules/AIKnowledge/Core/**` 与 `Jobs/`）。

| 目录 | 覆盖能力 | 生产位置 |
| --- | --- | --- |
| `Chunking/` | 分块策略、表格/问答/区域分块、行分组、合并预设 | `Core/Application/Chunking` |
| `Indexing/` | 索引器、索引摘要、文件名加权嵌入 | `Core/Application/Indexing` |
| `Retrieval/` | 关键词/元数据检索、重排、融合、摘要高亮、召回评估 | `Core/Application/Retrieval` |
| `VectorStores/` | 向量协议、PgVector/Qdrant/内置存储、健康检查 | `Core/Persistence`（向量部分） |
| `VectorSync/` | 向量同步与落库 | `Core/Application/VectorSync` |
| `AccessControl/` | 知识库访问护栏、作用域解析 | `Core/Application/AccessControl` |
| `Queries/` | 目录/分块/文档工作台/运维查询 | `Core/Application/Queries`、`Core/ReadModels` |
| `Persistence/` | 仓储与 MCP 服务 SQLite | `Core/Persistence` |
| `Domain/` | 分块尺寸、文档摘要与进度、元数据模式、检索设置 | `Core/Domain` |
| `Jobs/` | 索引后台任务 | `Jobs/` |
| `Module/` | DI 装配与命令注册 | `Core` |
| `Testing/` | 共享测试桩，**不放用例** | — |

## 约定

- 一文件一测试类，文件名 = 类名；`AiKnowledgeFileNameWeightTests`、`AiMcpServerSqliteTests` 内的辅助类型留在原文件。
- 命名空间 = `MudAdmin.Modules.AiKnowledge.Tests.<目录>`。
- `RecallEvaluationTests` 用 `[CallerFilePath]` 定位同目录的 `Fixtures/`（召回基线），移动该文件时必须同时移动 `Fixtures/`。
