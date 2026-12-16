# AI 对话编排核心类重构方案

| 项 | 内容 |
|---|---|
| 文档版本 | v1.2（已实施，含验收修正记录，见 §11） |
| 状态 | 已实施：重构落地 + 全链路验收 + 缺陷修复均完成，门禁全绿 |
| 适用代码 | `backend/framework/MudAdmin.Ai/Chat/**`、`backend/framework/MudAdmin.Ai/Tools/**`、`backend/framework/MudAdmin.Ai/Workflow/WorkflowAiToolService.cs`、`backend/framework/MudAdmin.Ai/Scheduling/SchedulingAiToolService.cs`、`backend/framework/MudAdmin.Ai/AiServiceCollectionExtensions.cs`、`backend/tests/MudAdmin.UnitTests/Ai/**`、`backend/tests/MudAdmin.IntegrationTests/Ai/**`、`backend/tests/MudAdmin.ArchTests/**` |
| 依据 | 2026-12 对 `MafAiChatClient` 的架构审查结论；`docs/需求说明-05-AI.md`（FR-1~FR-9 及运行语义） |
| 交付定义 | `./tools/gate.ps1` 全绿；对外 HTTP/SSE 契约、错误码、数据库表结构零变化；新增门禁在重构前代码树可复现为红（金丝雀自证）；`docs/需求说明-05-AI.md` 所列行为矩阵全部有回归用例覆盖 |
| 实施方式 | 一步到位：直接删除旧类与旧装配，不做 `Obsolete` 包装、不保留双路径、不引入特性开关 |

---

## 1. 背景与问题

### 1.1 审查结论（重构输入）

| 编号 | 问题 | 证据 |
|---|---|---|
| P-1 | 单类承担整轮对话用例的全部编排：校验、智能体/模型解析、提示词装配、附件、RAG、记忆、历史与压缩、工具与子智能体、脱敏、引用绑定、配额、用量、落库、推荐、流式协议翻译、降级链 | `Chat/MafAiChatClient.cs` 1942 行；构造函数 34 个参数（18 必选 + 16 可空可选，`:34-68`）；`PrepareAsync` 约 300 行（`:660-956`）；`ChatStreamAsync` 约 260 行（`:263-523`） |
| P-2 | 能力有无由可空构造参数在运行期隐式决定，缺失不报错、只静默降级/跳过 | `citationBinder is not null`（`:217`）、`proposalState?.TakePending()`（`:404`）、`idGenerator?.NextId() ?? 0`（`:120`）、`ragOptions?.CurrentValue... ?? 200`（`:1258`）等；同一工程已有正确范式 `NoOpAiContentMasker` 却只用一个点 |
| P-3 | 依赖环靠 Service Locator 打破，且轮级可变状态寄生在 Scoped 服务上 | `Chat/AiSubAgentInvoker.cs:11-13,22` 用 `IServiceProvider.GetRequiredService<MafAiChatClient>()` 打断 `MafAiChatClient → AiToolCatalog → IAiSubAgentInvoker → MafAiChatClient`；`AiDocumentToolService` / `WorkflowAiToolService` / `SchedulingAiToolService` 持有 `_budget` / `_turnSessionId` / `_turnUserId` 并在 `BeginTurn` 重置；`AiToolProposalState` 是 Scoped 服务。子智能体递归调用同一 Scoped 实例时，父子轮会互相覆盖提案槽位、预算与归属 |
| P-4 | 非流式与流式是两套近乎重复的编排实现 | `ChatCoreAsync`（`:137-261`）与 `ChatStreamAsync`（`:263-523`）各自实现一遍降级循环、配额预留/归还/结算、脱敏、落库、用量、无命中短路与 `finally` 清理 |
| P-5 | 适配器直接驱动 CQRS，事务式收尾散落在多个 `finally` | 类内注入 `IMediator`，在 `PrepareAsync` 发 `ResetAiChatContextCommand`（`:893`）、在 `AppendTurnAsync` 发 `AppendAiChatTurnCommand`（`:1615`），与配额、用量等多次写操作无统一收尾对象 |
| P-6 | 同一配置节双入口读取 | `AiOptions.Rag`（`SharedKernel/Options/AiOptions.cs:34`）与单独注入的 `IOptionsMonitor<AiRagOptions>`（`MafAiChatClient.cs:56`）都绑定 `Ai:Rag`（后者由 `modules/AIKnowledge/Core/AiKnowledgeModule.cs:33` 注册），类内两者混读（压缩读前者 `:883`，改写/扩展读后者 `:1153`） |
| P-7 | 工具装配同样依赖膨胀；可选能力导致测试只能照抄 DI 图 | `Tools/AiToolCatalog.cs:176-190` 构造函数 14 参（10 个可空可选）；`tests/MudAdmin.UnitTests/Ai/Chat/AiTests.cs:743` 18 参手工构造客户端；`AiSubAgentRuntimeTests.cs:48-67` 对必选依赖传 `null!` |
| P-8 | 审查中发现的既有缺陷 | `IsSubAgentThread` 判定写作 `turnInfo is not null`（`:167/:232/:307/:503`），而 `turnInfo` 在根轮已被 `MafTurnInfo.Root(...)` 赋成非空，根会话全部被标为子智能体链路会话；会话列表查询按 `!IsSubAgentThread` 过滤，见 `Persistence.FreeSql/Persistence/Repositories/AiChatSessionStore.cs:322,331` |

### 1.2 根因

1. **缺少"一轮对话管线"的组合抽象**：工具、检索、记忆等能力已有端口，但"把一轮需要的一切装配起来并执行"没有挂载点，新能力只能往唯一大类里加字段和方法。
2. **用可空参数表达组合根的装配差异**：模块是否安装、宿主是否需要某项能力，本应在注册阶段决定，却泄漏成运行期的 `null` 判断。
3. **轮级状态没有显式建模**：`MafConversation`、`SubContext`、工具预算、提案槽位分别散落，部分还挂在 Scoped 服务字段上，无法在递归（子智能体）与降级重投时保持隔离。
4. **输出形态与状态机耦合**：流式与非流式各自实现状态机，导致治理语义复制。
5. **子智能体的"递归调用者"角色未从聊天客户端拆出**，形成构造环并被迫使用容器定位。

### 1.3 为什么现在改

- 项目未发布：可以直接删除重命名、重排 DI、重写测试，无兼容包与数据迁移成本。
- AI 域已是能力最多、改动最频繁的模块；继续往单类追加会把"下一个 AI 功能"默认变成第 35 个构造参数。
- 项目已有可依托的架构能力：`InfrastructureBoundaryTests` 允许 `MudAdmin.Ai` 引用 Application/Contracts；`AddMudAdminAi` 是单点组合根；工具目录已有唯一可见性/授权裁决点；测试工程已引用该程序集并可用 NSubstitute 替换端口。

---

## 2. 目标与非目标

### 2.1 目标（均可验证）

| 编号 | 目标 | 成功标志 |
|---|---|---|
| G-1 | 入口类只做端口适配 | `AiChatTurnService`（替代 `MafAiChatClient`）构造依赖仅 `AiTurnEngine`；文件 ≤ 100 行 |
| G-2 | 编排协作类职责单一、构造依赖显式必选 | `MudAdmin.Ai.Chat.Turns` 下所有 DI 注册类型构造函数不含默认值参数、不含可空引用参数，单类构造依赖 ≤ 10；入口 ≤ 4 |
| G-3 | 一套状态机统一流式与非流式 | 降级循环、配额收尾、落库、用量、脱敏、引用绑定各只有一处实现；`AppendAiChatTurnCommand` / `ResetAiChatContextCommand` 仅在 `AiChatTurnRecorder` 出现 |
| G-4 | 轮级状态显式且按 attempt 新建 | 降级重投得到全新 `AiTurnAttemptScope`（工具预算、提案槽位、文档/工作流/调度绑定清零）；父子智能体嵌套调用互不串状态；`BeginTurn(` 在 `framework/MudAdmin.Ai` 归零 |
| G-5 | 依赖图无环、无容器定位 | `MudAdmin.Ai/Chat` 与 `Tools` 内不再出现 `IServiceProvider` / `GetRequiredService`；`AiSubAgentInvoker` 类删除，由 `AiTurnEngine` 显式实现 `IAiSubAgentInvoker` |
| G-6 | RAG 配置单源 | 对话编排只读 `AiOptions.CurrentValue.Rag`；编排类不再注入 `IOptionsMonitor<AiRagOptions>`（知识模块自身对 `IOptions<AiRagOptions>` 的消费不变） |
| G-7 | 防回潮门禁 | 新增 `AiChatArchitectureTests`（含金丝雀），覆盖构造约束、禁服务定位、单一写入点、MAF 类型围栏 |
| G-8 | 行为等价 + 已知缺陷修正 | §3.6 行为矩阵全部有测试；P-8 以 `Depth > 0` 修正并补根会话/子智能体会话区分用例 |

### 2.2 非目标

