# AI 能力：Microsoft Agent Framework（MAF）集成说明

- 版本：v1.3（2026-11-22，随 `ai-config-remediation-plan.md` P3 落地：用量归因 `sys_ai_usage`、
  用户默认偏好 `sys_ai_user_pref`、按模型每日配额、单层故障降级；`/ai/usage/overview`、`/ai/preference` 新端点，
  对话响应/SSE 帧新增 `modelKey`/`degradedFrom`）
- 上一版：v1.2（2026-11-22，随 `ai-config-remediation-plan.md` v2.0 落地：模型清单迁至 `sys_ai_model`、
  新增 `AiModelRegistry`（TTL 快照 + 广播失效）与 `/ai/model/*` 管理端点、Provider 按 `model_key` 缓存、
  会话快照带模型绑定、`Ai:BaseUrl/ApiKey/Model` 三键删除）
- 上一版：v1.1（2026-11-21：路由 `/snail-ai/*` → `/ai/*`、
  会话键按用户分区、权限收紧 `ai:chat:use`、新增 `/ai/config` 扩展字段与 `DELETE /ai/session/{id}`）
- 对应：`docs/dotnet10-migration-plan.md` §5.8（AI）/ §7（工程规范）
- 前置：无（MAF 走 NuGet 发行版，随 `dotnet restore` 还原）
- 依赖版本统一由 `backend/Directory.Packages.props` 管理；不再需要本地 `agent-framework` 源码仓库

## 1. 依赖来源

| 依赖 | 来源 | 版本 | 说明 |
|---|---|---|---|
| `Microsoft.Agents.AI` / `.Workflows` | NuGet | 1.25.0 | MAF Agent 与 Workflows 编排；版本写在 `Directory.Packages.props` |
| `Microsoft.Extensions.AI` / `.OpenAI` | NuGet（本机缓存） | 10.11.0 | MAF 的底层抽象（`IChatClient`/`AIFunction`/`ChatOptions`） |
| `OpenAI` | NuGet（本机缓存） | 2.14.0 | OpenAI 兼容端点（OpenAI/DeepSeek/通义兼容层/本地推理） |
| `ModelContextProtocol` / `.Core` | NuGet（本机缓存） | 2.2.0 | MCP 服务端（`McpServer` + `StreamableHttpServerTransport`）与**客户端**（`McpClient` + `HttpClientTransport`，把外部 MCP 工具并入 Agent） |

> 为什么 MCP 没有用 `ModelContextProtocol.AspNetCore`：当前环境离线且该包未缓存。
> `Microsoft.Agents.AI.Mcp` 只覆盖**客户端**（把 MCP 服务当工具），服务端 HTTP 传输由本仓
> `RuoYi.Api/Ai/McpEndpoint.cs` 直接适配 SDK 的 `StreamableHttpServerTransport`（协议解析、方法分发、
> 工具调用仍由 SDK 完成，不自研 JSON-RPC）。

## 2. 组件与调用链

```
POST /ai/chat                → IAiChatClient.ChatAsync      → Agent.RunAsync          → R<AiChatReply>
POST /ai/chat/stream         → IAiChatStreamClient.ChatStreamAsync → Agent.RunStreamingAsync → SSE
GET  /ai/config              → IAiRuntimeInfoProvider.GetAsync → R<AiRuntimeInfo>
DELETE /ai/session/{id}      → DeleteAiSessionCommand → IAiSessionStore.DeleteAsync → R<bool>
       └─ MafAiChatClient（Scoped，同时实现两个端口）
            ├─ IAiModelRegistry（AiModelRegistry, Singleton：sys_ai_model 快照 TTL 60s + 广播失效）
            ├─ IAiChatClientProvider（OpenAiChatClientProvider, Singleton）
            │     └─ OpenAI SDK → IChatClient（按 model_key 缓存，指纹 = BaseUrl|ModelName|ApiKey|Timeout）
            ├─ IAiUsageStore（P3：sys_ai_usage 追加写 + 当日计数，配额判定与用量归因）
            ├─ IEnumerable<AIFunction>（Api 注册，工具实现共用 IAiToolService）
            ├─ ChatClientAgent（指令 + ChatOptions.Tools + 函数自动调用）
            ├─ ICurrentUser（会话键按用户分区 + 用量归属）
            └─ ICacheStore（会话快照：ai:session:{userId}:{sessionId} = { modelKey, state }，TTL = Ai:SessionTtlMinutes）
```

P3 治理增强全部在 `MafAiChatClient` 收口（不散到控制器）：

