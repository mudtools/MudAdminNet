# ADR-0007：AI 子系统 —— 上下文与共享适配器划分

- 状态：Accepted
- 日期：2026-12-24
- 定位：ADR-0000 中「AI 相关组件」的专门细化，给出精确到目录和文件的归属表。

## 一、四个 AI 限界上下文（L2，项目模板同 ADR-0001：5 个基础项目 + 按需 `Jobs`）

| 上下文 | 核心职责 | 归属聚合 / 实体（`Domain`） | 应用与运行时来源（1.0） |
|---|---|---|---|
| **`AiGovernance`**（AI 治理资产与配额内核） | 后台治理 Agent/模型/Prompt/技能/MCP/数据源；工具授权与工具动作提案状态机（`ConfirmAiToolActionCommand`/`CancelAiToolActionCommand`）；配额策略/分配、**统一配额解析 `AiQuotaResolver` 与 Redis Lua 原子预扣 `AiQuotaReserver`**、额度试算；AI 用量记录 | `Agent`/`AgentVersion`/`AgentSkillRef`/`AgentKnowledgeRef`/`AgentSubAgentRef`（引用子表随 Agent 聚合）、`Model`、`Prompt`/`PromptVersion`、`Skill`/`SkillVersion`/`SkillEvent`、`McpServer`、`ProviderModelPreset`、`DataSource`、`ToolAction`、`ToolGrant`、`QuotaPolicy`、`QuotaAssignment`、`Usage`（`SysAiUsage`） | `Domain/AI` 上述实体 + `Application/Ai` 治理/配额/工具授权/工具动作提案/用量查询用例 + `Application/System/{AiGovernance,AiSkills,AiAsset,AiAgentPublish}`（48）+ `MudAdmin.AI/Quota`（3 文件）+ `Usage/AiUsageRecorder.cs` + `SqlQueryToolSource`/`AiSqlQueryService`/`AiSqlGuard`/`AiDataSourceRepository` 数据源工具链 |
| **`AiConversation`**（AI 对话与记忆） | 会话/轮次/上下文压缩、记忆检索与同步、反馈、推荐、**用户 AI 偏好**、对话上下文预算与用量估算、对话运行时入口信息 | `ChatSession`（`SysAiChatSession`）、`ChatTurn`、`ChatCompaction`、`AgentMemory`、**`UserPreference`（`SysAiUserPreference`，只归这里）** | 上述 5 实体 + `Application/Ai`（Session/Memory/Feedback/Preference 命令查询）+ `MudAdmin.AI/{Chat(29),Memory(4),Recommendation(1),Governance(2)}` + `Runtime/AiRuntimeInfoProvider.cs` + `Usage` 中上下文用量 2 文件（`AiContextBreakdownCalculator.cs`/`AiContextUsageProvider.cs`，用量 DTO 复用 `AiGovernance.Contracts` 的 `AiResponseUsage`）+ `MemoryToolSource` 与 `Memory/AiMemoryToolService.cs` + `Ports/` 的 `AiChatContextSpec`/`AiChatHistoryRow`/`AiCompactionPolicy` 内部记录 |
| **`AiOrchestration`**（AI 编排与自动运行、工具运行时） | 声明式 DSL 编译与节点执行、Eval、Replay、Checkpoint、AgentTemplate、表达式、画布；**自动运行 `AgentRun` 与后台执行器**；工具目录聚合、工具轮次预算、技能运行时工具装配、MCP 工具调用、子代理调用 | `modules/AiOrchestration` 自有实体（`SysAiWorkflowRun`/`SysAiWorkflowCheckpoint`/`SysAiAgentTemplate`/Eval 系列等）+ **`AgentRun`（`SysAiAgentRun`）** | `modules/AiOrchestration`（81）+ `Application/Ai/Automation`（4 文件含 `AiAgentRun` 命令）+ `MudAdmin.AI/{Orchestration(5),Automation(1)}`（`AiAgentRunExecutor`）+ `Tools/` 中工具目录与运行时文件（明细见 §五表，**不含 `GuardedAIFunction`、不含各业务上下文自有 ToolSource**）+ `Runtime/AiMcpDirectoryLookup.cs` 与 `McpClientToolSource` |
| **`AiKnowledge`**（知识库） | 知识库、文档分块、索引流水线、同步检索查询、向量同步、ACL 权限、检索增强 | 模块 `Base`/`Document` 聚合等（`AiKnowledgeBase`/`AiKnowledgeDocument`） | `modules/AIKnowledge`（174，**其中纯向量存储客户端后端剥离到 L1 `Ai.Providers`**）+ `MudAdmin.AI/Retrieval` 检索增强应用逻辑 + `RetrievalToolSource` + `RemoteFileToolSource`（远程文件导入知识库工具，调 L0 `IRemoteFileParser`） |

> `Domain/AI` 26 个文件归属规则：**Agent 聚合的引用/版本子表归 `AiGovernance`，会话/偏好归 `AiConversation`，运行记录归 `AiOrchestration`**，不留无主文件；迁移 PR 附 `Domain/AI` 目录文件名到上表四行的逐文件核对清单。

**外部依赖**：`OpenAI` 2.15、`Microsoft.Extensions.AI`（MAF；`AIFunction` 等纯抽象在 `Microsoft.Extensions.AI.Abstractions` 包）、Qdrant（HTTP/Npgsql 等向量后端客户端）、OCR 在 `MudAdmin.Documents`（`Sdcb.SimdPaddleOCR`）。

## 二、AI 相关共享适配器（L1）及 L0 端口（L2 永不 ProjectReference L1）