- 不改 HTTP 接口、SSE 帧字段、错误码、前端代码、数据库结构、实体映射、种子数据。
- 不改需求语义：`docs/需求说明-05-AI.md` 的 FR 与 §6 运行语义保持；唯一行为变更是 P-8 缺陷修正（见 §3.7）。
- 不把对话编排迁入 `MudAdmin.Application`（理由见 D-1）；不新增 `modules/*` 依赖；不直写其他模块表。
- 不重构模型清单、配额算法、工具授权/可见性算法、知识检索算法本身。
- 不修无关 warning、不改无关格式、不扩大 diff。

### 2.3 关键架构决策

| 编号 | 决策 | 取舍说明 |
|---|---|---|
| D-1 | **编排留在 `MudAdmin.Ai`**，但用显式阶段边界隔离 | 编排直接构造并消费 MAF 对象（`ChatClientAgent`、`AgentResponseUpdate`、`FunctionCallContent`、`UsageContent`），且全仓只有 MAF/OpenAI 兼容这一条运行时。迁入 Application 会迫使 Application 引入 MAF 包，或为单实现建一套并行事件模型（防腐蚀层成本高、收益为零）。改为：所有 MAF 类型收敛在 `AiModelTurnRunner`/`AiAgentFactory`，其他阶段只接触内部归一化事件；与 CQRS 的交互集中到 `AiChatTurnRecorder` 一处；不新增模块表写入、不新增业务规则 |
| D-2 | **不可变"准备结果 + 尝试计划" + 单状态机 + 输出端** | 把一轮对话拆成"准备一次"和"每个模型尝试一次"；状态机只写一次，非流式/流式只替换 `IAiTurnEventSink`（`AiReplyCollector` / `AiChunkWriter`），消除双实现漂移 |
| D-3 | **可选能力用"零或一个集合"或 Null Object，禁止可空构造参数** | 与仓库既有 `IEnumerable<IAiDocumentReader> readers` 同范式：DI 未注册时集合为空，由能力所属阶段显式决定"功能不可用"行为；核心能力注入必选单实例（`IAiContentMasker` 保留 `NoOp` 兜底注册）。空集合语义在每个阶段有明确分支与日志，不靠 `?.` 静默跳过 |
| D-4 | **轮级可变状态对象化、按 attempt 创建** | 新增 `AiTurnAttemptScope` / `AiTurnToolScope`，由执行引擎在每次尝试（含降级重投、子智能体子轮）新建并显式传参；Scoped 服务不持有轮级字段，`BeginTurn` 机制删除 |
| D-5 | **子智能体调用即引擎的递归子轮** | `AiTurnEngine` 显式实现 `IAiSubAgentInvoker`，工具集构建时把调用委托随请求传入目录；子轮通过显式 `AiTurnCallContext`（父轮 ID、深度、深度上限）走同一准备/执行管线。删除 `AiSubAgentInvoker` 及 `IServiceProvider` 延迟解析 |
| D-6 | **配置单源** | 对话编排统一读 `AiOptions.CurrentValue.Rag`；`AiRagOptions` 独立 monitor 不再进入编排类。两者同绑 `Ai:Rag` 节，值等价，仅消除双入口 |
| D-7 | **一步到位、无过渡** | 同批完成：新类落地 → DI 切换 → 删除 `MafAiChatClient`/`AiSubAgentInvoker` → 迁移全部测试 → 新门禁上线。不保留旧构造函数、不提供适配器转发、不标 `Obsolete` |

---

## 3. 目标架构

### 3.1 结构总览

```
AiChatController / AiAgentController
        │  IAiChatClient / IAiChatStreamClient
        ▼
AiChatTurnService（端口适配，1 个依赖）
        ├── ChatAsync ────────► AiTurnEngine.ExecuteAsync(plan, AiReplyCollector)
        └── ChatStreamAsync ──► AiTurnEngine.ExecuteAsync(plan, AiChunkWriter → Channel)
                                         ▲
                                         │
AiTurnPlanner ──产出──► AiTurnPreparation ──按模型尝试──► AiTurnAttemptPlan ──► AiTurnEngine
   ├── AiTurnRequestGuard         （一次请求一次）             （每次尝试一份，含新 AttemptScope）
   ├── AiAgentTurnResolver
   ├── AiAttachmentTurnPreparer         AiTurnEngine（唯一状态机）
   ├── AiTurnToolsetBuilder               ├── AiModelTurnRunner ──► AiAgentFactory / AiModelFallbackResolver
   ├── AiKnowledgeAugmenter               ├── AiQuotaLedger（预留/归还/输出结算）
   ├── AiMemoryAugmenter                  ├── AiChatUsageWriter
   ├── AiHistoryAssembler                 ├── AiResponseFinalizer（脱敏/引用/推荐）
   └── AiTurnMessageComposer（纯函数）    └── AiChatTurnRecorder（CQRS 写）
```

### 3.2 轮次模型（核心数据划分）

| 类型 | 生命周期 | 内容 |
|---|---|---|
| `AiTurnCallContext` | 每轮/每个子轮一份 | `TurnId`、`ParentTurnId`、`Depth`、`MaxReferenceDepth`、`SubAgentId`、`Preview`；`IsSubAgentThread => Depth > 0`（修正 P-8） |
| `AiTurnPreparation` | 一次请求准备一次 | 归一化输入（`SessionId`、`Preview`、`UserContent`、`AttachmentsJson`、`ResolvedAttachments`）、`PublishedAgent`、`Scope`、`ChatMode`、知识结果（`KnowledgeContext`、`Citations`、`NoHitReply`）、`MemoryContext`、`IsSubAgentThread` |
| `AiTurnAttemptPlan` | 每个模型尝试一份（首模型 + 每次降级） | `Model`（快照参数 + 本轮覆盖后的终值）、`Instructions`（含模式协议段）、`EffectiveParameters`、`Tools`、`SubContext`、`SubAgentNames`、`Messages`、`History/Summary`、`ContextReset`、`AttemptScope`（本次尝试的 `AiTurnToolScope`、工具预算、提案槽位、文档预算） |
| `AiTurnAttemptScope` | 每次尝试新建 | `TurnScope`、`ToolBudget`、`ProposalState`（每 attempt 新实例）、`SubContext`、`SubAgentNames`；父轮/子轮、主模型/降级模型绝不共享 |

**准备与尝试的边界（保持现有降级语义）**：

- 准备一次（请求级）：入参校验、智能体/作用域解析、模型首次解析（主模型在首轮解析；降级模型由引擎带 `fallback` 重新进入尝试计划构造）、指令/采样参数、附件载入、知识检索（含改写/扩展）、记忆召回。
- 每次尝试重建：工具集（含 `BeginTurn` 等价物：预算/提案槽位/文档与工作流/调度轮级绑定）、会话上下文读取与摘要压缩、消息拼装、`ChatClientAgent` 与会话创建。这与现有 `PrepareAsync(request, fallback, ct, previous, turnInfo)` 重用知识/记忆/智能体/作用域、重建其余部分的口径一致。
- 降级重投必须拿到**全新** `AiTurnToolScope` 与工具预算，避免"降级模型一上来预算已耗尽"；同时保留首次准备的知识、记忆、引用与无命中结论。

### 3.3 类与职责清单

所有新类型放置 `backend/framework/MudAdmin.Ai/Chat/Turns/`（命名空间 `MudAdmin.Ai.Chat.Turns`），入口放 `Chat/AiChatTurnService.cs`（命名空间 `MudAdmin.Ai.Chat`）。