| 能力 | 位置 | 语义 |
|---|---|---|
| 每日配额 | 调用前 `EnsureQuotaAsync` | 每用户每模型每日次数（`daily_quota=0` 不限），超限报业务错误且**不**降级 |
| 单层降级 | 调用阶段 catch / 流式首帧前 | 仅"首字节前"失败才换 `fallback_model_key`；配置错误（缺密钥）直报 |
| 用量归因 | `finally` 里 `RecordUsageAsync` | 一次请求一行（token/耗时/成败/降级来源），写失败只告警；配置错误与配额拒绝不落行 |

> 路由统一为 `/ai/*`（原 Java 侧车标识 `/snail-ai/*` 已随调度/AI 控制台重构一次性移除，不做双轨过渡）；
> 四个端点（含 `/ai/config`）统一权限码 `ai:chat:use`，控制器 `AiChatController` 类级标注。
> 会话键按登录用户分区 + `sessionId` 只作用户内序号（写入与删除同口径校验：非空、≤64 字符、不含 `:`），
> 杜绝凭 `sessionId` 续聊/清空他人会话；`ai:session:*` 已登记 `CacheCatalog`（运维可见/可清）。

流式端点（`POST /ai/chat/stream`，`text/event-stream`）：

| 帧 | 内容 |
|---|---|
| `event: message` | `{ sessionId, delta, done:false, modelKey, degradedFrom }`，逐增量下发（`degradedFrom` 仅在降级时非空，首帧即可显示） |
| `event: done` | `[DONE]` |
| `event: error` | `{ message }`（响应已开始，无法再改写成 R 错误体） |

关键点：

1. **会话续接**：`AIAgent.SerializeSessionAsync` 把 `AgentSession` 序列化为 JSON 存 Redis，下次按
   `ai:session:{userId}:{sessionId}` 反序列化恢复；缓存缺失/损坏时自动新建会话（不阻断对话）。
   前端有 `sessionId` 时只回传本轮用户消息（服务端快照已含历史），避免同一段对话下发两份。
   编排固定为发布快照声明的单一 Agent：模型、提示词、工具、MCP 服务与采样参数全部来自快照 + 关系表，
   部署层不再保留编排开关，也不存在第二套 Agent 实现。
2. **工具**：Api 侧通过 `AIFunctionFactory.Create` 注册 `AIFunction`（Scoped，闭包解析 `IAiToolService`），
   Agent 的 `ChatOptions.Tools` 直接使用；`/mcp` 的 `McpToolsetFactory` 只暴露内置只读工具
   `get_current_user`、`get_server_time`，业务工具不进入外部 MCP 目录。
   外部 MCP 服务由数据库 `sys_ai_mcp_server` 管理，`McpClientToolSource` 每次通过独立作用域读取启用目录，
   按“服务 ID + 配置 Version”隔离客户端和发现缓存；单服务故障只回退该服务同版本最近成功目录，
   停用或删除后不再返回旧工具。工具以稳定 `toolKey` 授权，默认拒绝，超管旁路。
3. **无状态约束**：每次调用创建 `ChatClientAgent`（薄包装，不持有连接）；`IChatClient` 单例缓存，
   避免每请求重建 HttpClient。

## 3. MCP 端点（/mcp，Streamable HTTP + 会话）

- 端点：`app.MapMudAdminMcp().RequireAuthorization()` → `MudAdmin.Api/Ai/McpEndpoint.cs`（POST 会话请求 / DELETE 终止会话 / GET 405）
- 工具集：`McpToolsetFactory.Create(scope.ServiceProvider)` 在会话独立 DI 作用域把内置 `IEnumerable<AIFunction>` 转成 `McpServerTool`
- 会话：`McpSessionStore` 维护 `Mcp-Session-Id → userId/transport/server/串行门/DI 作用域`
  - initialize（无会话头）→ 新建会话，回写 `Mcp-Session-Id` 响应头
  - 携带会话头 → 按“会话 ID + 当前用户”复用；跨用户访问按未知会话返回 404
  - 未知/过期/跨用户会话 → 404；空闲 30 分钟自动回收；`DELETE /mcp` → 204（同样校验会话归属）
  - 无会话头的非 initialize 请求 → 使用当前请求作用域一次性处理
- 响应：SDK 输出 `text/event-stream`；通知类请求返回 202
- 鉴权：强制 Bearer JWT；匿名请求不分配会话，无部署级免鉴权开关

能力边界（当前）：

