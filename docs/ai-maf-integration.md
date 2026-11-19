# AI 能力：Microsoft Agent Framework（MAF）集成说明

- 版本：v1.0（2026-11-19）
- 对应：`docs/dotnet10-migration-plan.md` §5.8（AI）/ §7（工程规范）
- 前置：本地 MAF 源码仓库 `D:\Repos\agent-framework\dotnet`（1.22.0，net10.0 目标）

## 1. 依赖来源

| 依赖 | 来源 | 版本 | 说明 |
|---|---|---|---|
| `Microsoft.Agents.AI` | **本地源码 ProjectReference** | 1.22.0（仓库版本） | `Directory.Build.props` 的 `MafRepoRoot` 指向本地仓库；可用 `-p:MafRepoRoot=<path>` 覆盖 |
| `Microsoft.Extensions.AI` / `.OpenAI` | NuGet（本机缓存） | 10.11.0 | MAF 的底层抽象（`IChatClient`/`AIFunction`/`ChatOptions`） |
| `OpenAI` | NuGet（本机缓存） | 2.14.0 | OpenAI 兼容端点（OpenAI/DeepSeek/通义兼容层/本地推理） |
| `ModelContextProtocol` / `.Core` | NuGet（本机缓存） | 2.2.0 | MCP 服务端（`McpServer` + `StreamableHttpServerTransport`） |

> 为什么 MCP 没有用 `ModelContextProtocol.AspNetCore`：当前环境离线且该包未缓存。
> `Microsoft.Agents.AI.Mcp` 只覆盖**客户端**（把 MCP 服务当工具），服务端 HTTP 传输由本仓
> `RuoYi.Api/Ai/McpEndpoint.cs` 直接适配 SDK 的 `StreamableHttpServerTransport`（协议解析、方法分发、
> 工具调用仍由 SDK 完成，不自研 JSON-RPC）。

## 2. 组件与调用链

```
POST /snail-ai/chat
  └─ SnailAiController（R<T> 包装）
       └─ IAiChatClient（MafAiChatClient, Scoped）
            ├─ IAiChatClientProvider（OpenAiChatClientProvider, Singleton）
            │     └─ OpenAI SDK → IChatClient（按 BaseUrl/Model/Key/Timeout 指纹缓存）
            ├─ IEnumerable<AIFunction>（Api 注册，工具实现共用 IAiToolService）
            ├─ ChatClientAgent（指令 + ChatOptions.Tools + 函数自动调用）
            │     └─ RunAsync(messages, AgentSession)
            └─ ICacheStore（会话快照：ai:session:{sessionId}，TTL = Ai:SessionTtlMinutes）
```

关键点：

1. **会话续接**：`AIAgent.SerializeSessionAsync` 把 `AgentSession` 序列化为 JSON 存 Redis，下次按
   `SessionId` 反序列化恢复；缓存缺失/损坏时自动新建会话（不阻断对话）。
2. **工具**：Api 侧通过 `AIFunctionFactory.Create` 注册 `AIFunction`（Scoped，闭包解析 `IAiToolService`），
   Agent 的 `ChatOptions.Tools` 直接使用；MCP 侧 `RuoYiMcpTools` 调用同一个 `IAiToolService`，两条通道语义一致。
3. **无状态约束**：每次调用创建 `ChatClientAgent`（薄包装，不持有连接）；`IChatClient` 单例缓存，
   避免每请求重建 HttpClient。

## 3. MCP 端点（POST /mcp）

- 注册：`AddMcpServer(options => ...).WithTools<RuoYiMcpTools>()`（`Program.cs`）
- 端点：`app.MapRuoYiMcp()` → `RuoYi.Api/Ai/McpEndpoint.cs`
  - 请求体（JSON-RPC）用 `McpJsonUtilities.DefaultOptions` 反序列化为 `JsonRpcMessage`
  - `StreamableHttpServerTransport { Stateless = true }` + `McpServer.Create(transport, options, loggerFactory, RequestServices)`
  - 响应按 SDK 输出回写 `text/event-stream`；通知类请求返回 202
  - 鉴权：默认 `RequireAuthorization()`（Bearer JWT）；`Ai:McpAllowAnonymous=true` 仅用于联调/契约测试