| 类 | 职责 | 构造依赖（均非空） |
|---|---|---|
| `AiChatTurnService` | 实现 `IAiChatClient`/`IAiChatStreamClient`；创建输出端；流式用 Channel 适配 `IAsyncEnumerable` 并原样传播引擎异常 | `AiTurnEngine`（1，入口依赖上限 ≤ 4）；引擎内部创建根 `AiTurnCallContext` |
| `AiTurnRequestGuard` | 总开关、入参角色/条数/长度校验、作用域互斥、`sessionId` 合法性、预览判定、用户输入掩码 | `IOptionsMonitor<AiOptions>`、`IAiContentMasker`（2） |
| `AiAgentTurnResolver` | 草稿/已发布/兜底智能体解析、受众过滤、作用域解析、模型解析与治理锁定、快照与临时采样覆盖、指令兜底链与模式协议段、`ChatMode` 归一 | `IAiAgentRuntimeReader`、`IAiModelRegistry`、`ICurrentClientDomain`、`IEnumerable<IKnowledgeScopeResolver>`、`IEnumerable<IAiPromptSlotProvider>`、`IOptionsMonitor<AiOptions>`（6） |
| `AiAttachmentTurnPreparer` | 附件开关、显式同意、视觉能力门槛、载入 | `IAiAttachmentContentLoader`、`IAiUserPreferenceStore`、`ICurrentUser`、`IOptionsMonitor<AiOptions>`（4） |
| `AiKnowledgeAugmenter` | 多轮改写、Multi-Query 扩展、检索、白名单断言与上下文重建、引用脱敏、无命中结论、降级容错 | `IEnumerable<IKnowledgeRetriever>`、`IEnumerable<IQueryCondenser>`、`IEnumerable<IQueryExpander>`、`IAiChatSessionStore`、`IAiContentMasker`、`IOptionsMonitor<AiOptions>`、`ICurrentUser`（7） |
| `AiMemoryAugmenter` | 部署/智能体开关判定、召回、内容掩码、槽位包装、失败降级 | `IEnumerable<IAiAgentMemoryRetriever>`、`IAiContentMasker`、`IEnumerable<IAiPromptSlotProvider>`、`IOptionsMonitor<AiOptions>`、`ICurrentUser`（5） |
| `AiHistoryAssembler` | 字符/token 预算、`FindContextAsync`、上下文重置命令、LLM 摘要与缓存/规则摘要回退、压缩审计写入 | `IAiChatSessionStore`、`IAiContextSummarizer`、`IAiTokenCounter`、`AiChatTurnRecorder`、`IOptionsMonitor<AiOptions>`、`TimeProvider`、`ICurrentUser`（7） |
| `AiTurnToolsetBuilder` | 子智能体清单解析、调用工具目录构建可见工具、`GuardedAIFunction` 包装（超时/硬上限/预算）、创建本次尝试的 `AiTurnToolScope` | `AiToolCatalog`、`IAiAgentRuntimeReader`、`ICurrentClientDomain`、`ICurrentUser`、`IOptionsMonitor<AiOptions>`（5）；子智能体调用委托与 `AiTurnCallContext` 作为方法参数传入，不注入 |
| `AiTurnPlanner` | 编排准备阶段顺序：Guard → Resolver → Attachments →（知识 ∥ 记忆）→ 逐尝试（Toolset → History → Messages）；暴露 `PrepareAsync(request, callContext, invoker, ct)` 与 `PrepareFallbackAsync(preparation, fallbackModel, callContext, invoker, ct)` | 上述 7 个阶段类（7） |
| `AiTurnMessageComposer` | 纯函数：系统上下文 + 历史 + 摘要 + 用户消息/附件拼装、角色映射、摘要前缀 | 无 |
| `AiReasoningOptionsMapper` | 原 `MafAiChatClient.BuildReasoningOptions` 迁移为独立类型（模型推理档位 → `ReasoningOptions`） | 无 |
| `AiModelTurnRunner` | 全部 MAF 交互：建 `ChatClientAgent`、创建无状态会话、非流式调用、流式预取首帧并归一化事件（文本/思考/工具调用/工具结果/用量）；流失败分类与迭代器释放 | `IAiChatClientProvider`、`IOptionsMonitor<AiOptions>`、`ILoggerFactory`（3） |
| `AiAgentFactory` | 由模型 + 工具 + 指令 + 推理设置构造 `ChatClientAgent`（原 `CreateAgent`） | `IAiChatClientProvider`、`IOptionsMonitor<AiOptions>`、`ILoggerFactory`（3，由 Runner 使用或注册） |
| `AiModelFallbackResolver` | 沿 `FallbackChain` 取第一个存在、启用、Chat 类型模型；失败写告警 | `IAiModelRegistry`（1） |
| `AiTurnEngine` | 唯一状态机：创建根 `AiTurnCallContext`、准备与尝试循环（预扣→调用→首字节前降级重投）、输出事件、结果后处理、推荐、落库、用量与配额收尾、流式中止保存；显式实现 `IAiSubAgentInvoker` 执行子轮（深度校验、子轮请求构造、父归因）；对外提供 `RunAsync(request, sink, ct)` | `AiTurnPlanner`、`AiModelTurnRunner`、`AiModelFallbackResolver`、`AiQuotaLedger`、`AiChatUsageWriter`、`AiChatTurnRecorder`、`AiResponseFinalizer`、`IIdGenerator`（8） |
| `AiQuotaLedger` | 额度解析、次数与输入 token 原子预扣、按跳归还、输出 token 实记、拒绝文案 | `IAiQuotaResolver`、`IAiQuotaReserver`、`IAiTokenCounter`、`ICurrentUser`（4） |
| `AiChatUsageWriter` | 对话用量行写入（尽力而为，失败只告警），父子轮归因字段由调用方传入 | `IAiUsageStore`、`ICurrentUser`（2） |
| `AiChatTurnRecorder` | 唯一 CQRS 交互点：`ResetContextAsync`（发 `ResetAiChatContextCommand`）、`ResetContextOnChangeAsync`、`AppendTurnAsync`（截断、引号化、时间、`IsSubAgentThread` 取自调用上下文、发 `AppendAiChatTurnCommand`，失败只告警） | `IMediator`、`ICurrentUser`、`TimeProvider`、`IOptionsMonitor<AiOptions>`（4） |
| `AiResponseFinalizer` | 流式增量掩码对（正文/思考）、非流式掩码、引用绑定（失败保留原答案）、追问推荐（失败静默）、思考落库截断策略 | `IAiContentMasker`、`IEnumerable<IAiCitationBinder>`、`IEnumerable<IAiQuestionRecommender>`、`IOptionsMonitor<AiOptions>`、`ICurrentUser`（5） |
| `IAiTurnEventSink` 及实现 | 状态机输出端：`AiReplyCollector`（聚合返回 `AiChatReply`）、`AiChunkWriter`（映射 `AiChatStreamChunk` 写入 channel） | 无（由入口/引擎创建） |

所有 `Log` 按仓库约定放在各自 `partial` 类内的 `private static partial class Log`，Warning 日志保留 code/sessionId/modelKey/agentId 可检索字段。

### 3.4 依赖规则与装配

- 阶段接口（如 `IAiModelTurnRunner`）可不单独声明接口，直接依赖具体 internal/public 类；依赖方向严格单向：`AiTurnEngine → AiTurnPlanner → 准备阶段`；执行阶段不反向依赖引擎。`AiTurnEngine` 以 `IAiSubAgentInvoker` 身份把自身传给 `AiTurnPlanner.PrepareAsync`，再流入工具集构建，**不通过 DI 解析自身**，构造图无环。
- MAF 类型围栏：`Microsoft.Agents.AI` 的 `ChatClientAgent`、`AgentSession`、`AgentResponse`、`AgentResponseUpdate` 仅出现在 `AiModelTurnRunner` 与 `AiAgentFactory`；引擎及准备阶段只消费内部归一化事件与结果（`AiModelRunResult` / `AiModelStreamEvent`）。
- 子智能体：
  - `AiTurnEngine` 显式实现 `IAiSubAgentInvoker.InvokeAsync(subAgent, input, threadId, context, ct)`：深度超限抛 `AgentDepthExceeded`；构造子轮 `AiChatRequest(threadId, [user input], AgentId, PreviewAgentVersionId: context.Preview ? 0 : null)`；子轮 `AiTurnCallContext` 使用新 `TurnId`、`ParentTurnId = context.ParentTurnId`、`Depth = context.Depth`、`MaxReferenceDepth = context.MaxReferenceDepth`、`SubAgentId`；走同一准备/执行状态机，输出用 `AiReplyCollector`；异常包装保持现契约（取消透传、`AiChatException` 透传、其他异常记警告并返回降级文本结果与 0 用量）。
  - 子轮 `IsSubAgentThread = true`（`Depth > 0`），根轮为 `false`；`AiChatTurnWrite` 字段不变。
  - 子轮入口沿用 `ThreadIdFor(agentId)` 独立会话标识，不复用父会话历史。

### 3.5 统一执行状态机（流式/非流式共用）

`AiTurnEngine.ExecuteAsync(AiTurnAttemptPlan plan, IAiTurnEventSink sink, ct)` 的步骤：

1. 尝试循环前：引擎创建根 `AiTurnCallContext` 并调用 `planner.PrepareAsync(request, call, subAgentInvoker: this, ct)` 得到首轮准备结果与首个尝试计划；入口只负责创建输出端并调用 `engine.RunAsync(request, sink, ct)`。
2. 每次尝试：
   - 非预览时 `quotaLedger.ReserveAsync(plan)`；配额不足直接抛 `QuotaExceeded`（不降级）；记录本跳预留。
   - 若无命中严格短路（`NoHitReply is not null`）：掩码后进入结束路径（写轮次、记用量、输出 `no_hit` 相位与完成），不再调模型。
   - 调用模型：非流式走 `runner.InvokeAsync`；流式走 `runner.OpenStreamAsync`（预取首个 update，把"首字节前失败"与"用户取消"分开）。
   - 首字节前失败且存在降级目标：归还本跳预留 → `planner.PrepareFallbackAsync(...)`（新 `AiTurnAttemptScope`，保留准备结果）→ 重新 `ReserveAsync` → 下一跳；一旦首个可见增量已下发或非流式已开始，不再换模型。
   - 流式消费归一化事件：`TextDelta` → 增量掩码 → `delta` 帧并累积；`ReasoningDelta` → 思考掩码 → `reasoning` 帧并累积；`ToolCallStarted`/`ToolCompleted` → `phase=tool_call/tool_result` 帧（展示名经 `SubAgentNames` 解析，子智能体耗时/用量从 `SubContext.Invocations` 出队）；`ToolCompleted` 后取走 `AttemptScope.ProposalState.TakePending()` 下发 `pendingAction` 帧；结束后冲刷掩码尾部。