| L1 适配器 | 职责（严格边界） | 来源（1.0） | L0 端口（在 `MudAdmin.Platform.Abstractions`） |
|---|---|---|---|
| **`Ai.Providers`** | 模型客户端（OpenAI Chat/Embedding/Rerank，可扩 Anthropic/本地）、模型注册表与探针、向量库客户端后端（Qdrant/PgVector/BuiltIn 统一一套 `IVectorStore` 实现，支持 AiKnowledge 知识向量与 AiConversation 记忆向量契约）、MCP 协议客户端与传输连接工厂、MCP 探针、Web 搜索实现 | `MudAdmin.AI/Models` + `Information` + `McpServerProbe.cs` + MCP 客户端连接工厂 + `AIKnowledge` 模块 `VectorStores` 中的后端客户端实现（索引集合/知识库同步编排仍留在 `AiKnowledge.Application` 调 `IVectorStore` 完成） | `IAiModelRegistry`（返回纯模型连接/能力技术 DTO）、`IChatModelClient`/`IEmbeddingProvider`/重排技术端口、`IVectorStore`、`IMcpProbePort`（参数只用原始传输/URL/headers/超时，返回 L0 技术探针 DTO）、`IWebSearchProvider`。**移除** Embedding 缓存与 `Runtime(McpDirectory)` |
| **`Ai.Tooling`** | Token 计数、AI JSON 回复提取、本地代码沙箱、`GuardedAIFunction`（超时/错误信封/单条截断/指标防护）工厂、分布式 Embedding 缓存 | `Usage/AiTokenCounter.cs`（仅此文件）、`Serialization/AiJsonReplyExtractor.cs`、`Sandbox/LocalCodeExecutionSandbox.cs`、`Tools/GuardedAIFunction.cs`（仅此一处）、`Caching/DistributedEmbeddingCache.cs` | `ITokenCounter`、`IAiReplyJsonExtractor`、`ICodeSandbox`、`IGuardedAiFunctionFactory`（返回 `Microsoft.Extensions.AI.AIFunction`，L2 仅引用 `Microsoft.Extensions.AI.Abstractions` 抽象包）。`DistributedEmbeddingCache` 在 L1 内部注入 L0 `ICache`（由 `Caching.Redis` 实现，L3 注入） |
| **`DocumentProcessing` + `DocumentProcessing.Ocr`**（详见 ADR-0006） | 文档解析/OCR/版面/PDF/Excel/远程文件解析纯技术能力 | `MudAdmin.Documents` 技术部分；`MudAdmin.AI/Tools/AiRemoteFileParser.cs` 的纯远程抓取解析适配（内部走 `OutboundPolicyGuard`）；`PdfPageVisionTranscriber`/`KnowledgeVisionTranscriber`/`DocumentRegionDescriber` 中**纯视觉/OCR 模型调用与图像处理技术实现**放 `DocumentProcessing`（通过 L0 模型客户端端口调 AI 模型，不引用任何 L2 上下文类型） | `IDocumentTextExtractor`/`IDocumentOcrEngine`/`IDocumentLayoutAnalyzer`/`IPdfGenerator`/`IRemoteFileParser` 等。业务提示词组装、知识库区域描述业务规则与 ACL 留在对应上下文 `Application` |

## 三、`MudAdmin.AI` 根目录与 `Usage/` 分流

**根目录 4 文件**：
- `AiServiceCollectionExtensions.cs`（`AddMudAdminAi`）→ **拆解消亡**：拆成 L1 `AddAiProviders()`、`AddAiTooling()` 与四个 AI 上下文各自的 `Add{Context}Application()` / `Add{Context}Infrastructure()`，由 L3 按宿主矩阵组合，不保留跨全部 AI 上下文的统一注册大方法。
- `McpServerProbe.cs` → L1 `Ai.Providers`（实现 L0 `IMcpProbePort`）。
- `QuestionTextPatterns.cs` → 纯文本正则模式常量放 **L0 `Platform.Abstractions`**（如 `AiTextPatternConstants` 或同名静态类），供 `AiKnowledge` 分块与 `AiConversation` 推荐直接引用。
- `GlobalUsings.cs` → **删除不迁移**：各新程序集显式写所需 `using`，废止全局隐式注入。

**`Usage/` 5 文件逐一落位（不整文件夹进 L1）**：
1. `AiTokenCounter.cs` → L1 `Ai.Tooling`（实现 L0 `ITokenCounter`）。
2. `AiUsageRecorder.cs` → `AiGovernance.Application`（封装为 `RecordAiUsageCommand` Handler，实现 `INonTransactionalCommand` 走尽力而为独立记录并登记白名单，或在本上下文短事务落 `IAiUsageStore`；跨上下文用量上报契约 `RecordAiUsageCommand` 放 `AiGovernance.Contracts`，用量失败不得导致主业务回滚）。实现持久化 `IAiUsageStore` 放 `AiGovernance.Infrastructure`。
3. `AiContextBreakdownCalculator.cs` → `AiConversation.Application`（上下文预算/构成估算）。
4. `AiContextUsageProvider.cs` → `AiConversation.Application`（会话上下文用量估算，依赖会话存储与模型窗口）。
5. `AiResponseUsage.cs` → `AiGovernance.Contracts`（纯用量 DTO，全局只定义一份；`AiConversation` 引用 `AiGovernance.Contracts` 直接使用，不在 Application 重复定义同名 record）。

## 四、关键约束

