# AI 能力：Microsoft Agent Framework（MAF）集成说明

- 版本：v1.4（2026-12-03，全链路验收与修复：会话历史已入库（非 Redis 快照）、附件/知识库/智能体资产/
  工具授权/多端对话补齐文档；修复历史字符预算裁剪非连续、模型级指令与上下文上限未生效、
  配额 DB 兜底把失败调用计入等问题）
- 上一版：v1.3（2026-11-22，随 `ai-config-remediation-plan.md` P3 落地：用量归因 `sys_ai_usage`、
  用户默认偏好 `sys_ai_user_pref`、按模型每日配额、单层故障降级；`/ai/usage/overview`、`/ai/preference` 新端点，
  对话响应/SSE 帧新增 `modelKey`/`degradedFrom`）
- 上一版：v1.2（2026-11-22，模型清单迁至 `sys_ai_model`，新增 `AiModelRegistry` 与 `/ai/model/*` 管理端点）
- 上一版：v1.1（2026-11-21，路由 `/snail-ai/*` → `/ai/*`、会话按用户隔离、权限收紧 `ai:chat:use`）
- 对应实现：`backend/framework/MudAdmin.Ai`、`backend/framework/MudAdmin.Documents`、
  `backend/modules/MudAdmin.Modules.AiKnowledge`、`backend/hosts/MudAdmin.Api/Ai`
- 依赖版本统一由 `backend/Directory.Packages.props` 管理；不需要本地 `agent-framework` 源码仓库

## 1. 依赖来源

| 依赖 | 来源 | 版本 | 说明 |
|---|---|---|---|
| `Microsoft.Agents.AI` | NuGet | 1.28.0 | `ChatClientAgent` / `AgentResponse(Update)` / `AgentSession` |
| `Microsoft.Extensions.AI` / `.OpenAI` | NuGet | net10：10.11.1 / net11：11.0.1 | `IChatClient`、`AITool`/`AIFunction`、`ChatOptions`；按 TFM 条件引用 |
| `OpenAI` | NuGet | 2.15.0 | OpenAI 兼容端点（OpenAI/DeepSeek/通义兼容层/本地推理） |
| `ModelContextProtocol.Core` | NuGet | 2.4.0 | MCP **服务端**（`McpServer` + `StreamableHttpServerTransport`）与**客户端**（`McpClient` + `HttpClientTransport`） |
| `NPOI` / `PDFsharp-MigraDoc` / `PdfPig` | NuGet | 见 CPM | `MudAdmin.Documents`：附件与知识库文档文本抽取 |

> `/mcp` 服务端没有使用 `ModelContextProtocol.AspNetCore`：协议解析、方法分发与工具调用由
> `ModelContextProtocol.Core` 完成，本仓 `backend/hosts/MudAdmin.Api/Ai/McpEndpoint.cs` 只适配
> `StreamableHttpServerTransport`，不自研 JSON-RPC。

## 2. 组件与调用链

| 端点 | 入口 | 结果 |
|---|---|---|
| `POST /ai/chat` | `IAiChatClient.ChatAsync` → `Agent.RunAsync` | `R<AiChatReply>` |
| `POST /ai/chat/stream` | `IAiChatStreamClient.ChatStreamAsync` → `Agent.RunStreamingAsync` | SSE |
| `POST /ai/attachment` | `UploadSysOssStreamCommand` | `R<SysOssUploadVo>`（只落 OSS，字节不入会话库） |
| `GET /ai/config` | `IAiRuntimeInfoProvider.GetAsync` | `R<AiRuntimeInfo>` |
| `POST /ai/preference` | `SetAiUserPreferenceCommand` | 个人默认模型 |
| `POST/DELETE /ai/consent` | `SetAiAttachmentConsentCommand` | 附件使用条款确认/撤回（幂等） |
| `GET /ai/session/list`、`GET /ai/session/{id}/turns` | 会话读模型 | 服务端历史分页 |
| `DELETE /ai/session/{id}`、`POST /ai/session/{id}/rollback` | 会话命令 | 删除会话 / 回滚最后一轮 |
| `GET /ai/usage/overview` | 用量读模型 | 运营看板聚合 |