3. 结束路径（成功/无命中）：
   - 引用绑定（存在引用时）：非流式替换答案与引用；流式若答案被改写则下发 `phase=answer_final` 整帧，再更新引用与答案。
   - 生成推荐问题（主回答成功才走；失败/超时静默空）。
   - 流式下发 `recommendations` 帧（若有）与 `done` 帧。
   - 非预览：`AiResponseFinalizer` 决定思考落库副本，`recorder.AppendTurnAsync` 写轮次（仅当可见内容非空）；成功时 `quotaLedger.CommitOutputAsync(tokens)`；写用量行（`success=true`）。
4. 中止/失败收尾（`finally` 等价逻辑）：
   - 流式枚举器释放（释放失败告警）。
   - 流式中止且已有可见输出：按部分回答落库（即使 `ct` 已取消，落库/用量使用 `CancellationToken.None`），用量记 `success=false` 或按现有 `completed` 语义保持不变。
   - 可见输出为空且未结算：归还预扣；已结算：仅记输出 token。
   - 预览模式：全程不预扣、不归还、不写用量、不落库、不重置上下文、不召回记忆、忽略客户端 `sessionId`。
   - 配置阶段失败（总开关关闭、模型不可用/锁定、缺视觉能力、密钥/端点非法等）在预扣前抛出，不写用量行。
5. 流式适配：`AiChatTurnService.ChatStreamAsync` 创建单读单写无界 `Channel<AiChatStreamChunk>`，启动引擎任务并传 `AiChunkWriter`；消费端 `ReadAllAsync(ct)` 逐帧 yield。生产任务异常时保存异常并在消费端以 `ExceptionDispatchInfo` 原样抛出（控制器按既有逻辑映射错误帧）；消费端提前退出时取消 linked CTS 并等待引擎完成收尾，保证部分回答落库与配额释放不丢。输出帧顺序与字段完全沿用现 `CreateStreamChunk` 口径（每帧携带 sessionId、模型标识、降级链、引用、智能体版本、作用域、生效参数等）。

### 3.6 必须保持的行为不变式（逐条对应测试）

| 编号 | 不变式 | 对照来源/FR |
|---|---|---|
| I-1 | 入参只接受单条 user 消息、角色白名单、单条 8000 字、条数上限、`sessionId` 格式校验、智能体与知识库作用域互斥 | FR-1.9、FR-2.2、FR-5.4；现 `ValidateMessages`、`:678-696`、`:787-795` |
| I-2 | 智能体解析优先级：草稿预览 → 已发布（受众可见）→ 系统助手兜底；深链指定不可用报 `agent_unavailable` | FR-4.5、FR-5.14；`:1048-1101` |
| I-3 | 模型生效顺序：快照参数覆盖资产默认 → 本轮临时覆盖再合成校验；`AllowModelOverride=false` 拒绝用户改模型；降级不受锁定约束 | FR-5.4~FR-5.7；`:711-733`、`:1104-1140` |
| I-4 | 提示词装配：快照提示词 → 模型级 → 全局；非 default 模式追加平台槽位协议段，缺失/熔断回退内置正文 | FR-9.3；`:735-755` |
| I-5 | 附件：总开关 → 显式同意 → 视觉门槛（仅图片硬拒）→ 归属/体积/抽取；携带附件的 user 轮次不参与历史裁剪与落库截断 | FR-3、FR-2.4；`:757-784`、`:1594-1595` |
| I-6 | 知识检索与记忆并行、各自独立超时/降级；知识作用域白名单越界按重建或无命中；严格无命中短路 vs 非严格注入引导语 | FR-6、§6.2；`:840-865`、`:1226-1402` |
| I-7 | 上下文：最近 N 轮 + 字符预算（检索优先）、比例触发压缩、摘要缓存/规则回退、压缩审计、模型/智能体/版本/活跃窗口变化触发重置提示 | FR-2.4、FR-2.5；`:867-947` |
| I-8 | 配额：次数 + 输入 token 双维度原子预扣，超限拒绝不降级；每跳失败归还；成功追加输出 token；无可见输出且未结算归还；失败只告警 | FR-7、§6.2；`:1411-1485`、`:1543-1571` |
| I-9 | 用量：每轮一行、`modelKey` 为实际服务模型、`DegradedFrom` 呈现如 `m1→m2`、预览不写、父子轮归因字段（TurnId/ParentTurnId/SubAgentId/Depth）正确 | FR-7；`:1543-1571` |
| I-10 | 轮次落库：仅产出可见内容时写 user + assistant 两行（命令内事务）；失败只告警；中止保存已生成部分；思考默认不落库、开启时截断；根轮 `IsSubAgentThread=false`、子轮 `true` | FR-1.5、FR-2.3、FR-2.7；FIX-1 |
| I-11 | 流式帧：`delta`、`reasoning`、`phase=tool_call/tool_result/context_reset/no_hit/answer_final`、`pendingAction`、`recommendations`、`done` 的字段与顺序；工具展示名解析、子智能体耗时/token 展示、单轮最多 1 个提案 | FR-1.2、FR-1.3、FR-1.11、FR-1.12、FR-6.5 |
| I-12 | 工具：模型能力 ∩ 快照 ∩ 授权三重约束、ask 模式硬过滤写工具、`GuardedAIFunction` 超时/硬上限/单轮预算、降级重投重置预算、文档/工作流/调度提案绑定本轮会话与用户 | FR-6.2、FR-6.5、FR-6.15、FR-6.18、FR-6.19 |
| I-13 | 子智能体：深度上限校验、独立 threadId、父子轮归因与用量、并发嵌套下提案/预算不串轮、失败降级返回文本而非堆栈 | FR-4.9、FR-6.1 |

### 3.7 同步修正的既有缺陷

- **FIX-1（P-8）**：根轮 `IsSubAgentThread` 误判恒真。新实现统一由 `AiTurnCallContext.IsSubAgentThread => Depth > 0` 派生，经 `AiChatTurnRecorder.AppendTurnAsync` 写入 `AiChatTurnWrite`。
- 验收：新增用例断言根会话 `IsSubAgentThread=false`（侧栏可见）、子智能体会话 `IsSubAgentThread=true`（只写不展示）；并验证预览/无命中/子轮三条落库路径一致。
- 此项是唯一有意行为变更，在 MR 描述与提交信息中单独标注，不混入其他语义调整。

---

## 4. 工具装配与轮级状态重构

### 4.1 `AiTurnToolScope`（每尝试新建）

```
public sealed class AiTurnToolScope
{
    public long UserId { get; }
    public string SessionId { get; }
    public AiToolProposalState Proposals { get; }       // 每 attempt 新实例，线程安全占用
    public AiDocumentTurnBudget DocumentBudget { get; }
}
```

- `AiDocumentToolService`、`WorkflowAiToolService`、`SchedulingAiToolService` 移除 `BeginTurn`、`_budget`、`_turnSessionId`、`_turnUserId`、`_proposalState` 字段；需要轮级归属的方法显式接收 `AiTurnToolScope`（或由来源在构建 `AIFunction` 闭包时捕获并传参）。
- `AiToolProposalState` 保留类但不再注册为 Scoped；单轮上限由每次尝试新建实例保证；`TryClaim` 改为原子操作（`Interlocked`），防工具并发调用下重复占槽。
- 工具服务构造依赖清理：
  - 可选模块能力改为 `IEnumerable<T>`（`IAiToolActionStore`、`IWorkflowAiToolFacade`、`ISchedulingAiToolFacade`、`IAiDocumentReader` 等），不再写 `? = null`；
  - `ICurrentUser`、`TimeProvider`、`IOptions<AiOptions>` 改为必选（宿主均注册）；
  - `Available` / `CanPropose` 等判定语义原样保留，仅数据来源从字段改为集合首元素判定。

### 4.2 工具来源插件化（`IAiToolSource`）

解决 `AiToolCatalog` 构造膨胀与可选依赖问题，同时保持"目录是唯一合并、可见性与授权裁决点"不变：

| 组件 | 职责 | 依赖 |
|---|---|---|
| `IAiToolSource` | 产出某一类工具条目（`AiToolFunction`/描述符），只负责"有哪些工具" | 各自能力端口（非空或 `IEnumerable<T>`） |
| `BuiltinToolSource` | 内置只读工具（`IEnumerable<AIFunction>`） | 同左 |
| `BusinessToolSource` | 部门树/用户/字典（`IAiBusinessToolService`） | 同左 |
| `MemoryToolSource` | 记忆读写工具（`IEnumerable<AiMemoryToolService>`） | 同左 |
| `RemoteFileToolSource` | `parse_remote_file`（`IEnumerable<IAiRemoteFileParser>`） | 同左 |
| `DocumentToolSource` | 文档检索/读取/提案工具（`IEnumerable<AiDocumentToolService>`） | 同左 |
| `WorkflowToolSource` | 工作流只读与提案工具（`IEnumerable<WorkflowAiToolService>`） | 同左 |
| `SchedulingToolSource` | 调度诊断与提案工具（`IEnumerable<SchedulingAiToolService>`） | 同左 |
| `SkillToolSource` | 技能工具（`IEnumerable<IAiSkillCatalog>`） | 同左 |
| `SubAgentToolSource` | 子智能体工具（由上下文提供 `SubAgents` + `SubContext` + 调用委托） | 无外部依赖 |
| `AiToolCatalog` | 合并去重、ask 模式写工具过滤、角色授权过滤、工具数预算、描述符清单；不再自己 `new` 各工具函数 | `IEnumerable<IAiToolSource>`、`IAiToolGrantProvider`、`IOptionsMonitor<AiOptions>`、`ILogger<AiToolCatalog>`（4） |