**A. 上下文 Contracts 依赖 DAG（与 ADR-0003 §1 完全一致）**
- **工具 SPI 闭包不再放 `AiGovernance.Contracts`**：`IAiToolSource`、`IAiToolActionExecutor`、`AiToolSourceContext`、`AiToolFunction`、`AiToolDescriptor`、`AiTurnToolScope`、`AiSubAgentCallContext`、`IAiSubAgentInvoker`、`AiToolProposalState`、`AiPublishedAgent`、`AiAgentSkillsConfig`、`AiAgentKnowledgeConfig`、`AiRetrievalModes`、`AiAgenticDepths` 及 `[RequireAiToolActionPermission]` 等全部定义在 **L0 `MudAdmin.Platform.Abstractions.AiTooling`**；业务上下文（`Documents`/`Platform`/`Workflow`/`AiKnowledge`）实现工具源与执行器只依赖 L0，**不引用 `AiGovernance.Contracts`**。`AiGovernance.Contracts` 仅保留治理侧跨上下文消息/事件与只读 SPI：`IAiToolGrantProvider`、`IAiAgentRuntimeReader`、`IAiMcpServerDirectory`、`RecordAiUsageCommand`、`ReserveAiQuotaCommand`（配额预留/试算/解析命令）、`AgentPublishedIntegrationEvent` 等。
- `AiGovernance.Contracts`：不引用任何其他上下文 `Contracts`。
- `AiKnowledge.Contracts` → 仅可引 `Platform.Contracts`：放 `SearchKnowledgeQuery` 等检索查询契约与文件元数据只读查询（工具 SPI 已移 L0，不再引 `AiGovernance.Contracts`）。
- `AiOrchestration.Contracts` → 可引 `AiGovernance.Contracts`、`AiKnowledge.Contracts`：放 `IAiToolInvoker`（工具调用入口）、工具目录只读查询契约（供对话工具循环用；描述符 DTO 来自 L0 `Platform.Abstractions.AiTooling`）、编排运行状态查询契约；`AiOrchestration.Application` 可直接引用 `Workflow.Contracts`（`StartProcessCommand`/`TaskCompletedIntegrationEvent`）。
- `AiConversation.Contracts` → 可引 `AiGovernance.Contracts`、`AiOrchestration.Contracts`、`AiKnowledge.Contracts`（单向，其余三者绝不反向引用 `AiConversation.Contracts`）。
- 跨上下文同步调用一律在调用方 `Application` 发对方 `Contracts` 的 `ICommand`/`IQuery`（或注入 L0 工具 SPI / 对方 `Contracts` SPI），宿主 `options.Assemblies` 以编译期 `typeof(...)` 常量同时列出提供方 `Application` 与相关 `Contracts` 程序集（Mediator 3.0.2 源生成器约束见 ADR-0003 §1 / ADR-0005）。读操作自动加入当前 Scoped `IFreeSql` 事务，不开新连接。

**B. 工具提案状态机（AiGovernance）与外部执行器（各业务上下文）解耦**
- `ConfirmAiToolActionCommand` / `CancelAiToolActionCommand` record 放 `AiGovernance.Contracts`（供外部确认 API 或跨上下文调用），`ConfirmAiToolActionCommandHandler` 在 `AiGovernance.Application`：保持**非事务 CAS 语义**（`INonTransactionalCommand` 白名单登记 + `TryConfirmAsync` + 外部执行器 + 失败 `RevertToPendingAsync`）。
- `ConfirmAiToolActionCommandHandler` 注入 `IEnumerable<IAiToolActionExecutor>`（L0 接口），按提案 `ToolKey` 在字典中精确匹配（匹配 0 个时返回 Handler 既有"该提案类型的执行器未启用"可读错误分支，不用可空字段 `= null` 猜实现）；各执行器实现 L0 `Platform.Abstractions.AiTooling.IAiToolActionExecutor` 并 `TryAddEnumerable` 注册，不引用 `AiGovernance.Contracts`。
- 各执行器唯一归属：
  - `DocumentToolActionExecutor`（`propose_document`）→ **`Documents.Application`**，直接非空构造注入本上下文文档草稿写入端口，复用文档 ACL 与用例。
  - `Scheduling*ActionExecutor` 4 个（`SchedulingToolActionExecutors.cs`）→ **`Platform.Application`**。
  - 工作流类提案执行器（业务工作流提案）→ **`Workflow.Application`**（直接调本上下文发起流程用例）。

**C. AiOrchestration 与 BPMN Workflow 独立但经契约集成（无环）**
- 两者不合并：`Workflow` 是人工审批流程引擎；`AiOrchestration` 的 `ApprovalNodeHandler`/`UserFillUpNodeHandler` 需要发起审批并立即拿流程实例 ID 时，注入 `ISender` 发送 **`Workflow.Contracts` 的 `StartProcessCommand`**（同步返回实例 ID）；审批节点完成回调由 `AiOrchestration` 订阅 **`Workflow.Contracts` 的 `TaskCompletedIntegrationEvent`**（事件入 Outbox，经 Inbox 幂等消费）。
- `Workflow` 只发布自己的契约事件，**不引用 `AiOrchestration.Contracts`**；`MudAdmin.AI/Workflow`（AI 表单 schema/工作流业务工具）归 `Workflow.Application`。

**D. 配额解析核心唯一、试算与实扣同源**
- `MudAdmin.AI/Quota/`（`AiQuotaResolver`、`AiQuotaReserver`、`AiQuotaInvalidationService`）全部放 `AiGovernance.Application`（解析/预留编排逻辑，预扣通过 L0 `IAtomicScript` Lua 端口与 `ICache` 完成，Redis 实现在 L1 `Caching.Redis` 由 L3 注入）。
- **硬规则**：额度试算 `AiQuotaTrialQuery` 与实扣 `AiQuotaReserver` **必须调用同一个 `AiQuotaResolver` 入口解析配额上限与维度**，禁止试算一套逻辑、实扣另一套逻辑（由 ADR-0005 §4.7 单测保证）。
- 配额策略变更发布 `QuotaPolicyChangedIntegrationEvent`（`AiGovernance.Contracts`），`AiConversation` 等订阅后立即刷新会话内额度快照，不得只等后台定时任务或长 TTL 过期。

**E. 跨程序集可见性与 `internal` 审计**
- `Application/System/Ai*` 与 `MudAdmin.AI` 中大量 `internal` 类（如 `OrchestrationPublishRule`、`SkillFrontmatterParser` 等）：①只被一个程序集使用的 `internal` 类随其调用方移入该程序集并保持 `internal`；②确需被同上下文另一层使用的，把接口与实现放在同一程序集，或将必须跨层/跨上下文的契约提升为 `public` 放进 `Contracts`（跨上下文）或 `Application` 公共端口（上下文内）。**禁止用 `InternalsVisibleTo` 连接不同上下文程序集**；测试可见性仅 `InternalsVisibleTo` 本上下文 `Tests` 程序集。

## 五、迁移映射表（1.0 → 2.0，逐目录/逐文件）