```
MafAiChatClient（Scoped，同时实现 IAiChatClient / IAiChatStreamClient）
  ├─ IAiModelRegistry（AiModelRegistry，Singleton：sys_ai_model 快照 TTL 60s + 广播失效）
  ├─ IAiChatClientProvider（OpenAiChatClientProvider，Singleton：按 model_key 缓存 IChatClient）
  ├─ IAiAgentRuntimeReader（发布快照：模型/提示词/工具/MCP/采样参数/编排预算）
  ├─ AiToolCatalog（内置 AIFunction + 业务只读工具 + 外部 MCP 工具的唯一合并与授权裁决点）
  ├─ IAiChatSessionStore（sys_ai_chat_session / sys_ai_chat_turn：服务端历史 + 摘要 + 回滚）
  ├─ IAiUsageStore / IAiQuotaReserver（sys_ai_usage + Redis INCR 原子预扣）
  ├─ IAiContentMasker（敏感词滑窗掩码，Web 宿主覆盖为真实实现）
  ├─ IAiContextSummarizer（被裁剪历史的 LLM 摘要，失败回退规则摘要）
  ├─ IAiAttachmentContentLoader（按 ossId 校验归属、体积、文档抽取、图片字节）
  ├─ IKnowledgeRetriever（AiKnowledge 模块：多向量 RRF 融合检索 + 引用）
  ├─ IAiUserPreferenceStore（sys_ai_user_pref：默认模型 + 附件同意）
  └─ ICurrentUser / ICurrentClientDomain / TimeProvider / IOptionsMonitor<AiOptions>
```

治理能力全部收敛在 `MafAiChatClient`（不散到控制器）：

| 能力 | 位置 | 语义 |
|---|---|---|
| 每日配额 | 调用前 `ReserveQuotaAsync` | 每用户每模型每日次数（`daily_quota=0` 不限）；Redis 原子预扣，超限拒绝且**不**降级 |
| 单层降级 | 非流式 catch / 流式首帧前 | 仅"首字节前"失败才换 `fallback_model_key`；配置错误（缺密钥/缺视觉）直报 |
| 用量归因 | `finally` 里 `RecordUsageAsync` | 一次请求一行（token/耗时/成败/降级来源），写失败只告警；配置错误与配额拒绝不落行 |
| 附件 | `PrepareAsync` + loader | 开关 → 显式同意 → 视觉能力 → 归属/体积/字符上限，任一失败显式报错 |
| 上下文裁剪 | `FindContextAsync` | 最近 N 轮 + 字符预算（知识上下文优先占额），保留区必须是连续时间后缀 |
| 摘要压缩 | `IAiContextSummarizer` | 有裁剪时生成摘要并落库缓存；摘要调用不计配额、不写用量 |
| 知识召回 | `IKnowledgeRetriever` | 有引用才调模型；零命中返回 `no_hit` 回复；检索故障返回 `retrieval_unavailable` |

> 路由统一为 `/ai/*`，旧 `/snail-ai/*` 已一次性移除，不做双轨过渡。
> 对话与会话端点统一权限码 `ai:chat:use`，并通过 `[ClientAccess("admin,biz","pc,app")]` 放行三端；
> 治理端点（`/ai/model`、`/ai/agent`、`/ai/prompt`、`/ai/mcp-server`、`/ai/tool`、`/ai/usage`）
> 保持管理端默认域，权限码见 `docs/ai-menu-permission-restructure-plan.md`。
> 会话标识写入与读取同口径校验（非空、≤64 字符、不含 `:`），所有会话读写都以 `user_id + session_id` 为前置条件。

流式端点（`POST /ai/chat/stream`，`text/event-stream`）：

| 帧 | 内容 |
|---|---|
| `event: message` | `{ sessionId, delta, done:false, modelKey, degradedFrom, phase?, phaseText?, citations?, agentId?, agentVersionId? }` |
| `event: done` | `[DONE]` |
| `event: error` | `{ code, message }`（`code` 见 `AiChatErrorCodes`，前端只按码分流） |
| 注释帧 | `: ping`（15s 心跳，解析器忽略） |

关键点：