- 目录运行时入口收敛为一个请求对象：`BuildTurnFunctionsAsync(AiTurnToolsetRequest request, ct)`；`AiTurnToolsetRequest` 含 `IsSuperAdmin`、`RoleIds`、`Skills`、`ExcludeWriteTools`、`SkillRefs`、`SubAgents`、`SubContext`、`SubAgentInvoker`、`TurnScope`（列举/授权页走 `ListAsync` 上下文，来源只返回描述符与占位函数，沿用现有子智能体占位范式）。
- `AiTurnToolsetBuilder` 负责：按快照取子智能体清单、构造 `SubContext` 与 `AiTurnToolScope`、调用目录获取可见函数、用本次尝试的 `AiToolTurnBudget` 与超时/硬上限包装 `GuardedAIFunction`。
- `AiRuntimeInfoProvider`、管理端工具页与 `/mcp` 内置工具暴露等调用点按新目录入口同步调整，行为与现有"同口径"保持一致。
- 明确**不做**：不改授权过滤算法、不改工具数预算优先级、不改各工具名称/参数/返回信封；现有 `AiToolCatalogTests`、`SchedulingAiToolProposalTests`、`WorkflowAiToolProposalTests` 只改构造与绑定方式，断言不放宽。

---

## 5. 配置与 DI 装配

### 5.1 配置单源

- 对话编排所有 RAG 配置读取 `IOptionsMonitor<AiOptions>.CurrentValue.Rag`：
  - `Rag.Compaction.*`（MinKeptTurns/TriggerRatio/TargetRatio/SummaryMaxRatio/MaxStoredContentChars）
  - `Rag.QueryCondenseEnabled/QueryCondenseMaxHistoryTurns/QueryCondenseMaxOutputChars`
  - `Rag.QueryExpandEnabled/QueryExpandMaxVariants`
- 删除编排类对 `IOptionsMonitor<AiRagOptions>` 的注入；`modules/AIKnowledge/Core/AiKnowledgeModule.cs` 对 `IOptions<AiRagOptions>` 的注册与消费保持不变（知识模块自身参数）。两处仍绑定同一 `Ai:Rag` 节，配置清单与 `ConfigManifestArchitectureTests` 无需变更。

### 5.2 DI 注册变化（`AiServiceCollectionExtensions.AddMudAdminAi`）

| 操作 | 注册项 |
|---|---|
| 删除 | `MafAiChatClient`、`IAiChatClient`/`IAiChatStreamClient` 到旧类的转发、`IAiSubAgentInvoker -> Chat.AiSubAgentInvoker`、`AiToolProposalState`（Scoped） |
| 新增（全部 Scoped） | `AiChatTurnService`（并转发到 `IAiChatClient`、`IAiChatStreamClient`）、`AiTurnRequestGuard`、`AiAgentTurnResolver`、`AiAttachmentTurnPreparer`、`AiKnowledgeAugmenter`、`AiMemoryAugmenter`、`AiHistoryAssembler`、`AiTurnToolsetBuilder`、`AiTurnPlanner`、`AiAgentFactory`、`AiModelTurnRunner`、`AiModelFallbackResolver`、`AiQuotaLedger`、`AiChatUsageWriter`、`AiChatTurnRecorder`、`AiResponseFinalizer`、`AiTurnEngine` |
| 新增（工具来源） | 各 `IAiToolSource` 实现（Scoped）；`AiToolCatalog` 构造变更 |
| 保留/调整 | `IAiContentMasker` 仍 `TryAddSingleton(NoOp)` 并由 Web 宿主替换；可选能力端口保持由模块/组合根按需注册，消费方通过 `IEnumerable<T>` 容忍零个 |

并发与生命周期：所有 Scoped 服务不得持有轮级可变字段；同一 Scoped 实例被父轮与子轮同时/嵌套调用是合法场景（由 `AiTurnAttemptScope` 隔离）；流式生产任务与消费端不得共享可写集合（channel 为唯一跨任务通道）。

### 5.3 文件级清理

- 删除 `Chat/MafAiChatClient.cs`（1942 行）与 `Chat/AiSubAgentInvoker.cs`。
- 拆分/迁移逻辑到 §3.3、§4 新文件；纯函数（`PickAnswer`、`ExtractReasoning`、`PickReasoning`、`BuildDegradedChain`、`TokenUsage`/`MessageUsage`、`BuildTurnMessages`、`ToRole`、`BuildRuleSummary`、`ShrinkForStorage`、`FirstNonEmpty`、`ValidateMessages`、`ApplySnapshotParameters`、`ApplySamplingOverride`、`ResolveChatMode`、`ResolveFallback` 等）按归属分别落入对应阶段/`AiTurnMessageComposer`/`AiModelTurnRunner`/`AiAgentTurnResolver`，不保留集中式私有静态工具堆。
- 注释遵守仓库约定：中文、无工单号/里程碑号/章节号/装饰线；删除大段复述门禁的注释，只留需求指针与不变量说明。

---

## 6. 代码落点清单

| 路径 | 动作 | 说明 |
|---|---|---|
| `backend/framework/MudAdmin.Ai/Chat/AiChatTurnService.cs` | 新增 | 两端口入口 + Channel 流式适配 |
| `backend/framework/MudAdmin.Ai/Chat/MafAiChatClient.cs` | 删除 | 逻辑全部迁入新阶段类 |
| `backend/framework/MudAdmin.Ai/Chat/AiSubAgentInvoker.cs` | 删除 | 子智能体改由 `AiTurnEngine` 显式实现 `IAiSubAgentInvoker` |
| `backend/framework/MudAdmin.Ai/Chat/Turns/*.cs` | 新增 | §3.3 全部阶段、计划/上下文、状态机、记账、最终处理、事件与输出端 |
| `backend/framework/MudAdmin.Ai/Tools/AiTurnToolScope.cs` | 新增 | 每尝试的轮级工具绑定 |
| `backend/framework/MudAdmin.Ai/Tools/IAiToolSource.cs` 及 `Tools/Sources/*.cs` | 新增 | §4.2 工具来源；迁移 `AiToolCatalog` 内既有登记代码 |
| `backend/framework/MudAdmin.Ai/Tools/AiToolCatalog.cs` | 修改 | 构造依赖收敛为来源集合 + 授权/预算；新增 `BuildTurnFunctionsAsync(AiTurnToolsetRequest)`；`AiToolFunction`/`AiToolEntry` 提升为内部类型 |
| `backend/framework/MudAdmin.Ai/Tools/AiToolProposalState.cs` | 修改 | 去 Scoped 语义注记；占用原子化 |
| `backend/framework/MudAdmin.Ai/Tools/AiDocumentToolService.cs` | 修改 | 去 `BeginTurn` 与轮级字段、去可空构造参数，方法接收 `AiTurnToolScope` |
| `backend/framework/MudAdmin.Ai/Workflow/WorkflowAiToolService.cs` | 修改 | 同上 |
| `backend/framework/MudAdmin.Ai/Scheduling/SchedulingAiToolService.cs` | 修改 | 同上 |
| `backend/framework/MudAdmin.Ai/Runtime/AiRuntimeInfoProvider.cs` | 修改 | 适配工具目录新入口 |
| `backend/framework/MudAdmin.Ai/AiServiceCollectionExtensions.cs` | 修改 | §5.2 注册表 |
| `backend/tests/MudAdmin.UnitTests/Ai/Chat/AiTests.cs` | 重构 | 按阶段拆分；引入共用 `AiTurnTestHarness`（用 NSubstitute 端口替身装配真实管线） |
| `backend/tests/MudAdmin.UnitTests/Ai/Chat/AiSubAgentRuntimeTests.cs` | 重构 | 经引擎显式调用子轮；补嵌套隔离用例 |
| `backend/tests/MudAdmin.UnitTests/Ai/Models/AiReasoningMappingTests.cs` | 修改 | 改引 `AiReasoningOptionsMapper` |
| `backend/tests/MudAdmin.UnitTests/Ai/Chat/*` 新增 | 新增 | §7.2 阶段与行为矩阵用例 |
| `backend/tests/MudAdmin.IntegrationTests/Ai/*` | 修改 | 工具目录/提案测试适配来源与 `AiTurnToolScope` |
| `backend/tests/MudAdmin.ArchTests/AiChatArchitectureTests.cs` | 新增 | §7.3 四条门禁 |

未列出的 `modules/*`、`hosts/*`、前端、种子、配置键清单均不改。

---

## 7. 测试与门禁

### 7.1 行为回归矩阵（必须覆盖，逐条可断言）