- 工具：`[McpServerToolType]` + `[McpServerTool(Name=...)]`，方法体委托 `IAiToolService`

能力边界（当前）：

| 能力 | 状态 | 说明 |
|---|---|---|
| initialize / ping / tools/list / tools/call | ✅ | SDK 全量协议处理 |
| 通知类请求（initialized/cancelled） | ✅ | 202 无内容 |
| 有状态会话（Mcp-Session-Id / resumability） | ❌ | 采用 Stateless；工具为只读查询，无续接需求 |
| resources / prompts | ⚠️ | SDK 支持，未注册资源与提示词 |
| MCP 客户端（把外部 MCP 当工具） | ❌ | 未接入；需要时加 `Microsoft.Agents.AI.Mcp` + `McpClient.CreateAsync` |

## 4. 配置项（`Ai` 节）

| 键 | 默认 | 说明 |
|---|---|---|
| `Enabled` | false | 关闭时 `/snail-ai/chat` 返回明确错误，`/snail-ai/config` 告知前端隐藏入口 |
| `BaseUrl` | `https://api.openai.com/v1` | OpenAI 兼容根地址（含 `/v1`） |
| `ApiKey` | 空 | 生产用环境变量/密钥服务注入，不落 appsettings |
| `Model` | `gpt-4o-mini` | 模型名 |
| `SystemPrompt` | 中文助手提示词 | 作为 Agent 指令（Instructions） |
| `TimeoutSeconds` | 60 | 单次 HTTP 超时 |
| `MaxMessages` | 20 | 入站消息截断上限（保留最近 N 条） |
| `SessionTtlMinutes` | 120 | 会话快照缓存 TTL |
| `McpAllowAnonymous` | false | MCP 端点免鉴权（仅联调） |

## 5. 扩展指引

### 5.1 新增工具（两条通道）

1. 在 `IAiToolService`（`RuoYi.Api.Contracts/Ai`）加方法并在 `AiToolService` 实现；
2. `AiToolRegistration.AddRuoYiAiTools` 注册同名 `AIFunction`；
3. `RuoYiMcpTools` 加一个 `[McpServerTool(Name = 同一名称)]` 方法转调。
   若只需给 Agent 用、不暴露 MCP，则只做第 1、2 步。

### 5.2 升级/切换 MAF 来源

- 继续用本地源码：`dotnet build -p:MafRepoRoot=D:\Repos\agent-framework\dotnet`
- 改为 NuGet（发布版存在时）：把 `RuoYi.Infrastructure.csproj` 的 `ProjectReference` 换成
  `PackageReference Include="Microsoft.Agents.AI"`，并在 `Directory.Packages.props` 固定版本；
  `MafRepoRoot` 属性可移除。
- 换成 `Microsoft.Agents.AI.OpenAI`（官方 `AsAIAgent` 扩展）：替换 `OpenAiChatClientProvider.Create`
  内部实现即可，`IAiChatClient` 契约与前端无感。

### 5.3 后续可接的 MAF 能力

| 能力 | 接入点 |
|---|---|
| 流式输出（SSE） | `AIAgent.RunStreamingAsync` + 现有 `IAsyncEnumerable` 管道；`/snail-ai/chat/stream` |
| 多智能体编排（Workflows） | `Microsoft.Agents.AI.Workflows`，在 `MafAiChatClient` 内替换单 Agent |
| 会话持久化到数据库 | 实现 `AgentSessionStore`，替换现有 `ICacheStore` 方案 |
| MCP 客户端工具 | `Microsoft.Agents.AI.Mcp` 的 `McpClient`/`McpClientTool` 转成 `AITool` 注入 `ChatOptions.Tools` |

## 6. 测试

| 层 | 用例 |
|---|---|
| 单元（`tests/RuoYi.UnitTests/AiTests.cs`） | 未启用/空消息报错、Agent 回复与会话 id、会话快照写入与续接、损坏快照降级、消息截断、AIFunction 注册与调用、工具服务输出 |
| 契约（`tests/RuoYi.ContractTests/McpEndpointTests.cs`） | initialize 协议版本/serverInfo、tools/list 内置工具、tools/call 结果、未登录提示、通知 202、非 JSON 415 |

离线全部可跑（用桩 `IChatClient`，不访问模型）。