### 5.1 `Domain/AI`、`Application/*` 与契约

| 1.0 单元 | 2.0 归宿 | 说明 |
|---|---|---|
| `Domain/AI` 治理实体 + 3 个 `Agent*Ref` 引用子表 | `AiGovernance.Domain` | 含 `Agent`/`AgentVersion`/`Model`/`Prompt`/`PromptVersion`/`Skill`/`SkillVersion`/`SkillEvent`/`McpServer`/`ProviderModelPreset`/`DataSource`/`ToolAction`/`ToolGrant`/`QuotaPolicy`/`QuotaAssignment`/`Usage` |
| `Domain/AI` 会话/记忆/偏好实体 | `AiConversation.Domain` | `ChatSession`/`ChatTurn`/`ChatCompaction`/`AgentMemory`/`UserPreference` |
| `Domain/AI` `AgentRun`（`SysAiAgentRun`） | `AiOrchestration.Domain` | 与 `Automation` 用例和 `AiAgentRunExecutor` 同上下文 |
| `Application/Ai` 治理/模型/Prompt/技能/MCP 配置相关命令查询（及治理资产在 `Application/System/Ai*` 中的部分） | `AiGovernance.Application` | 用例纵向切片 `Features/{UseCase}` |
| `Application/Ai` 配额文件（`AiQuotaAssignmentCommands`、`AiQuotaPolicyCommands`、`AiQuotaPolicyQueries`、`AiQuotaQueries`、`AiQuotaTrialQuery`） | `AiGovernance.Application` | 试算复用 `AiQuotaResolver` |
| `Application/Ai` `AiToolActionCommands`（提案确认/取消）、`AiToolCommands`/`AiToolQueries` 中工具授权与动作配置部分、`AiUsageQueries`/`AiUsageWindows` | `AiGovernance.Application` | **工具授权与提案配置归 AiGovernance**；跨上下文被调用的消息 record 放 `AiGovernance.Contracts` |
| `Application/Ai`（Session/Memory/Feedback/Preference） | `AiConversation.Application` | 偏好命令 `AiPreferenceCommands` 与 `UserPreference` 实体同上下文 |
| `Application/Ai/Automation`（4 文件含 `AiAgentRun` 命令查询） | `AiOrchestration.Application`（跨上下文需用的消息 record 入 `AiOrchestration.Contracts`） | — |
| `Application/Ai/Ports`（35 文件：32 接口 + 3 内部记录）与 `AiChatContextSpec`/`AiChatHistoryRow`/`AiCompactionPolicy` | 按三规则分流：①纯技术模型/向量/文件解析端口已在 L0（如 `IAiModelRegistry`）；②**工具 SPI 与闭包 DTO 全部上移 L0 `Platform.Abstractions.AiTooling`**（`IAiToolSource`/`IAiToolActionExecutor`/`AiToolDescriptor` 等）；治理专属跨上下文 SPI 留 `AiGovernance.Contracts`（`IAiToolGrantProvider`/`IAiAgentRuntimeReader`/`IAiMcpServerDirectory`）；③仅本上下文使用的内部端口 → 该上下文 `Application/Ports`（如 `IAiChatSessionStore`→AiConversation、`IAiUsageStore`→AiGovernance） | 三个 `Ai*` 记录文件归 `AiConversation.Application` 内部模型；上下文内部端口签名不得含其他上下文实体 |
| `Application/Ai` 中 `AiDataSourceRepository` 接口、`AiSqlQueryService`、`AiSqlGuard` | 接口在 `AiGovernance.Application`，FreeSql/数据源连接实现（`AiDataSourceRepository` 实现与只读数据源查询执行）在 **`AiGovernance.Infrastructure`**（`AiSqlGuard` 只读 SQL 守卫随服务放 `AiGovernance.Application` 或 `.Infrastructure` 纯函数） | 数据源只读查询工具链闭环在 AiGovernance；`SqlQueryToolSource` 也归 AiGovernance |
| `Application/System/{AiGovernance,AiSkills,AiAsset,AiAgentPublish}`（48） | `AiGovernance.Application` | 技能包/Agent 发布规则跨程序集 `internal` 问题按 §四-E 处理 |
| `Api.Contracts/Ai`（62） | 本地 API DTO → 所属用例 `Features/{UseCase}`；跨上下文消息/事件/治理 SPI → 提供方 `.Contracts`；**工具 SPI 与闭包快照/DTO（`IAiToolSource`、`IAiToolActionExecutor`、`AiToolDescriptor`、`AiPublishedAgent`、`AiAgentSkillsConfig`、`AiAgentKnowledgeConfig`、`AiRetrievalModes`、`AiAgenticDepths`、`AiSubAgentCallContext`、`IAiSubAgentInvoker`、`AiTurnToolScope`、`AiToolProposalState`）→ L0 `Platform.Abstractions.AiTooling`**；`SysAiMcpServerProbeVo` → `AiGovernance.Application` | 路由、JSON 字段名与权限码保持不变 |

### 5.2 `MudAdmin.AI` 文件夹与 `Tools/` 34 文件全表