| 场景 | 观测点 |
|---|---|
| 非流式成功 / 流式成功 | 回答、用量、落库两行、帧顺序、引用与生效参数 |
| 首字节前失败逐跳降级（1~3 跳） | 每跳归还并重新预扣、新 attempt 预算重置、`DegradedFrom` 链、最终服务模型 |
| 首字节后失败 | 不换模型；失败收尾：归还/不落库/不记已服务用量 |
| 流式首帧前 `TaskCanceledException`（`ct` 未取消）→ 降级；用户取消 → 透传并保存已生成部分 | 两类取消语义分流 |
| 无命中严格模式 / 非严格模式（知识库作用域与智能体作用域文案） | 短路不调模型、`no_hit` 帧、用量与落库符合现状 |
| 知识库降级（停用）、检索异常、作用域越界重建失败 | 按无命中/重建口径降级，不抛异常 |
| 配额不足（次数/token 维度） | 拒绝且不降级、不写用量行 |
| 预览模式 | 不配额、不落库、不写用量、不重置上下文、忽略客户端 sessionId、不召回记忆 |
| 上下文重置 / 摘要缓存命中 / LLM 摘要失败回退规则摘要 | 重置命令仅非预览触发；压缩审计写入 |
| 工具调用、提案单轮上限、工具预算耗尽、降级重投预算清零 | 阶段帧、`pendingAction` 仅一次、预算与重置行为 |
| 子智能体调用：深度超限拒绝、正常调用展示耗时/token、父子归因字段、根/子会话 `IsSubAgentThread` 区分、嵌套下提案与预算隔离 | 引擎显式实现端口的行为 + 落库标记 |
| 引用绑定改写答案（非流式替换；流式 `answer_final` 帧）与失败保留原答案 | 帧与落库引用 |
| 推荐问题成功/失败/关闭 | 帧与 `RecommendedQuestions`，不写用量 |
| 并行/嵌套下发 | 同一 Scoped 实例上父轮与子轮交错执行不串答案、预算、提案 |

### 7.2 测试组织

- 新增 `AiTurnTestHarness`：集中装配真实阶段 + NSubstitute 端口替身，测试不再出现 18 参构造；可按需替换单个阶段。
- 阶段级单测：`AiTurnRequestGuardTests`、`AiAgentTurnResolverTests`、`AiAttachmentTurnPreparerTests`、`AiKnowledgeAugmenterTests`、`AiMemoryAugmenterTests`、`AiHistoryAssemblerTests`、`AiTurnToolsetBuilderTests`、`AiModelTurnRunnerTests`（含流预取/失败分类/事件归一）、`AiQuotaLedgerTests`、`AiResponseFinalizerTests`、`AiChatTurnRecorderTests`。
- 状态机单测：`AiTurnEngineTests` 用同一组场景分别套 `AiReplyCollector` 与 `AiChunkWriter` 断言行为一致；流式中止与异常传播用真实 Channel 适配测试。
- 工具层：`AiToolCatalogTests` 断言来源合并、去重、授权、预算优先级与旧行为一致；`AiToolProposalState` 并发占槽用例。
- 子智能体：`AiSubAgentTurnTests` 覆盖 I-13 与 FIX-1。
- DI 解析冒烟：新增 `AiTurnPipelineResolutionTests`，用 `ServiceCollection` 注册管线与替身后 `ValidateOnBuild = true` 解析 `IAiChatClient`/`IAiChatStreamClient`，确保无漏注册、无可空构造。

### 7.3 新增架构门禁 `AiChatArchitectureTests`（均带金丝雀与白名单自检）

| 规则 | 内容 |
|---|---|
| G-AI-1 构造约束 | `MudAdmin.Ai.Chat.Turns` 命名空间内被 DI 注册的编排类：构造函数参数不得有默认值、不得为可空引用类型；参数数 ≤ 10（`AiChatTurnService` ≤ 4） |
| G-AI-2 禁服务定位 | `framework/MudAdmin.Ai/Chat/**`、`framework/MudAdmin.Ai/Tools/**` 生产代码不得出现 `IServiceProvider`、`GetRequiredService`、`GetService<`；允许项为空（金丝雀先命中合成字符串） |
| G-AI-3 单一实现点 | 生产代码中 `AppendAiChatTurnCommand`、`ResetAiChatContextCommand` 仅允许出现在 `AiChatTurnRecorder.cs`；`TryReserveAsync(` 仅 `AiQuotaLedger.cs`；`IAiQuestionRecommender` 的 `RecommendAsync(` 仅 `AiResponseFinalizer.cs`；`IAiCitationBinder` 的 `BindAsync(` 仅 `AiResponseFinalizer.cs`；`BeginTurn(` 在 `framework/MudAdmin.Ai` 内命中数为 0 |
| G-AI-4 MAF 类型围栏 | `framework/MudAdmin.Ai/Chat/Turns/**` 中 `Microsoft.Agents.AI` 类型（`ChatClientAgent`、`AgentSession`、`AgentResponse`、`AgentResponseUpdate`）仅允许出现在 `AiModelTurnRunner.cs` 与 `AiAgentFactory.cs` |
| G-AI-5 旧入口清除 | `MafAiChatClient`、`AiSubAgentInvoker` 类名在 `framework/` 与 `hosts/` 源码中不再出现（测试文件旧引用同批清理） |

### 7.4 验证命令

```powershell
cd backend
dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~AiChatArchitectureTests"
dotnet test tests/MudAdmin.UnitTests --filter "FullyQualifiedName~Ai"
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~Ai"
./tools/gate.ps1
```

门禁自证要求：G-AI-1~G-AI-5 在当前代码树上应能对旧类/合成字符串命中；实施完成后全绿。

> **既有门禁同步改造（评审新增 R-ARC-1，B-3 出口条件）**：`SchedulingConfigArchitectureTests` 两条用例以 `AiToolCatalog.cs` 源码文本为判据——①「调度 AI 工具必须全部需授权且只在内部业务清单登记」截取 `// 调度中心工具：` … `_businessTools = businessTools;` 区块；②「授权过滤必须先于单轮工具数预算」比较 `entry.Descriptor.RequiresGrant || granted.Contains(entry.Descriptor.ToolKey)` 与 `return ApplyToolBudget(entries);` 的行序。B-3 把登记块迁入 `Sources/SchedulingToolSource.cs`、把过滤/预算判定移入目录新入口后，这两条会立即红。必须同批把判据迁到新文件并保留原语义断言（全部需授权、写工具标记可写、授权先于预算），不允许放宽或删除。

---

## 8. 实施顺序与验收

### 8.1 批次（同一交付内顺序推进，不留双轨）

| 批次 | 内容 | 出口条件 |
|---|---|---|
| B-1 | 新建 `Turns` 数据模型、事件/输出端、CallContext 与各阶段类骨架；实现纯函数迁移与请求校验/智能体解析/附件/知识/记忆/历史阶段 | 阶段单测绿（不接 DI） |
| B-2 | 实现 `AiModelTurnRunner`/`AiAgentFactory`/`AiModelFallbackResolver` 与归一化事件；实现 `AiTurnEngine` 状态机、配额/用量/落库/最终处理与 Channel 适配 | 状态机矩阵单测 + 流式中止/异常测试绿 |
| B-3 | `AiToolCatalog` 来源插件化、`AiTurnToolScope`、三个工具服务去状态与去可空参数；`AiTurnToolsetBuilder` 接入 | 工具层与提案测试绿 |
| B-4 | 切换 `AiChatTurnService` 注册，删除 `MafAiChatClient`、`AiSubAgentInvoker`，同批迁移全部旧测试与调用点，清理 `IOptionsMonitor<AiRagOptions>` 注入 | 解决方案构建 0 error；AI 单测/集成测试绿且用例数不少于重构前（`AiTests.cs` 96 个、`AiSubAgentRuntimeTests` 及 `AiToolCatalog`/`SchedulingAiToolProposal`/`WorkflowAiToolProposal`/`SchedulingAiToolCatalog` 逐条核对），断言口径不变；FIX-1 受影响断言按 R-QA-3 更新 |
| B-5 | 落地 `AiChatArchitectureTests`、DI 解析冒烟、FIX-1 回归；跑 `./tools/gate.ps1` | 全部门禁绿 |

### 8.2 验收标准

1. `AiChatTurnService` + 各阶段类的构造依赖、行数与门禁符合 §2.1；`Chat/Turns` 无 `?` 构造参数与 `IServiceProvider`。
2. §3.6 的 I-1~I-13 与 §7.1 矩阵全部有自动化断言；FIX-1 单独用例。
3. 对外契约零变化：控制器无需改动（除构造无关的既有接口），SSE 帧类型与字段不变。
4. `./tools/gate.ps1` 全绿；无新增 warning 基线外告警。

---

## 9. 风险与缓解