1. **会话续接**：历史由 `sys_ai_chat_session` / `sys_ai_chat_turn` 提供，客户端每轮只提交 1 条 user 消息
   （ADR-01，客户端不能伪造 assistant/system）。模型、智能体、发布版本或活跃窗口任一变化即重置上下文，
   流式首帧下发一次 `phase=context_reset`；历史仍保留，可由会话列表回看。
2. **写入口径**：增量先累积在内存，产出可见内容后经 `AppendAiChatTurnCommand` 一次性写 user + assistant 两行；
   失败/零产出不落库，用户中止且已有增量时保存部分内容。
3. **工具**：Agent 的工具集同时受模型能力、发布快照与用户授权三重约束；外部 MCP 服务由
   `sys_ai_mcp_server` 管理，按"服务 ID + 配置 Version"隔离客户端与发现缓存，单服务故障回退同版本最近目录，
   停用/删除后不再返回旧工具。工具以稳定 `toolKey` 授权，默认拒绝，超管旁路。
4. **无状态约束**：每次请求创建 `ChatClientAgent`（薄包装，不持有连接）；`IChatClient` 单例缓存，
   避免每请求重建 HttpClient。

## 3. MCP 端点（/mcp，Streamable HTTP + 会话）

- 端点：`app.MapMudAdminMcp().RequireAuthorization()` → `backend/hosts/MudAdmin.Api/Ai/McpEndpoint.cs`
  （POST 会话请求 / DELETE 终止会话 / GET 405）
- 工具集：`McpToolsetFactory.Create(scope.ServiceProvider, user)` 把 `AiToolRegistration.CreateFunctions`
  注册的内置只读工具转成 `McpServerTool`；业务工具与外部 MCP 工具**不**进入外部 MCP 目录
- 会话：`McpSessionStore` 维护 `Mcp-Session-Id → userId/transport/server/串行门/DI 作用域`
  - initialize（无会话头）→ 新建会话，回写 `Mcp-Session-Id` 响应头；单用户最多 8 个、全局最多 256 个
  - 携带会话头 → 按"会话 ID + 当前用户"复用；跨用户访问按未知会话返回 404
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

## 4. 配置项

> **模型清单已迁出配置文件**：端点/密钥/上游模型名/模型级指令保存在 `sys_ai_model` 表；
> 提示词、工具白名单、MCP 服务引用、采样参数与编排预算来自智能体**发布快照**（`/ai/agent/*` 发布冻结）。
> `Ai` 节只保留部署层开关与护栏。

`appsettings.json` / `appsettings.Shared.json` 的 `Ai` 节：

| 键 | 默认 | 说明 |
|---|---|---|
| `Enabled` | false | 总开关/紧急熔断：与"至少一个启用模型"取 AND；关闭时 `/ai/chat` 明确报错、`/ai/config.enabled=false` |
| `SystemPrompt` | 中文助手提示词 | 全局**兜底**指令：仅在发布快照提示词与模型级 `system_prompt` 都为空时生效 |
| `TimeoutSeconds` | 60 | 全局超时上限：模型级 `timeout_seconds` 取 `min` |
| `MaxMessages` | 20 | 单次请求的入站消息条数上限（超过直接拒绝；服务端历史不占该额度） |
| `SessionTtlMinutes` | 120 | 会话**活跃窗口**（分钟）：超时未续聊则重置上下文（历史仍在库中） |
| `Attachment:Enabled` | true | 附件总开关；关闭后请求携带附件一律拒绝 |
| `Attachment:RequireConsent` | true | 是否要求先确认"内容将发送给第三方模型" |
| `Attachment:MaxFiles/MaxImages/MaxBytes/MaxFileChars/MaxTotalChars/MaxPdfPages` | 见 `AiOptions` | 附件护栏（超限显式报错） |
| `Rag:*` | 见 `appsettings.Shared.json` | 知识索引与召回护栏（字节/字符/页数/超时/批量/租约/重试） |
| `VectorStore:*` | `BuiltIn` | 向量存储（BuiltIn / PgVector / Qdrant），连接信息仅由部署注入 |

模型级字段的生效口径：