| 1.0 单元 | 2.0 归宿（唯一） | 说明 |
|---|---|---|
| `MudAdmin.AI/Models` | **L1 `Ai.Providers`** | 模型连接/注册表/探针、OpenAI Chat/Embedding/Rerank 客户端；实现 L0 技术端口 |
| `MudAdmin.AI/Information` | **L1 `Ai.Providers`** | Web 搜索 provider 实现，实现 L0 `IWebSearchProvider` |
| `MudAdmin.AI/Caching`（1，`DistributedEmbeddingCache.cs`） | **L1 `Ai.Tooling`** | 分布式 Embedding 缓存，内部注入 L0 `ICache` |
| `MudAdmin.AI/Serialization`（1，`AiJsonReplyExtractor.cs`） | **L1 `Ai.Tooling`** | 实现 L0 `IAiReplyJsonExtractor` |
| `MudAdmin.AI/Chat`（29） | `AiConversation.Application`（运行时对话服务） | 轮次引擎/摘要/附件/视觉转录编排；文件/模型能力经 L0 端口或本上下文端口，构造函数不引入其他上下文 `Domain` |
| `MudAdmin.AI/Memory`（4）+ `MemoryToolSource.cs` | `AiConversation.Application` | 记忆检索/Embedding/向量同步 + 记忆工具服务（`AiMemoryToolService` 也在此），通过实现 L0 `Platform.Abstractions.AiTooling.IAiToolSource` 注册；`AiChatTurnRecorder`/`AppendAiChatTurnCommand` 同上下文调用 |
| `MudAdmin.AI/Recommendation`（1） | `AiConversation.Application` | 推荐逻辑；正则用 L0 `QuestionTextPatterns` 常量 |
| `MudAdmin.AI/Governance`（2，PromptSlot 缓存） | `AiConversation.Application` | 对话 PromptSlot 缓存（已发布 Prompt 通过 `AiGovernance.Contracts` 查询契约取模板，缓存放消费方） |
| `MudAdmin.AI/Quota`（3） | `AiGovernance.Application` | 配额解析/预留/失效核心 |
| `MudAdmin.AI/Retrieval` | `AiKnowledge.Application`（检索改写/浓缩/增强业务逻辑）；纯视觉/OCR 技术实现 → L1 `DocumentProcessing` | AiOrchestration 的 Retrieval 节点通过 `AiKnowledge.Contracts` 检索查询调用，不复制检索逻辑到编排上下文 |
| `MudAdmin.AI/Orchestration`（5） | `AiOrchestration.Application` | 节点端口适配器，跨上下文调用经对方 `Contracts` |
| `MudAdmin.AI/Automation`（1，`AiAgentRunExecutor`） | `AiOrchestration.Application`（由 `AiOrchestration.Jobs` 或宿主 Worker 切片注册触发） | **只在 Worker/AiWorker 执行切片装配运行**，Api DI 测试断言不启动自动运行循环 |
| `MudAdmin.AI/Scheduling`（1） | **`Platform.Application`**（调度触发业务工具适配，与 `SchedulingAiToolService` 同归属） | — |
| `MudAdmin.AI/Runtime/AiRuntimeInfoProvider.cs` | `AiConversation.Application` | 聚合 L0 `IAiModelRegistry` + `AiGovernance.Contracts` 的 `IAiAgentRuntimeReader` + 本上下文用户偏好，生成对话运行时入口信息 |
| `MudAdmin.AI/Runtime/AiMcpDirectoryLookup.cs` + `MudAdmin.AI/Tools/McpClientToolSource.cs`（位于 `Tools/` 根） | `AiOrchestration.Application`（MCP 工具目录查询与工具源调用逻辑） | `AiMcpDirectoryLookup` 注入 Scoped 的 `AiGovernance.Contracts.IAiMcpServerDirectory` 接口（实现在 `AiGovernance`，数据归治理上下文），不直读他上下文表；MCP 底层连接由 L1 `Ai.Providers` 的 MCP 客户端端口提供 |
| `MudAdmin.AI/Workflow`（2） | `Workflow.Application` | 工作流业务表单 schema/AI 业务工具（Approval 引擎节点在 `modules/AiOrchestration` 归 AiOrchestration） |
| `MudAdmin.AI/Tools` 根 19 文件 | 分别归 L1 `Ai.Tooling`、L1 `DocumentProcessing`、`AiGovernance(.Contracts)`、`AiOrchestration.Application`、`Documents.Application` | 逐文件见下表 |
| `MudAdmin.AI/Tools/Sources` 15 文件 | 分别归 `AiOrchestration`/`AiConversation`/`AiKnowledge`/`Documents`/`Platform`/`AiGovernance` 的 `Application` | 逐文件见下表 |

**`Tools/` 根 19 文件精确归属（合计 19，无重复）**：

| 文件 | 2.0 归宿 | 备注 |
|---|---|---|
| `AiAutoRunBudget.cs` | `AiOrchestration.Application` | 自动运行预算 |
| `AiBusinessToolService.cs` | `AiOrchestration.Application` | 业务工具调度路由，通过 `IAiToolActionExecutor`/工具契约调用，不直写业务表 |
| `AiDocumentToolService.cs` | 工具编排与 ACL/权限逻辑 → `Documents.Application`；纯文档解析 → L1 `DocumentProcessing`（经 L0 端口） | 文档 AI 工具与文档 ACL 同一上下文 |
| `AiRemoteFileParser.cs` | **L1 `DocumentProcessing`** | 实现 L0 `IRemoteFileParser`，纯技术下载解析，出站必走 `OutboundPolicyGuard` |
| `AiSkillGuidanceTracker.cs` | `AiOrchestration.Application` | 技能运行时引导状态跟踪 |
| `AiSkillParameterInjector.cs` | `AiOrchestration.Application` | 技能参数注入 |
| `AiSkillSelection.cs` | `AiOrchestration.Application` | 技能选择 |
| `AiSkillToolBuilder.cs` | `AiOrchestration.Application` | 技能工具构建（技能快照经 `AiGovernance.Contracts` 读取） |
| `AiSkillTurnPlanner.cs` | `AiOrchestration.Application` | 技能轮次规划 |
| `AiToolCatalog.cs` | `AiOrchestration.Application` | 工具目录聚合运行时（实现 `AiOrchestration.Contracts` 的只读目录契约） |
| `AiToolDescriptors.cs` | **L0 `Platform.Abstractions.AiTooling`**（`AiToolDescriptor` 等描述符 DTO）；描述符聚合/运行期目录实现在 `AiOrchestration.Application` | 描述符 DTO 被 `AiToolFunction`/`AiToolSourceContext` 引用，属工具 SPI 闭包 |
| `AiToolDisplayNames.cs` | `AiOrchestration.Application` | 工具显示名映射（技术默认名；业务名称可随工具源描述提供） |
| `AiToolProposalState.cs` | **L0 `Platform.Abstractions.AiTooling`** | 提案状态枚举供治理、编排与业务执行器共用，放 L0 避免业务上下文引 `AiGovernance.Contracts` |
| `AiToolService.cs` | `AiOrchestration.Application` | 工具调用入口编排（调用前经授权/预算校验，经 L0 `IGuardedAiFunctionFactory` 包装执行） |
| `AiToolTurnBudget.cs` | `AiOrchestration.Application` | 单轮工具预算（降级重投重置语义保留） |
| `AiTurnToolScope.cs` | **L0 `Platform.Abstractions.AiTooling`** | 单轮可用工具范围（被 `AiToolSourceContext` 签名引用，同属工具 SPI 闭包） |
| `McpClientToolSource.cs` | `AiOrchestration.Application` | 位于 `Tools/` 根；调 L0 MCP 客户端端口与 `AiGovernance.Contracts.IAiMcpServerDirectory`（治理侧只读目录 SPI 留在 `AiGovernance.Contracts`） |
| `GuardedAIFunction.cs` | **L1 `Ai.Tooling`** | **唯一物理位置**，通过 L0 `IGuardedAiFunctionFactory` 暴露 `AIFunction` |
| `IAiToolSource.cs` | **L0 `Platform.Abstractions.AiTooling`** | 跨上下文工具源注册 SPI（`public`），**连同 `AiToolSourceContext`/`AiToolFunction` 及其引用的闭包 DTO（`AiPublishedAgent`/`AiAgentSkillsConfig`/`AiAgentKnowledgeConfig`/`AiRetrievalModes`/`AiAgenticDepths`/`AiSubAgentCallContext`/`IAiSubAgentInvoker`/`AiTurnToolScope`/`AiToolDescriptor`）一并归 L0**，使 Documents/Platform/Workflow/AiKnowledge 注册工具源只需引用 L0，不形成对 AI 上下文的依赖 |