| 能力 | 状态 | 说明 |
|---|---|---|
| initialize / ping / tools/list / tools/call | ✅ | SDK 全量协议处理 |
| 通知类请求（initialized/cancelled） | ✅ | 202 无内容 |
| 有状态会话（`Mcp-Session-Id`） | ✅ | 进程内会话表，30 分钟空闲回收，`DELETE` 终止；多实例需会话粘连 |
| 断线续传（resumability / `Last-Event-ID`） | ❌ | 未启用事件存储；客户端重试即重新调用 |
| 服务端推送流（GET /mcp） | ❌ | 返回 405；本端工具均为请求-响应式 |
| resources / prompts | ⚠️ | SDK 支持，未注册资源与提示词 |
| MCP 客户端（把外部 MCP 当工具） | ✅ | 数据库目录、配置版本缓存、逐服务故障回退、稳定 `toolKey` 角色授权 |

## 4. 配置项（`Ai` 节）

> **模型清单已迁出配置文件**（`docs/ai-config-remediation-plan.md`）：端点/密钥/上游模型名/模型级指令保存在
> `sys_ai_model` 表，由管理端「系统管理 → AI 模型配置」（`/ai/model/*`）维护，可热更；`Ai` 节只保留部署层开关与护栏。

| 键 | 默认 | 说明 |
|---|---|---|
| `Enabled` | false | 总开关/紧急熔断：与"至少一个启用模型"取 AND；关闭时 `/ai/chat` 返回明确错误，`/ai/config` 的 `enabled=false` 让前端展示引导态 |
| `SystemPrompt` | 中文助手提示词 | 全局默认指令；模型级 `system_prompt` 优先 |
| `TimeoutSeconds` | 60 | 全局超时上限：模型级 `timeout_seconds` 取 `min` |
| `MaxMessages` | 20 | 入站消息截断上限（模型级 `max_context_messages` 只能更小） |
| `SessionTtlMinutes` | 120 | 会话快照缓存 TTL |

> 编排策略不再是部署配置：`UseMultiAgent`、`UseSpecialistRouting`、`PlannerPrompt`、`OpsKeywords`、`OpsPrompt`、
> `GeneralPrompt` 已随旧多智能体/专家路由实现整体删除（智能体发布快照是唯一编排来源）。

已删除键：`BaseUrl`、`ApiKey`、`Model`（模型三元组入 `sys_ai_model`，不再保留文件兜底）、
`McpAllowAnonymous`、`McpServers`（`/mcp` 强制鉴权，外部服务改由 `sys_ai_mcp_server` 管理）。

## 5. 扩展指引

### 5.1 新增工具（两条通道）

1. 在 `IAiToolService`（`RuoYi.Api.Contracts/Ai`）加方法并在 `AiToolService` 实现；
2. `AiToolRegistration.AddRuoYiAiTools` 注册同名 `AIFunction`；
3. 完成 —— MCP 侧 `McpToolsetFactory` 会自动把该 AIFunction 暴露为 `McpServerTool`，无需再写一份。
   若某工具只给 Agent 用、不想暴露 MCP，则在 `McpToolsetFactory` 里按名称过滤。

### 5.2 升级 MAF

- 直接修改 `backend/Directory.Packages.props` 中的 `Microsoft.Agents.AI` 版本后执行 `dotnet restore`；
  无需本地源码或额外开关。
- 换成 `Microsoft.Agents.AI.OpenAI`（官方 `AsAIAgent` 扩展）：替换 `OpenAiChatClientProvider.Create`
  内部实现即可，`IAiChatClient` 契约与前端无感。

### 5.3 MAF 能力使用情况

| 能力 | 状态 | 落点 |
|---|---|---|
| ChatClientAgent（单 Agent） | ✅ | `MafAiChatClient` |
| 会话快照序列化/恢复 | ✅ | `SerializeSessionAsync`/`DeserializeSessionAsync` + Redis |
| AIFunction 工具与自动调用 | ✅ | `AiToolRegistration` |
| 流式输出（SSE） | ✅ | `RunStreamingAsync` + `SseClient`，`POST /ai/chat/stream` |
| 多智能体编排（Workflows，顺序） | ❌ 已移除 | 旧部署开关与 `MultiAgentAssistantWorkflow` 已删除，编排来源统一为智能体发布快照 |
| 专家路由（确定性） | ❌ 已移除 | 旧 `SpecialistRouter` 与关键词/双专家指令已删除，工具裁剪只由快照与关系表决定 |
| 条件分支 / Handoff 编排 | ⏳ 未接 | 说明：`WorkflowHostAgent` 要求工作流入口支持 ChatProtocol（`List<ChatMessage>` + `TurnToken`），自定义 Executor 不能作为入口；条件路由需用 `HandoffWorkflowBuilder`（模型输出 `handoff_to_*` 工具调用）或前置 Agent 作为入口 |
| 会话持久化到数据库 | ⏳ 未接 | 实现 `AgentSessionStore`，替换现有 `ICacheStore` 方案 |
| MCP 客户端工具 | ✅ | `McpClientToolSource`：`McpClient` + `HttpClientTransport` + `ListToolsAsync`，并入 `ChatOptions.Tools` |
| 多模型选择（运营层清单） | ✅ | `sys_ai_model` + `AiModelRegistry`（TTL 快照 + 广播失效）+ `IAiChatClientProvider`（按 `model_key` 缓存）；`/ai/model/*` 管理，`/ai/chat` 传 `modelKey`，切换模型即重置会话 |
| 用量归因（P3） | ✅ | `IAiUsageStore` + `sys_ai_usage`：一次请求一行（token/耗时/成败/`degraded_from`），`GET /ai/usage/overview` 聚合 |
| 用户默认偏好（P3） | ✅ | `IAiUserPreferenceStore` + `sys_ai_user_pref`：`POST /ai/preference` 保存，`/ai/config.userDefaultModelKey` 读取（悬空自动忽略） |
| 每日配额（P3） | ✅ | `sys_ai_model.daily_quota`：调用前按 `sys_ai_usage` 当日行数校验，超限拒绝且不降级 |
| 故障降级（P3） | ✅ | `sys_ai_model.fallback_model_key`：仅调用阶段失败且首字节前单层降级，`AiChatReply.degradedFrom` / SSE 帧 `modelKey`+`degradedFrom` 显式可见 |