- `timeout_seconds`：与全局 `TimeoutSeconds` 取 `min`。
- `max_context_messages`：0 = 只使用智能体编排预算；非 0 时与编排预算取较小值（只收紧、不放大）。
- `system_prompt`：仅当发布快照冻结提示词为空时作为兜底，再空则回退 `Ai:SystemPrompt`。

已删除键：`BaseUrl`、`ApiKey`、`Model`（模型三元组入 `sys_ai_model`）、
`McpAllowAnonymous`、`McpServers`（`/mcp` 强制鉴权，外部服务改由 `sys_ai_mcp_server` 管理）、
`UseMultiAgent`、`UseSpecialistRouting`、`PlannerPrompt`、`OpsKeywords`、`OpsPrompt`、`GeneralPrompt`
（旧多智能体/专家路由整体删除，发布快照是唯一编排来源）。

新增/删除配置键必须同步 `backend/config.manifest.json`（门禁 `ContractTests`/`ArchTests` 双向校验）。

`Ai:Rag` 节在 [`ai-knowledge-base-enhancement-plan.md`](./ai-knowledge-base-enhancement-plan.md)（F-21~F-33）实施后新增的 12 个键：

| 键 | 默认 | 说明 |
|---|---|---|
| `Rag:ChunkCoordinateStrict` | true | 每次索引逐块校验坐标契约（`Text == PrefixText + 原文[Start,End)`），破坏即索引失败 |
| `Rag:QueryCondenseEnabled` | true | 多轮查询改写（F-21）开关 |
| `Rag:QueryCondenseMaxHistoryTurns` | 3 | 改写回看的历史轮次数（1~10） |
| `Rag:QueryCondenseMaxOutputChars` | 200 | 改写结果字符上限（16~2000） |
| `Rag:QueryCondenseTimeoutSeconds` | 3 | 改写独立超时；超时降级为原问题 |
| `Rag:QueryExpandEnabled` | false | Multi-Query 扩展（F-29）开关（默认关闭） |
| `Rag:QueryExpandMaxVariants` | 3 | 扩展变体条数上限（1~10） |
| `Rag:QueryExpandTimeoutSeconds` | 3 | 扩展独立超时；超时降级为只用原问题 |
| `Rag:EmbeddingCacheEnabled` | true | Embedding 缓存（F-28）开关 |
| `Rag:EmbeddingCacheTtlSeconds` | 3600 | 缓存 TTL（必须为正数） |
| `Rag:VectorSyncMaxRetries` | 3 | 远端向量写入瞬时错误重试次数（0~5，0 = 不重试；F-27） |
| `Rag:VectorSyncRetryBaseMs` | 200 | 退避基数：200/800/3200ms × [0.8,1.2] 抖动 |

> 取值域由 `framework/MudAdmin.Infrastructure/Configuration/ConfigConsistencyValidator.cs` 在启动期校验，越界直接拒绝启动。知识库级分块目标/重叠字符数（F-33）**不在配置里**，由 `ai_knowledge.chunk_target_chars` / `chunk_overlap_chars` 两列承载（可空 = 沿用全局 `Rag:ChunkTargetChars` / `Rag:ChunkOverlapChars`）。

## 5. 扩展指引

### 5.1 新增 Agent 工具（两条通道）

1. 在 `IAiToolService`（`backend/framework/MudAdmin.Api.Contracts/Ai`）加方法并在 `AiToolService` 实现；
2. `AiToolRegistration.CreateFunctions` 注册同名 `AIFunction`；
3. MCP 侧 `McpToolsetFactory` 会自动把它暴露为 `McpServerTool`，无需再写一份。
   若某工具只给 Agent 用、不想暴露 MCP，则在 `McpToolsetFactory` 里按名称过滤；
   业务类只读工具放 `IAiBusinessToolService`，由 `AiToolCatalog` 统一裁决可见性。

### 5.2 升级 MAF

- 修改 `backend/Directory.Packages.props` 中的 `Microsoft.Agents.AI` / `Microsoft.Extensions.AI` 版本后
  执行 `dotnet restore`；无需本地源码或额外开关。
- 换成 `Microsoft.Agents.AI.OpenAI`（官方 `AsAIAgent` 扩展）：替换 `OpenAiChatClientProvider.Create`
  内部实现即可，`IAiChatClient` 契约与前端无感。