**`Tools/Sources/` 15 文件精确归属（合计 15，无重复；`McpClientToolSource.cs` 在 `Tools/` 根，已列上表）**：

| 文件 | 2.0 归宿（所在上下文的 `Application`） | 依赖路径（不引 L1） |
|---|---|---|
| `BuiltinToolSource.cs` | `AiOrchestration` | 内置编排工具经本上下文运行时与 L0 端口执行 |
| `BusinessToolSource.cs` | `AiOrchestration` | 经 `AiGovernance.Contracts` 查询已登记业务工具/动作配置，通过执行器 SPI 调用 |
| `DocumentToolSource.cs` | `Documents` | 文档功能权限门 → ACL 校验 → 读文档内容，权限不通过统一返回「文档不存在或无权访问」；复用本上下文可见性查询与内容端口（`DocumentVisibilityQuery` 随用例移入 `Documents.Application`） |
| `McpToolSource.cs` | `AiOrchestration` | 经 L0 MCP 端口调外部 MCP 服务；业务工具不对 MCP 反向暴露的过滤规则在对外 MCP 暴露层执行 |
| `MemoryToolSource.cs` | `AiConversation` | 调本上下文 Memory 用例，不跨上下文注入记忆仓储 |
| `RemoteFileToolSource.cs` | `AiKnowledge` | 知识库远程文件导入工具描述与授权薄壳，调 L0 `IRemoteFileParser`（实现在 L1 `DocumentProcessing`） |
| `RetrievalToolSource.cs` | `AiKnowledge` | 调本上下文同步检索用例/端口 |
| `SandboxToolSource.cs` | `AiOrchestration` | 调 L0 `ICodeSandbox`（实现在 L1 `Ai.Tooling`） |
| `SchedulingToolSource.cs` | `Platform` | 配合 `SchedulingAiToolService`（`Platform.Scheduling/Ai` 迁入本上下文）与 4 个调度执行器，授权过滤先于单轮工具数预算 |
| `SkillResourceToolSource.cs` | `AiOrchestration` | 技能资源内容经 `AiGovernance.Contracts` 读取已发布技能快照 |
| `SkillToolSource.cs` | `AiOrchestration` | 技能工具源，经 `AiGovernance.Contracts` 读技能定义，运行时工具构建在本上下文 |
| `SqlQueryToolSource.cs` | `AiGovernance` | 与 DataSource 配置、`AiSqlQueryService`/`AiSqlGuard` 同上下文，只读 SQL 守卫与数据源授权保留 |
| `SubAgentToolSource.cs` | `AiOrchestration` | 子代理调用经本上下文运行器递归执行并受 `AiAutoRunBudget`/`AiToolTurnBudget` 约束 |
| `WebSearchToolSource.cs` | `AiOrchestration` | 调 L0 `IWebSearchProvider`（实现在 L1 `Ai.Providers`） |
| `WorkflowToolSource.cs` | `Workflow` | 工作流业务工具（发起流程/查询任务等）调本上下文用例，对外经 `IAiToolSource` 注册；AI 编排侧如需查询/触发工作流统一走 `Workflow.Contracts` |

> 计数：根 19 + `Sources` 15 = **34 个文件**全部唯一落位（实测 `Tools/*.cs` 19 + `Tools/Sources/*.cs` 15）。**工具 SPI 接口与闭包 DTO 不在这 34 个文件中**（它们是 1.0 `Api.Contracts/Ai` 的漂移类型），统一落 L0 `Platform.Abstractions.AiTooling`。L2 消费工具执行防护通过 L0 `IGuardedAiFunctionFactory`、沙箱通过 L0 `ICodeSandbox`、网页搜索通过 L0 `IWebSearchProvider`、远程解析通过 L0 `IRemoteFileParser`、MCP 通过 L0 技术端口，各业务上下文 `Application` 无需引用 L1 项目，业务工具源也不需要引用任何 AI 上下文 `Contracts`。

### 5.3 模块与宿主剩余映射