## 6. 测试

| 层 | 用例 |
|---|---|
| 单元（`tests/RuoYi.UnitTests/AiTests.cs`） | 未启用/空消息报错、Agent 回复与会话 id、会话快照写入与续接、损坏快照降级、消息截断、AIFunction 注册与调用、工具服务输出、流式增量与 done 帧、未启用时首帧前报错、多智能体：规划→回答两次调用、只返回最终文本、流式只下发回答增量、**专家路由：运维挂工具/闲聊不挂/关闭时用全局配置、关键词判定表驱动**、**会话键用户隔离（`AiSessionKeys.IsValid` 表驱动、非法标识拒绝续聊、删除只命中本人命名空间）** |
| 契约（`tests/RuoYi.ContractTests/McpEndpointTests.cs`） | initialize 协议版本/serverInfo、tools/list 内置工具、tools/call 结果、未登录提示、通知 202、非 JSON 415、会话 id 分配与跨请求复用、未知会话 404、DELETE 后失效 |
| 契约（`tests/RuoYi.ContractTests/McpClientToolSourceTests.cs`） | MCP 客户端回环：连接 → 列举 → 调用工具；未配置返回空；远端不可用降级为空工具集 |
| 契约（`tests/RuoYi.ContractTests/SchedulerAiEndpointTests.cs`） | `/ai/*`、`/ai/model/*`、`/ai/usage/overview`、`/ai/preference` 与 `/monitor/job/{overview,instances,trigger,pause,resume,{name}/pause,{name}/resume}` 存在性、"匿名 → HTTP 200 + 业务码 401"、旧 `/snail-ai/*` 前缀已从路由面移除 |
| 契约（`tests/RuoYi.ContractTests/SeedPermissionCoverageTests.cs`） | 核心种子按钮权限码必须被控制器使用（孤儿权限点即失败）、`ai:model:*` 必须有按钮、AI 模型菜单挂在系统目录且隐藏 |
| 单元（`tests/RuoYi.UnitTests/AiModelTests.cs`/`AiModelEncryptionTests.cs`） | 模型聚合不变量、命令 Handler（唯一性/默认项互斥/停用与删除保护）、Registry（默认解析/TTL/库异常回落/释放消失模型/广播）、Provider（指纹重建/Release/缺密钥）、连通性测试（缺密钥返回 `success=false` 而非抛异常）、**密钥列加密生效性（sqlite：库里 `ENC_`、读回明文、实体更新重新加密、写回不改密钥不二次加密）**、**P3 降级链与配额（自环拒绝/空串清除/配额夹取/目标必须存在且启用/改标识与删除清理降级链）** |
| 单元（`tests/RuoYi.UnitTests/AiUsageStoreTests.cs`，sqlite） | 用量落库走真实映射（`is_stream`/`degraded_from` 列名）、按用户+模型隔离计数、昨天及更早不计入今日配额 |
| 单元（`tests/RuoYi.UnitTests/AiTests.cs` P3 段） | 非流式/流式成功与失败的用量行、配额超限拒绝且不落行、配额未超限放行、非流式首字节前降级、流式首帧前降级（帧带 `modelKey`+`degradedFrom`）、已产出内容后失败不降级、降级目标不可用直接抛原异常 |

离线全部可跑（用桩 `IChatClient`，不访问模型）。