### 5.3 MAF 能力使用情况

| 能力 | 状态 | 落点 |
|---|---|---|
| ChatClientAgent（单 Agent） | ✅ | `MafAiChatClient` |
| 服务端会话历史（数据库） | ✅ | `sys_ai_chat_session` / `sys_ai_chat_turn` + `AiChatSessionStore`（回滚/删除/分页） |
| 智能体发布快照 | ✅ | `sys_ai_agent*` + `AiAgentRuntimeReader`：模型/提示词/工具/MCP/采样/编排冻结 |
| AIFunction 工具与自动调用 | ✅ | `AiToolRegistration` + `AiToolCatalog`（内置/业务/MCP 三源授权合并） |
| 流式输出（SSE） | ✅ | `RunStreamingAsync` + `SseClient`，`POST /ai/chat/stream` |
| 对话附件 | ✅ | `AiAttachmentContentLoader`：文本抽取 + 图片字节 + 归属/体积/字符护栏 |
| 知识库与引用 | ✅ | `MudAdmin.Modules.AiKnowledge`：索引任务 + 向量/关键词双通道 RRF 融合 + 可选 Rerank 重排（未配置自动降级）+ `retrieval_unavailable` 错误码 |
| 上下文摘要压缩 | ✅ | `AiContextSummarizer` + `sys_ai_chat_session.summary/summary_seq` |
| 内容掩码 | ✅ | `IAiContentMasker`（默认直通，Web 宿主覆盖为敏感词滑窗实现） |
| 多智能体编排（Workflows，顺序） | ❌ 已移除 | 编排来源统一为智能体发布快照 |
| 专家路由（确定性） | ❌ 已移除 | 工具裁剪只由快照与关系表决定 |
| 条件分支 / Handoff 编排 | ⏳ 未接 | `WorkflowHostAgent` 要求工作流入口支持 ChatProtocol，自定义 Executor 不能作为入口 |
| MCP 客户端工具 | ✅ | `McpClientToolSource`：`McpClient` + `HttpClientTransport` + `ListToolsAsync` |
| 多模型选择（运营层清单） | ✅ | `sys_ai_model` + `AiModelRegistry` + `IAiChatClientProvider`；`/ai/model/*` 管理，切换模型即重置会话 |
| 用量归因 | ✅ | `IAiUsageStore` + `sys_ai_usage`：一次请求一行，`GET /ai/usage/overview` 聚合 |
| 用户默认偏好 | ✅ | `IAiUserPreferenceStore` + `sys_ai_user_pref`：`/ai/config.userDefaultModelKey`（悬空自动忽略） |
| 每日配额 | ✅ | Redis 原子预扣（E-7）+ `sys_ai_usage` 成功行兜底计数 |
| 故障降级 | ✅ | `fallback_model_key` 单层降级，`AiChatReply.degradedFrom` / SSE 帧显式可见 |
| 工作流表单 AI 生成 | ✅ | `WorkflowFormSchemaGenerator` 复用对话端口，只产出 JSON 文本 |

## 6. 测试