| 1.0 单元 | 2.0 归宿 | 处理方式 |
|---|---|---|
| `modules/AiOrchestration`（`Api`/`Core`/`Jobs` 共 81） | `AiOrchestration` 的 `Domain`/`Contracts`/`Application`/`Infrastructure`/`Api`/`Jobs` | `git mv` 保历史；Controller 移 `AiOrchestration.Api`；Query 拆 Handler 到 `Application` + `Reader` 到 `Infrastructure`；跨上下文契约入 `Contracts`；业务定时任务入 `Jobs` |
| `modules/AIKnowledge`（`Api`/`Core`/`Jobs` 共 174） | `AiKnowledge` 五/六项目 + 向量存储客户端后端到 L1 `Ai.Providers` | 同上；`AiKnowledge` 检索/索引同步查询能力若供 AI 对话/编排同步调用，在 `AiKnowledge.Contracts` 暴露 `Query` record，Handler 在 `AiKnowledge.Application` |
| `Ai` 相关后台任务与 Worker 接线 | `AiGovernance`/`AiKnowledge`/`AiOrchestration` 各自 `Jobs`（若有）或 Worker 切片执行器注册 | 遵守 `EventOwnership`：消息与 Handler 在 `Application`，`Jobs` 只放 `[JobExecutor]` 触发壳 |
| 四个 AI 上下文种子（菜单/权限/字典等） | 各上下文 `Infrastructure/Seeding` 实现 `IInstallSeedContributor` | AI 菜单 `I18nKey` 与前端语言包同步（`MenuI18nSeedArchitectureTests`），AI 权限码由权限目录扫描并保持 `permissions.baseline.json` 一致 |
| AI 控制器（宿主 `hosts/MudAdmin.Api/Controllers` 中 AI 相关） | 按归属迁 `AiGovernance.Api`/`AiConversation.Api`/`AiOrchestration.Api`/`AiKnowledge.Api` | 路由/权限码/OpenAPI 分组不变；SSE 对话流式接口访问令牌继续走 `Authorization` 头（不进 URL） |

## 六、上下文协作（同步消息 + 集成事件，入 Outbox/Inbox）

| 发布方（`*.Contracts` 定义处） | 事件 / 契约消息 | 消费方与用途 |
|---|---|---|
| `AiGovernance.Contracts` | `AgentPublishedIntegrationEvent` / `SkillVersionPublishedIntegrationEvent` / `ModelChangedIntegrationEvent` | `AiConversation`、`AiOrchestration`（清运行时缓存/重载 Agent 快照，只读缓存失效走幂等消费） |
| `AiGovernance.Contracts` | `QuotaPolicyChangedIntegrationEvent` | `AiConversation` 立即刷新会话内额度快照（配合 `IAtomicScript` 配额版本键失效） |
| `AiGovernance.Contracts` | `QuotaExceededIntegrationEvent`（配额拒绝时异步审计/告警）+ 同步 `ReserveAiQuotaCommand` / `RecordAiUsageCommand` | 同步额度预扣由对话/编排 Handler 直接发 `ISender` 拿结果；异步告警发通知消费者（Platform） |
| `AiOrchestration.Contracts` | `AgentRunCompletedIntegrationEvent` / `AgentRunFailedIntegrationEvent` | 通知（Platform 消费发通知）、审计；`AiConversation` 若需展示运行结果可订阅，方向保持单向（`AiConversation.Contracts` 不被编排引用） |
| `AiKnowledge.Contracts` | `IndexCompletedIntegrationEvent`；跨上下文发起索引用同步/排队命令 `RequestIndexCommand`（事件仅用于完成事实通知） | 知识库文档状态更新（AiKnowledge 内部）、调用方只读状态缓存 |
| `AiConversation.Contracts` | `FeedbackRecordedIntegrationEvent` | `AiGovernance` 或运营统计消费（反馈记录本体在 AiConversation，治理侧读统计经 `AiConversation.Contracts` 查询或事件落统计表） |
| `Workflow.Contracts` | `TaskCompletedIntegrationEvent` | `AiOrchestration`（审批节点恢复执行，Inbox 幂等防重） |

> 表中的同步 `Query`/`Command` 与集成事件一律按「谁处理/谁发布，契约就在谁的 `Contracts`」定义；消费者引用发布者 `Contracts`，不在 Contracts 之间引入反向边。

## 七、运行时 / 部署切片（与 ADR-0000 §五 一致）

- **常驻核心 `Core`**：`Identity` + `Platform` + `AiGovernance` 在所有运行宿主装配（`AiGovernance` 提供配额/用量/工具授权同步命令 Handler，被 `AiConversation`/`AiOrchestration`/`AiKnowledge` 调用）。
- **Api 宿主**：装配全部 8 个上下文（`Core` + `Workflow` + `Documents` + `AiConversation` + `AiOrchestration` + `AiKnowledge` 的 `Application/Infrastructure` 与各自 `.Api`；`Ai.Providers`/`Ai.Tooling`/`Http.Outbound` 等），`Outbox:Relay:Mode=Primary`。
  - 默认**不引** `DocumentProcessing.Ocr` 与 OCR 模型包，不注册 `AiAgentRunExecutor` 后台循环、不启动批量向量索引 Worker（这些组件只在 Worker/AiWorker 切片注册）；对话中需要文档解析时经 L0 `IDocumentTextExtractor`/`IRemoteFileParser` 或异步任务。
  - Api 宿主若通过 `ISender` 调用 `AiKnowledge` 同步检索或 `AiOrchestration` 调试运行，源上下文与提供方（含 `Workflow` 审批）均已在宿主引用与 `MediatorAssemblyMarkers` 中（闭合，见 ADR-0000 §五规则2）。
- **AiWorker 宿主**：装配 `Core` + `Workflow` + `AiOrchestration` + `AiKnowledge`（`Application/Infrastructure/Jobs`；`AiConversation` 仅当声明对话后台任务切片时加入）；按配置装配 `DocumentProcessing` 与 `DocumentProcessing.Ocr`、`Ai.Providers`、`Ai.Tooling`、`Http.Outbound`、`Persistence.FreeSql`；`Workflow` 必须在内是因为 `AiOrchestration` 的审批节点发送 `Workflow.Contracts.StartProcessCommand`（否则 `ValidateOnBuild`/运行期找不到 Handler）。
- **JobWorker / Worker**：`JobWorker` 只装 `Core` + `SchedulingSlices:Job` 切片上下文；`Worker` 为 JobWorker 切片与 AiWorker 集合的并集，各调度器 `JobFactory`/Mediator 解析作用域按 `SchedulingSlices` 配置隔离；两执行宿主默认 `Outbox:Relay:Mode=Disabled`（可配 `Failover` 接管）。