| 风险 | 缓解 |
|---|---|
| 状态机合流引入流式/配额/落库细节漂移（尤其取消、首帧前失败、`usageRecorded`/`quotaSettled` 边界） | 以现类逐条路径为清单写 §7.1 矩阵；把 `try/finally` 收尾语义集中到单一 `AiTurnAccounting` 流程并用双输出端参数化测试锁定；实现时逐段对照原代码而非重写逻辑 |
| Channel 适配改变首帧时机、取消传播或异常类型 | 单读单写无界 channel；生产任务异常用 `ExceptionDispatchInfo` 原样重抛；消费端提前退出时取消并等待收尾；补首帧前异常、首帧后取消、正常完成三组测试；心跳仍由控制器 SSE 层负责 |
| 工具来源拆分引入可见性/预算顺序回归 | 迁移既有登记代码原样搬迁，授权/优先级算法不动；保留并复用 `AiToolCatalogTests` 全部断言；新增来源清单与旧 `CollectAsync` 顺序对照测试 |
| 子智能体改由引擎实现造成递归深度/异常语义偏差 | 保持深度校验位置与异常包装分支不变；新增父子嵌套并发、失败降级、用量归因测试；`AiTurnAttemptScope` 每次新建 |
| 构造约束门禁误伤数据 record/内部 helper | 门禁只约束命名空间内被 DI 注册的编排类（以注册表/显式清单为准），record 与纯函数类型豁免；金丝雀验证扫描函数有效 |
| 旧测试大量依赖私有静态方法 | 将纯函数迁移到明确归属类型并对外 `internal`（`InternalsVisibleTo` 已存在），测试断言不变；不保留旧类静态转发 |
| 工具来源外移触发既有源码文本门禁 | `SchedulingConfigArchitectureTests` 两条用例以 `AiToolCatalog.cs` 文本块/行序为判据，B-3 后失效（R-ARC-1） | 同批迁移判据至 `Tools/Sources/*.cs` 并保留语义断言；纳入 B-3 出口条件；金丝雀验证新判据能命中 |

---

## 10. 评审结论（多视角）与方案修订

> 评审基线：2026-12 对当前代码树逐条核验（非引用既有结论）。以下每条附核验证据；修订项编号供实施追踪。

### 10.1 产品经理视角

- **问题真实性：P-1~P-8 全部属实。** 证据：`MafAiChatClient.cs` 1942 行、主构造 34 参（`:34-68`）、`PrepareAsync` 约 300 行、`ChatStreamAsync` 约 260 行；可空装配点 `:217`、`:404`、`:831-838`；`AiSubAgentInvoker.cs:22` 容器定位；`AiToolCatalog` 14 参（`:173-187`）；`turnInfo is not null` 恒真（`:167/:232/:307/:503`）而根轮 `turnInfo ??= MafTurnInfo.Root(...)`（`:140/:280`）恒非空。
- **缺陷严重度：P-8 最高且已在影响用户可见功能。** 会话列表按 `!IsSubAgentThread` 过滤（`Persistence.FreeSql/Persistence/Repositories/AiChatSessionStore.cs:322,331`），而所有根轮都写入 `true`，侧栏会话列表为空或近乎不可用；其余 P-1~P-7 属结构性技术债。
- **必要性成立**：继续向唯一大类追加，下一个 AI 能力必然成为第 35 个构造参数；双路径漂移与轮级状态串扰是结构性的，局部修补无法根除。
- **业务完整性**：I-1~I-13 覆盖 FR-1~FR-7/FR-9；非目标承诺不动 HTTP/SSE/错误码/表结构，除 FIX-1 外无需求语义变更。
- **最优解判断**：在「MAF 单运行时 + 项目未发布」前提下，一步到位拆分是成本最低且能根除问题的方案；不存在更优的低风险替代。
- **R-PM-1**：FIX-1 独立成单独提交并在 MR 单独标注，便于线上定位与回滚评估；实施时不得与其他语义调整混在同一次提交。

### 10.2 系统架构师视角

- **前后端闭环成立**：`AiChatController` 仅依赖 `IAiChatClient`/`IAiChatStreamClient` 接口（`:43-44`），SSE 由 `SseClient` 写出；替换端口实现即可保持契约零变化，控制器无需改动。
- **兼容性核验通过**：`InfrastructureBoundaryTests` 允许 `MudAdmin.Ai` 引用 SharedKernel/Api.Contracts/Domain/Application/Abstractions；`LayeringTests` 不含 Ai；`DirectoryLayoutArchitectureTests` 无目录白名单；Ai 未设覆盖率阈值；ArchTests 工程已在 `MudAdmin.slnx`，新增测试类无需登记。
- **依赖图无环**：`AiTurnEngine → AiTurnPlanner → 准备阶段`，`IAiSubAgentInvoker` 由引擎以方法参数下传，不经 DI 解析自身。
- **R-ARC-1（阻塞项）**：`SchedulingConfigArchitectureTests` 两条门禁以 `AiToolCatalog.cs` 源码文本为判据，B-3 后失效，必须同批改造（详见 §7.3 引用块与 §9 风险表）。
- **R-ARC-2**：明确 MAF 围栏仅约束 `Microsoft.Agents.AI` 专属类型（`ChatClientAgent`/`AgentSession`/`AgentResponse`/`AgentResponseUpdate`）；`ChatMessage` 等 `Microsoft.Extensions.AI` 类型出现在 `AiTurnAttemptPlan.Messages` 是消息拼装必需，不得纳入禁令。
- **R-ARC-3**：`AiRuntimeInfoProvider` 走授权页口径（`GetVisibleNamesAsync`），B-3 后需明确其 `AiToolSourceContext` 构造方式（ListAsync 语义、占位函数），保持授权页工具集合与现状完全一致。

### 10.3 高级程序员视角

- **重复真实存在**：`ChatCoreAsync`（`:137-261`）与 `ChatStreamAsync`（`:263-523`）各自实现降级循环、配额预留/归还/结算、脱敏、落库、用量、无命中短路与 `finally` 收尾，合流收益明确。
- **冗余清理正确且必要**：`AiToolProposalState.TryClaim` 为非原子读改写（置位在检查之后），并发工具调用下可重复占槽；`Interlocked` 化是正确性修正，不是可选优化。
- **边界需在实施中固化**：MAF 类型只能出现在 `AiModelTurnRunner`/`AiAgentFactory`；`AiQuotaLedger`（配额账本）与 `AiChatUsageWriter`（用量行）职责不同，不得合并为同一对象。
- **R-DEV-1**：纯函数按 §5.3 指定归属迁移，禁止在新阶段类之间互相复制私有静态工具；出现同名辅助方法时收敛到 `AiTurnMessageComposer` 或对应阶段。

### 10.4 质量保障视角

方案整体可落地（行为矩阵、状态机双输出端对照、DI 解析冒烟、带金丝雀门禁齐备），需补以下缺口并纳入 B-4/B-5 出口条件：

- **R-QA-1**：`AiTests.cs` 现有 96 个用例的迁移口径未量化。要求「只替换装配、不改断言、用例数不减少」，B-4 出口逐条核对，引入 `AiTurnTestHarness` 后不得静默丢弃用例。
- **R-QA-2**：缺流式帧序列 golden 对照。I-11 要求帧顺序与字段，需补一条成功流与一条降级流的帧序列基线断言，避免只断言最终 reply。
- **R-QA-3**：FIX-1 会改变落库断言。需列出所有断言根会话 `IsSubAgentThread=true` 的用例并改为 `false`，同时补子轮 `true` 与预览/无命中/子轮三条路径的一致性用例。
- **R-QA-4**：集成测试 `AiToolCatalogTests`(707)/`SchedulingAiToolProposalTests`(481)/`WorkflowAiToolProposalTests`(258)/`SchedulingAiToolCatalogTests`(242) 均直接 `new`，B-3 后构造签名变化大；要求断言零放宽、出口核对用例数。
- **R-QA-5**：并发嵌套隔离（I-13/P-3）需固化可断言手段：同一 Scoped 实例上父轮与子轮经 `Task.WhenAll` 交错执行，断言答案/预算/提案互不串。

### 10.5 结论

方案方向正确、可实施。**修订点共 10 条**（R-PM-1；R-ARC-1~3；R-DEV-1；R-QA-1~5）。其中 **R-ARC-1 为阻塞项**：不处理则 B-3 一落地 `SchedulingConfigArchitectureTests` 即红。实施顺序与出口条件以 §8.1 为准并叠加本节补丁。

---

## 11. 实施结果与验收修正（v1.2 追加）

### 11.1 落地情况

B-1~B-5 已全部完成：`MafAiChatClient`/`AiSubAgentInvoker` 已删除，`AiChatTurnService` + `Chat/Turns` 管线与工具来源插件化均已上线，`AiChatArchitectureTests`（G-AI-1~5）与 DI 解析冒烟齐备。验收基线（本地实测）：

| 门禁 | 结果 |
|---|---|
| `MudAdmin.UnitTests`（AI 域） | 845 通过（重构期间新增 10 例验收用例） |
| `MudAdmin.ArchTests`（`AiChatArchitectureTests`） | 10 通过 |
| `MudAdmin.IntegrationTests`（AI 域） | 126 通过 |

### 11.2 验收中修复的缺陷（本次）