| 层 | 文件与用例 |
|---|---|
| 单元（`tests/MudAdmin.UnitTests/AiTests.cs`） | 未启用/空消息/角色校验、Agent 回复与 sessionId、模型切换与空闲重置、上下文预算、摘要前缀、掩码、AIFunction 挂载、流式增量/done/心跳、取消与部分落库、配额拒绝与降级（首字节前/后）、**首帧前上游超时也走单层降级**、用量行、**指令优先级（快照 → 模型级 → 全局）**、**模型级上下文上限收紧历史** |
| 单元（`tests/MudAdmin.UnitTests/AiChatSessionStoreTests.cs`，sqlite） | 会话/轮次真实映射、按用户隔离、活跃窗口、生成代际、字符预算裁剪（**含超大消息导致整段裁剪且保留区连续**）、摘要缓存、回滚、删除 |
| 单元（`tests/MudAdmin.UnitTests/AiUsageStoreTests.cs`，sqlite） | `is_stream`/`degraded_from` 列名、按用户+模型隔离计数、昨天及更早不计入、**配额计数只统计成功调用** |
| 单元（`tests/MudAdmin.UnitTests/AiQuotaReserverTests.cs`） | Redis 预扣/钳负归还、超限拒绝、Redis 不可用降级计数 |
| 单元（`AiModelTests.cs` / `AiModelEncryptionTests.cs` / `AiModelInvalidationServiceTests.cs`） | 模型聚合不变量、命令 Handler、Registry（默认解析/TTL/库异常回落/释放/广播）、Provider 指纹与密钥、连通性测试、密钥列加密、降级链与配额校验 |
| 单元（`AiAgentVersionTests.cs` / `AiAssetTests.cs` / `AiAttachmentContentLoaderTests.cs` / `AiBusinessToolScopeTests.cs` / `AiChatSessionCleanJobTests.cs` / `SysAiMcpServer*Tests.cs`） | 发布快照与版本、提示词资产、附件归属/体积、业务工具授权、会话清理任务、MCP 服务目录 |
| 契约（`tests/MudAdmin.ContractTests/McpEndpointTests.cs`） | initialize/serverInfo、tools/list、tools/call、未登录、通知 202、415、会话复用/404/DELETE、会话上限 |
| 契约（`tests/MudAdmin.ContractTests/McpClientToolSourceTests.cs`） | MCP 客户端回环：连接 → 列举 → 调用；未配置返回空；远端不可用降级为空工具集 |
| 契约（`tests/MudAdmin.ContractTests/SchedulerAiEndpointTests.cs`） | `/ai/*`、`/ai/model/*`、`/ai/agent/*`、`/ai/session/*`、`/ai/usage/overview`、`/ai/preference`、`/ai/consent` 存在性与鉴权；旧 `/snail-ai/*` 已移除 |
| 契约（`tests/MudAdmin.ContractTests/SeedPermissionCoverageTests.cs`） | 种子按钮权限码必须被控制器使用、`ai:model:*` 必须有按钮、AI 菜单挂载隐藏 |
| 模块（`tests/MudAdmin.Modules.AiKnowledge.Tests`） | 分块、索引任务租约/重试、多向量 RRF 融合检索、引用鉴权、向量同步与 Outbox |
| 集成（`tests/MudAdmin.IntegrationTests/AiToolCatalogTests.cs` / `SensitiveAiContentMaskerTests.cs`） | 工具目录授权合并、敏感词滑窗掩码（离线可跑） |

离线全部可跑（用桩 `IChatClient`，不访问模型）。当前机器若只装了 .NET 10 SDK，
可用 `dotnet test ... -p:TargetFrameworks=net10.0` 覆盖多目标（`Directory.Build.props` 同时声明 net10/net11）。

## 7. 本次验收记录（v1.4）

| 检查项 | 结论 |
|---|---|
| 文档与实现一致性 | 会话快照已改为数据库历史、依赖版本、测试路径、能力矩阵、配置键（附件/RAG/向量）均已同步 |
| 前后端契约 | `AiChatStreamChunk`（含 `phase`/`citations`/`agentId`）、`AiRuntimeInfo`、会话列表/轮次/回滚字段一致；`AiSessionTurnsResult.AgentId/AgentVersionId` 有意 `JsonIgnore`（仅服务端引用鉴权） |
| 历史裁剪 | 修复：遇到放不下的消息时，必须连同更早轮次整段裁剪，避免历史空洞与摘要序号失真 |
| 模型级配置 | 修复：`system_prompt` 纳入"快照 → 模型级 → 全局"兜底链；`max_context_messages` 参与上下文轮数上限（只收紧） |
| 配额口径 | 修复：Redis 不可用时 `sys_ai_usage` 兜底计数只统计成功调用，与失败归还语义一致 |
| 流式降级 | 修复：首帧前上游超时（`TaskCanceledException` 且 ct 未取消）此前被误当用户中止，现与连接/5xx 同类触发单层降级 |
| 注释/配置同步 | 修正 `AiOptions.SessionTtlMinutes`、DI 装配中过期的"Redis 会话快照"描述与模型编辑页提示 |
| 遗留限制 | MCP 断线续传、GET 推送流、resources/prompts 未启用；多智能体/Handoff 编排未接入；MCP 会话为进程内，多实例需会话粘连 |