## 八、Phase 2.x AI 专项七步（由内向外、每步真实可运行）

1. **L0 AI 技术端口与工具 SPI 定稿 + L1 `Ai.Providers`/`Ai.Tooling`/`Http.Outbound` 建立**：先把 `IAiModelRegistry`/`IVectorStore`/`IEmbeddingProvider`/`ITokenCounter`/`IAiReplyJsonExtractor`/`ICodeSandbox`/`IGuardedAiFunctionFactory`/`IWebSearchProvider`/`IMcpProbePort`/MCP 客户端端口与**工具 SPI 闭包（`IAiToolSource`/`IAiToolActionExecutor`/描述符/快照 DTO）**立到 L0（参数全技术 DTO，工具 SPI 在 `Platform.Abstractions.AiTooling`）；迁移 `Models`/`Information`/`McpServerProbe` 与统一向量库客户端实现到 `Ai.Providers`；迁移 Token 计数/JSON 提取/沙箱/`GuardedAIFunction`/`DistributedEmbeddingCache` 到 `Ai.Tooling`；新建 `Http.Outbound` 并把各业务出站迁至 `IOutboundHttpClient`。同步迁移 `DocumentProcessing` 与 `DocumentProcessing.Ocr` 拆分。此步 1.0 宿主可继续编译（旧适配类桥接 L0 端口），跑 Component 测试与 Api 发布产物无 OCR 检查。
2. **拆 `AiGovernance` 上下文**（治理 CRUD + 配额内核 + 工具提案状态机）：迁实体/映射/配额 3 文件/治理 48 文件/配额与工具授权用例/`AiUsageRecorder`/`SqlQueryToolSource` 链；建立 `AiGovernance.Contracts`（仅治理侧消息/事件/`IAiToolGrantProvider`/`IAiMcpServerDirectory` 等，不含工具 SPI 闭包）；接入对应真实宿主切片跑 `ValidateOnBuild` 与 Component 测试，保留 `ConfirmAiToolActionCommand` CAS 并发测试。
3. **拆 `AiKnowledge` 上下文**：`modules/AIKnowledge` 按四层+Contracts 迁移，向量客户端已并入 `Ai.Providers` 后改为经 L0 `IVectorStore` 调用；`Retrieval` 检索增强与 `RetrievalToolSource`/`RemoteFileToolSource` 落入（工具 SPI 来自 L0，不引 `AiGovernance.Contracts`）；接入 Api（知识库管理/检索）与 AiWorker（索引）宿主切片跑 Component 测试。
4. **拆 `AiConversation` 上下文**：迁 5 实体（含 `UserPreference`）、Session/Memory/Feedback/Preference 用例、`Chat/Memory/Recommendation/Governance` 运行时与 `AiRuntimeInfoProvider`；接入 Api SSE 对话跑流式黄金报文与配额试算/实扣同源测试。
5. **拆 `AiOrchestration` 上下文**：`modules/AiOrchestration`（81）+ `AgentRun` 实体 + `Automation`（4）+ `AiAgentRunExecutor` + `Orchestration` 运行时 + `Tools` 归属编排的文件（含 MCP/技能/工具目录运行时）迁入，聚合 L0 工具 SPI 形成完整工具目录与轮次预算运行时；`AiAgentRunExecutor` 只在 Worker/AiWorker 切片注册运行，跑 Eval/Replay/编排节点 Component 测试；同步在 Worker/AiWorker 引用中补 `Workflow` 以满足 `StartProcessCommand` 闭包。
6. **工具源与提案执行器跨上下文收口 + Contracts DAG 校验**：完成 Documents（`DocumentToolSource`/`AiDocumentToolService` 业务部分/`DocumentToolActionExecutor`）、Platform（调度 AI 工具与 4 执行器）、Workflow（`WorkflowToolSource` 与工作流执行器及 `MudAdmin.AI/Workflow`）的业务工具落位（均实现 L0 工具 SPI 并 `TryAddEnumerable` 注册，零引用 AI 上下文 Contracts）；核对 `AiToolService`/`AiBusinessToolService` 经 SPI 聚合；跑 `ContextDependencyGraphArchitectureTests`、`AiToolingSpiArchitectureTests` 与 Mediator `options.Assemblies` 宿主矩阵核对。
7. **宿主部署矩阵、AI 门禁与全量回归收口**：按 ADR-0000 §五 与本文 §七 定稿四个运行宿主的上下文/L1 装配矩阵与 `HostClosureArchitectureTests`；完成 `AiChatArchitectureTests`（依赖预算重基线）、`AiAssetOptionalPortNullArchitectureTests`（零可空端口参数）、`AiOrchestrationArchitectureTests`、`SingleImplementationArchitectureTests` 改写；跑 `gate.ps1` Fast（含离线 Component）、AI 相关 ContractTests 黄金报文验证。每步必须通过该步涉及真实宿主的 `ValidateOnBuild` + 对应 `Category=Component` 测试。

## 九、关联

- [ADR-0000](./0000-system-architecture-overview.md)（总览矩阵与归属映射）、[ADR-0001](./0001-modular-monolith-context-layering.md)（分层模板）、[ADR-0002](./0002-cqrs-layering-and-transaction.md)（CQRS 与补偿）、[ADR-0003](./0003-contract-ownership-and-building-blocks.md)（Contracts DAG）、[ADR-0004](./0004-persistence-freesql-isolation.md)（读端口与 FreeSql 隔离）、[ADR-0006](./0006-cross-cutting-and-platform-adapters.md)（L1 适配器与 OCR 隔离）、[ADR-0005](./0005-architecture-gates-rewrite.md)（测试方案）。