| 编号 | 缺陷 | 修复 |
|---|---|---|
| F-1 | 流式首帧失败时底层迭代器泄漏：`events`/`raw` 在 try 内赋值，三个 catch 分支无法释放 | 提升到 try 外并在所有失败分支静默释放；`AiModelStreamSession.HasCurrent` 死字段一并删除 |
| F-2 | 工具来源收窄后，未登记在快照 `ToolNames` 的模块工具（文档/工作流/调度/记忆等）被误过滤，绕过发布快照 | 统一 `AiToolSnapshotNames.IsSelected`（skills 为 null 放行；否则须在 `ToolNames` 内），恢复旧 `CollectAsync` 语义 |
| F-3 | 工作流/调度提案在模块异常路径未归还占用的提案槽位，模型无法修正重试 | 异常过滤器中 `RollbackClaim()` |
| F-4 | 非流式成功路径先回调 sink 再置成功：sink 写失败会把已服务轮次误判为失败并归还预扣 | 先置 `success=true` 再 `OnCompletedAsync` |
| F-5 | `McpClientToolSource` 等构造残留可空参数与恒真默认值（`?? 60`/`?? 4`/无用 `ConfigVersion`） | 改为必选取值，删除死字段 |
| F-6 | 死代码：`AiReplyCollector` 完成 TCS、`degradedFrom` 恒 null 形参、`AiTurnPreparation.IsSubAgentThread` 双源陷阱 | 全部删除；子链标记统一由 `AiTurnCallContext.IsSubAgentThread => Depth > 0` 派生 |

### 11.3 R-QA 缺口收口

| 编号 | 收口方式 |
|---|---|
| R-QA-1 | `AiTests.cs` 用例数 96 → 100（只增不减）；引入共用装配入口（真实阶段 + 端口替身），无静默丢弃 |
| R-QA-2 | 新增帧序列 golden：`AiTests` 成功流/降级流各一条端到端基线，`AiTurnEngineTests` 增量+思考+完成事件顺序基线 |
| R-QA-3 | 新增根会话/无命中落库 `IsSubAgentThread=false` 显式断言（引擎级 + 端到端）；子轮 `true` 与预览不落库沿用既有断言 |
| R-QA-4 | 工具层集成测试直接 `new` 已适配新构造，断言未放宽；四类用例数 44/15/8/12 全绿 |
| R-QA-5 | `AiTurnEngineTests.并发嵌套轮次_作用域实例互不共享且答案不串`：同一引擎实例上两根轮 + 一子轮 `Task.WhenAll` 交错，断言答案/预算/提案槽位/作用域实例互不共享 |

---

## 附录 A 关键签名骨架

```csharp
namespace MudAdmin.Ai.Chat;

public sealed class AiChatTurnService(AiTurnEngine engine) : IAiChatClient, IAiChatStreamClient
{
    public Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
        => engine.RunAsync(request, new AiReplyCollector(), ct);

    public async IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(
        AiChatRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var channel = Channel.CreateUnbounded<AiChatStreamChunk>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var run = engine.RunAsync(request, new AiChunkWriter(channel.Writer), cts.Token);
        await foreach (var chunk in channel.Reader.ReadAllAsync(ct)) yield return chunk;
        // 消费端提前退出：取消并等待 engine 收尾；run 异常以 ExceptionDispatchInfo 原样抛出
    }
}
```

> `AiChatTurnService` 也可注入 `IIdGenerator` 生成根 `AiTurnCallContext`；更简单的方式是由引擎在 `RunAsync` 内部创建根调用上下文并持有准备/执行依赖（本方案采用后者，入口保持 1 个依赖）。

```csharp
internal sealed record AiTurnCallContext(
    long TurnId, long? ParentTurnId, int Depth, int MaxReferenceDepth, long? SubAgentId, bool Preview)
{
    public bool IsSubAgentThread => Depth > 0;           // FIX-1：根轮 Depth=0
    public static AiTurnCallContext Root(IIdGenerator ids)
        => new(ids.NextId(), null, 0, DefaultMaxReferenceDepth, null, false);
}

internal sealed record AiTurnPreparation(
    string SessionId, bool Preview, string UserContent, string? AttachmentsJson,
    IReadOnlyList<AiResolvedAttachment> Attachments, AiPublishedAgent Agent, AiChatScope Scope,
    string ChatMode, IReadOnlyList<AiChatHistoryMessage> KnowledgeContext,
    IReadOnlyList<AiChatHistoryMessage> MemoryContext, IReadOnlyList<AiChatCitation> Citations,
    string? NoHitReply, AiSamplingOverride? SamplingOverride = null, AiAutoRunContext? AutoRun = null);
    // 子链标记不落在本对象，统一由 AiTurnCallContext.IsSubAgentThread 派生

internal sealed record AiTurnAttemptPlan(
    AiTurnPreparation Preparation, AiTurnCallContext Call, AiModelDescriptor Model,
    string? Instructions, string ChatMode, AiAgentModelParameters EffectiveParameters,
    IReadOnlyList<AITool> Tools, IReadOnlyList<ChatMessage> Messages, bool ContextReset,
    AiChatScope Scope, AiTurnAttemptScope AttemptScope, string? DegradedFrom = null);

internal sealed class AiTurnAttemptScope
{
    public required AiTurnToolScope ToolScope { get; init; }
    public required AiToolTurnBudget ToolBudget { get; init; }
    public required AiSubAgentCallContext? SubContext { get; init; } // 无子智能体时 null
    public required IReadOnlyDictionary<long, string> SubAgentNames { get; init; }
}

public sealed class AiTurnToolScope
{
    public required long UserId { get; init; }
    public required string SessionId { get; init; }
    public required AiToolProposalState Proposals { get; init; }
    public required AiDocumentTurnBudget DocumentBudget { get; init; }
}
```

```csharp
internal interface IAiTurnEventSink
{
    ValueTask OnContextResetAsync(AiTurnAttemptPlan plan, CancellationToken ct);
    ValueTask OnNoHitAsync(AiTurnAttemptPlan plan, string visibleText, CancellationToken ct);
    ValueTask OnTextDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct);
    ValueTask OnReasoningDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct);
    ValueTask OnPhaseAsync(AiTurnAttemptPlan plan, string phase, string? text,
        AiSubAgentCallInfo? subAgent, CancellationToken ct);
    ValueTask OnPendingActionAsync(AiTurnAttemptPlan plan, AiPendingAction action, CancellationToken ct);
    ValueTask OnAnswerFinalAsync(AiTurnAttemptPlan plan, string answer, CancellationToken ct);
    ValueTask OnRecommendationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<string> items, CancellationToken ct);
    ValueTask OnCompletedAsync(AiTurnAttemptPlan plan, AiChatReply reply, CancellationToken ct);
}

internal abstract record AiModelStreamEvent;
internal sealed record AiModelTextDelta(string Text) : AiModelStreamEvent;
internal sealed record AiModelReasoningDelta(string Text) : AiModelStreamEvent;
internal sealed record AiModelToolStarted(string CallId, string ToolName) : AiModelStreamEvent;
internal sealed record AiModelToolCompleted(string CallId) : AiModelStreamEvent;
internal sealed record AiModelUsage(int InputTokens, int OutputTokens) : AiModelStreamEvent;
```

```csharp
public interface IAiToolSource
{
    string Key { get; }
    Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context, CancellationToken ct);
}

internal sealed record AiToolSourceContext(
    bool IsSuperAdmin, IReadOnlyCollection<long> RoleIds, AiAgentSkillsConfig? Skills,
    bool ExcludeWriteTools, IReadOnlyCollection<long>? SkillRefs,
    IReadOnlyList<AiPublishedAgent> SubAgents, AiSubAgentCallContext? SubContext,
    IAiSubAgentInvoker? SubAgentInvoker, AiTurnToolScope? TurnScope);
```

## 附录 B 需求追踪

| 需求/约束 | 本方案落点 |
|---|---|
| FR-1 对话（帧协议、停止保存、思考、推荐） | §3.5 状态机 + `AiChunkWriter`/`AiResponseFinalizer`；I-11 |
| FR-2 会话（服务端历史、预算压缩、重置、子链标记） | `AiHistoryAssembler`、`AiChatTurnRecorder`；FIX-1 |
| FR-3 附件 | `AiAttachmentTurnPreparer`、`AiTurnMessageComposer` |
| FR-4 智能体与子智能体 | `AiAgentTurnResolver`、`AiTurnEngine` 显式 `IAiSubAgentInvoker`、`SubAgentToolSource` |
| FR-5 模型配置与降级 | `AiAgentTurnResolver` 参数策略、`AiModelFallbackResolver`、状态机降级循环 |
| FR-6 工具/MCP/技能/提案 | §4 工具来源与 `AiTurnToolScope`；`GuardedAIFunction` 保留 |
| FR-7 配额、用量、安全 | `AiQuotaLedger`、`AiChatUsageWriter`、`AiResponseFinalizer`、MASK 单例 |
| FR-9 提示词中心槽位 | `AiAgentTurnResolver`（模式协议段）与 `AiResponseFinalizer`（推荐）/ `AiMemoryAugmenter`（记忆包装）/ `AiKnowledgeAugmenter`（改写扩展）继续经 `AiPromptSlotProvider` |
| 运行语义 §6.1/§6.2 | §3.5 步骤与 §3.6 不变式矩阵 |
| 架构门禁（依赖/时间/JSON/日志/注释） | 新阶段类保持既有约束：`TimeProvider`、`JsonDefaults`、`[LoggerMessage]`、中文注释无编号/装饰线 |
