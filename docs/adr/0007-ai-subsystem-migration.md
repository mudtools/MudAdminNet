# ADR-0007：AI 组件迁移方案（AI 子系统上下文与共享适配器划分）

- 状态：Accepted（评审修订版）
- 日期：2026-12-24
- 修订：2026-12-24（按架构评审结论统一修订：实体归属去重、Tools 34 文件与 Usage 5 文件精确分流、向量客户端统一、调度工具归 Platform、Contracts DAG 无环）
- 定位：本文是 ADR-0000 总览中「AI 相关组件」的专门细化。AI 是 1.0 最大、最复杂的子系统，横跨 8 处程序集、约 600+ 文件，`MudAdmin.AI` 是"运行时 + 应用编排 + Provider"混合体而非单一适配器。本文给出精确到目录和文件的归属表。

## 一、1.0 AI 全景盘点（实测）

| 单元 | 文件数（约） | 分层属性 | 职责与混杂点 |
|---|---|---|---|
| `Domain/AI` | 26 实体文件 | 领域模型 | 治理资产（Agent 及版本/引用、Model、Prompt 及版本、Skill 及版本/事件、McpServer、ProviderModelPreset、DataSource、ToolAction、ToolGrant、QuotaPolicy/Assignment、Usage）+ 会话/偏好（ChatSession/Turn/Compaction、AgentMemory、**UserPreference**）+ 自动运行 `AgentRun`（`SysAiAgentRun.cs` 实现 `IAggregateRoot`） |
| `Application/Ai` | 60 | 应用层 | 会话/记忆/反馈/偏好、配额（Policy/Assignment/Query/Trial）、工具授权/动作提案（`AiToolActionCommands.cs`）、用量查询、自动化 `Automation`（4 文件含 `AiAgentRun` 命令）+ `Ports/`（约 40 接口及 `AiChatContextSpec`/`AiChatHistoryRow`/`AiCompactionPolicy` 记录）+ `AiToolAction` 执行器（`DocumentToolActionExecutor`、`SchedulingToolActionExecutors.cs` 4 个执行器等） |
| `Application/System/{AiGovernance,AiSkills,AiAsset,AiAgentPublish}` | 48 | 应用层 | AI 资产治理：Agent 发布校验（含 `internal` 规则类如 `OrchestrationPublishRule`）、技能包 ZIP 校验/发布（`SkillFrontmatterParser` 等 `internal` 类）、资产归一化、能力解析 |
| `Api.Contracts/Ai` | 62 | 契约 | AI DTO / 契约 / 部分端口签名（混有 `SysAiMcpServerProbeVo` 等业务 VO 被底层技术探针反向引用的问题） |
| `framework/MudAdmin.AI` | 113 | **运行时 + 应用实现（引用 Application/Domain）** | 根目录 4 文件；`Chat`（29）、`Memory`（4）、`Recommendation`（1）、`Governance`（2，PromptSlot 缓存）、`Quota`（3）、`Orchestration`（5）、`Automation`（1）、`Scheduling`（1）、`Runtime`（`AiRuntimeInfoProvider`、`AiMcpDirectoryLookup` 等）、`Retrieval`（改写/浓缩/增强/区域描述）、`Usage`（5）、`Models`、`Information`、`Sandbox`、`Serialization`、`Caching`、`Tools`（根 18 文件 + `Sources/` 16 文件 = **34 文件**）、`Workflow`、`GlobalUsings.cs` |
| `modules/AiOrchestration` | 81 | 模块三件套（Api/Core/Jobs） | AI 声明式 DSL 引擎：DSL 编译、节点 Handler（Llm/Agent/Code/Condition/Loop/Retrieval/Tool/**Approval**/**UserFillUp**/Switch/Categorize/Scored 等）、Eval、Replay、Checkpoint、AgentTemplate、表达式、画布 |
| `modules/AIKnowledge` | 174 | 模块三件套（Api/Core/Jobs） | 知识库 Base/Document 聚合、Indexing/Stages、Retrieval/Stages、Chunking、VectorSync、AccessControl、Stores/**VectorStores**（Qdrant/PgVector/BuiltIn 客户端与接口）/Search/MemoryStores |
| `Platform.Scheduling/Ai`（3）与相关执行器 | 3+ | 横切中夹带业务工具 | `SchedulingAiToolService`、`SchedulingToolSource`（在 `Tools/Sources`）与 4 个 `Scheduling*ActionExecutor` |

**外部依赖**：`OpenAI` 2.15、`Microsoft.Extensions.AI`（MAF；`AIFunction` 等纯抽象在 `Microsoft.Extensions.AI.Abstractions` 包）、Qdrant（HTTP/Npgsql 等向量后端客户端）、OCR 在 `MudAdmin.Documents`（`Sdcb.SimdPaddleOCR`）。

## 二、决策：4 个 AI 上下文 + 3 个 AI 相关 L1 适配器（并复用 DocumentProcessing）

### 2.1 四个 AI 限界上下文（L2，项目模板同 ADR-0001：5 个基础项目 + 按需 `Jobs`）

| 上下文 | 核心职责 | 归属聚合 / 实体（`Domain`） | 应用与运行时来源（1.0） |
|---|---|---|---|
| **`AiGovernance`**（AI 治理资产与配额内核） | 后台治理 Agent/模型/Prompt/技能/MCP/数据源；工具授权与工具动作提案状态机（`ConfirmAiToolActionCommand`/`CancelAiToolActionCommand`）；配额策略/分配、**统一配额解析 `AiQuotaResolver` 与 Redis Lua 原子预扣 `AiQuotaReserver`**、额度试算；AI 用量记录 | `Agent`/`AgentVersion`/`AgentSkillRef`/`AgentKnowledgeRef`/`AgentSubAgentRef`（引用子表随 Agent 聚合）、`Model`、`Prompt`/`PromptVersion`、`Skill`/`SkillVersion`/`SkillEvent`、`McpServer`、`ProviderModelPreset`、`DataSource`、`ToolAction`、`ToolGrant`、`QuotaPolicy`、`QuotaAssignment`、`Usage`（`SysAiUsage`） | `Domain/AI` 上述实体 + `Application/Ai` 治理/配额/工具授权/工具动作提案/用量查询用例 + `Application/System/{AiGovernance,AiSkills,AiAsset,AiAgentPublish}`（48）+ `MudAdmin.AI/Quota`（3 文件）+ `Usage/AiUsageRecorder.cs` + `SqlQueryToolSource`/`AiSqlQueryService`/`AiSqlGuard`/`AiDataSourceRepository` 数据源工具链 |
| **`AiConversation`**（AI 对话与记忆） | 会话/轮次/上下文压缩、记忆检索与同步、反馈、推荐、**用户 AI 偏好**、对话上下文预算与用量估算、对话运行时入口信息 | `ChatSession`（`SysAiChatSession`）、`ChatTurn`、`ChatCompaction`、`AgentMemory`、**`UserPreference`（`SysAiUserPreference`，只归这里，从 AiGovernance 清单移除）** | 上述 5 实体 + `Application/Ai`（Session/Memory/Feedback/Preference 命令查询）+ `MudAdmin.AI/{Chat(29),Memory(4),Recommendation(1),Governance(2)}` + `Runtime/AiRuntimeInfoProvider.cs` + `Usage` 中上下文用量 2 文件（`AiContextBreakdownCalculator.cs`/`AiContextUsageProvider.cs`，用量 DTO 复用 `AiGovernance.Contracts` 的 `AiResponseUsage`）+ `MemoryToolSource` 与 `Memory/AiMemoryToolService.cs` + `Ports/` 的 `AiChatContextSpec`/`AiChatHistoryRow`/`AiCompactionPolicy` 内部记录 |
| **`AiOrchestration`**（AI 编排与自动运行、工具运行时） | 声明式 DSL 编译与节点执行、Eval、Replay、Checkpoint、AgentTemplate、表达式、画布；**自动运行 `AgentRun` 与后台执行器**；工具目录聚合、工具轮次预算、技能运行时工具装配、MCP 工具调用、子代理调用 | `modules/AiOrchestration` 自有实体（`SysAiWorkflowRun`/`SysAiWorkflowCheckpoint`/`SysAiAgentTemplate`/Eval 系列等）+ **`AgentRun`（`SysAiAgentRun`）**（从初稿 AiConversation 清单移入这里，与 `Automation` 用例和执行器同上下文，消除跨上下文聚合归属） | `modules/AiOrchestration`（81）+ `Application/Ai/Automation`（4 文件含 `AiAgentRun` 命令）+ `MudAdmin.AI/{Orchestration(5),Automation(1)}`（`AiAgentRunExecutor`）+ `Tools/` 中工具目录与运行时文件（明细见 §四表，**不含 `GuardedAIFunction`、不含各业务上下文自有 ToolSource**）+ `Runtime/AiMcpDirectoryLookup.cs` 与 `McpClientToolSource` |
| **`AiKnowledge`**（知识库） | 知识库、文档分块、索引流水线、同步检索查询、向量同步、ACL 权限、检索增强 | 模块 `Base`/`Document` 聚合等（`AiKnowledgeBase`/`AiKnowledgeDocument`） | `modules/AIKnowledge`（174，**其中纯向量存储客户端后端剥离到 L1 `Ai.Providers`**）+ `MudAdmin.AI/Retrieval` 检索增强应用逻辑 + `RetrievalToolSource` + `RemoteFileToolSource`（远程文件导入知识库工具，调 L0 `IRemoteFileParser`） |

> `Domain/AI` 26 个文件 100% 核销规则：上表已点名覆盖 16 个治理/用量实体 + 3 个 `Agent*Ref` 引用子表 + 5 个会话/偏好实体 + `AgentRun`（已超 25，因个别实体版本/快照类归并列举）；迁移 PR 必须附 `Domain/AI` 目录文件名到上表四行的逐文件核对清单，兜底规则：**Agent 聚合的引用/版本子表归 `AiGovernance`，会话/偏好归 `AiConversation`，运行记录归 `AiOrchestration`**，绝不留无主文件。

### 2.2 AI 相关共享适配器（L1）及 L0 端口（L2 永不 ProjectReference L1）

| L1 适配器 | 职责（严格边界） | 来源（1.0） | L0 端口（在 `MudAdmin.Platform.Abstractions`） |
|---|---|---|---|
| **`Ai.Providers`** | 模型客户端（OpenAI Chat/Embedding/Rerank，可扩 Anthropic/本地）、模型注册表与探针、向量库客户端后端（Qdrant/PgVector/BuiltIn 统一一套 `IVectorStore` 实现，支持 AiKnowledge 知识向量与 AiConversation 记忆向量契约）、MCP 协议客户端与传输连接工厂、MCP 探针、Web 搜索实现 | `MudAdmin.AI/Models` + `Information` + `McpServerProbe.cs` + MCP 客户端连接工厂 + `AIKnowledge` 模块 `VectorStores` 中的后端客户端实现（索引集合/知识库同步编排仍留在 `AiKnowledge.Application` 调 `IVectorStore` 完成） | `IAiModelRegistry`（返回纯模型连接/能力技术 DTO）、`IChatModelClient`/`IEmbeddingProvider`/重排技术端口、`IVectorStore`、`IMcpProbePort`（参数只用原始传输/URL/headers/超时，返回 L0 技术探针 DTO）、`IWebSearchProvider`。**移除** Embedding 缓存与 `Runtime(McpDirectory)` |
| **`Ai.Tooling`** | Token 计数、AI JSON 回复提取、本地代码沙箱、`GuardedAIFunction`（超时/错误信封/单条截断/指标防护）工厂、分布式 Embedding 缓存 | `Usage/AiTokenCounter.cs`（仅此文件）、`Serialization/AiJsonReplyExtractor.cs`、`Sandbox/LocalCodeExecutionSandbox.cs`、`Tools/GuardedAIFunction.cs`（仅此一处，不从编排上下文再定义）、`Caching/DistributedEmbeddingCache.cs`（`Usage` 其余文件不在此） | `ITokenCounter`、`IAiReplyJsonExtractor`、`ICodeSandbox`、`IGuardedAiFunctionFactory`（返回 `Microsoft.Extensions.AI.AIFunction`，L2 仅引用 `Microsoft.Extensions.AI.Abstractions` 抽象包）。`DistributedEmbeddingCache` 在 L1 内部注入 L0 `ICache`（由 `Caching.Redis` 实现，L3 注入） |
| **`DocumentProcessing` + `DocumentProcessing.Ocr`**（详见 ADR-0006） | 文档解析/OCR/版面/PDF/Excel/远程文件解析纯技术能力 | `MudAdmin.Documents` 技术部分；`MudAdmin.AI/Tools/AiRemoteFileParser.cs` 的纯远程抓取解析适配（内部走 `OutboundPolicyGuard`）；`PdfPageVisionTranscriber`/`KnowledgeVisionTranscriber`/`DocumentRegionDescriber` 中**纯视觉/OCR 模型调用与图像处理技术实现**可放 `DocumentProcessing`（通过 L0 模型客户端端口调 AI 模型，不引用任何 L2 上下文类型） | `IDocumentTextExtractor`/`IDocumentOcrEngine`/`IDocumentLayoutAnalyzer`/`IPdfGenerator`/`IRemoteFileParser` 等。业务提示词组装、知识库区域描述业务规则与 ACL 留在对应上下文 `Application` |

### 2.3 `MudAdmin.AI` 根目录 4 文件与 `Usage/` 5 文件精确拆分

**根目录 4 文件（含 GlobalUsings 共 4 个根级文件）**：
- `AiServiceCollectionExtensions.cs`（巨型 `AddMudAdminAi`）→ **拆解消亡**：拆成 L1 `AddAiProviders()`、`AddAiTooling()` 与四个 AI 上下文各自的 `Add{Context}Application()` / `Add{Context}Infrastructure()`，由 L3 按宿主矩阵组合，禁止保留一个跨全部 AI 上下文的统一注册大方法。
- `McpServerProbe.cs` → L1 `Ai.Providers`（实现 L0 `IMcpProbePort`）。
- `QuestionTextPatterns.cs` → 纯文本正则模式常量放 **L0 `Platform.Abstractions`**（如 `AiTextPatternConstants` 或同名静态类），供 `AiKnowledge` 分块与 `AiConversation` 推荐直接引用（L2 不需要为了用常量去引 L1 `Ai.Tooling`）。
- `GlobalUsings.cs` → **删除不迁移**：各新程序集显式写所需 `using`（1.0 `Application/GlobalUsings.cs` 把 `Domain.AI` 等全局注入所有文件的做法随之废止，避免隐式跨层引用死灰复燃）。

**`Usage/` 5 文件逐一落位（禁止整文件夹进 L1）**：
1. `AiTokenCounter.cs` → L1 `Ai.Tooling`（实现 L0 `ITokenCounter`）。
2. `AiUsageRecorder.cs` → `AiGovernance.Application`（封装为 `RecordAiUsageCommand` Handler，建议实现 `INonTransactionalCommand` 走尽力而为独立记录并登记白名单，或在本上下文短事务落 `IAiUsageStore`；跨上下文用量上报契约 `RecordAiUsageCommand` 放 `AiGovernance.Contracts`，用 `IUnitOfWork` 外部调用方不得因用量失败导致主业务回滚的语义由尽力而为策略保证）。实现持久化 `IAiUsageStore` 放 `AiGovernance.Infrastructure`。
3. `AiContextBreakdownCalculator.cs` → `AiConversation.Application`（上下文预算/构成估算）。
4. `AiContextUsageProvider.cs` → `AiConversation.Application`（会话上下文用量估算，依赖会话存储与模型窗口）。
5. `AiResponseUsage.cs` → `AiGovernance.Contracts`（纯用量 DTO，供对话轮次、编排运行与用量记录多处复用，全局只定义一份；`AiConversation` 引用 `AiGovernance.Contracts` 直接使用，不在 Application 重复定义同名 record）。

## 三、关键裁决（依赖方向、端口、工具与事务）

**A. 上下文 Contracts 依赖 DAG（与 ADR-0003 §1 完全一致）**
- `AiGovernance.Contracts` 不引用其他上下文 `Contracts`：放跨上下文 AI 基础 SPI 与共享契约，包括 `IAiToolSource`（工具源 SPI，参数为原始 `ToolSourceContext` 技术/通用 DTO）、`IAiToolActionExecutor`（提案动作执行器 SPI）、`IAiToolGrantProvider`（工具授权查询）、`IAiAgentRuntimeReader`（已发布 Agent 运行时只读信息）、`IAiMcpServerDirectory`（MCP 服务连接配置只读接口，返回纯配置 DTO 而非实体）、`RecordAiUsageCommand`、配额预留/试算/解析跨上下文命令（`ReserveAiQuotaCommand` 等）、`AiToolProposalState` 状态枚举。
- `AiKnowledge.Contracts` → 仅可引 `AiGovernance.Contracts`：放 `SearchKnowledgeQuery` 等检索查询契约。
- `AiOrchestration.Contracts` → 可引 `AiGovernance.Contracts`、`AiKnowledge.Contracts`：放 `IAiToolInvoker`（工具调用入口）、`IAiToolCatalog` 只读目录查询契约（若跨上下文调用工具则定义在此，供对话工具循环用）、编排运行状态查询契约。
- `AiConversation.Contracts` → 可引 `AiGovernance.Contracts`、`AiOrchestration.Contracts`、`AiKnowledge.Contracts`（单向，其余三者绝不反向引用 `AiConversation.Contracts`）。
- 跨上下文同步调用一律在调用方 `Application` 发对方 `Contracts` 的 `ICommand`/`IQuery`（或注入上述 `Contracts` SPI），宿主 `options.Assemblies` 含提供方 `Application` 标记。读操作自动加入当前 Scoped `IFreeSql` 事务，不开新连接。

**B. 工具提案状态机（AiGovernance）与外部执行器（各业务上下文）解耦**
- `ConfirmAiToolActionCommand` / `CancelAiToolActionCommand` record 放 `AiGovernance.Contracts`（供外部确认 API 或跨上下文调用），`ConfirmAiToolActionCommandHandler` 在 `AiGovernance.Application`：保持 1.0 `AiToolActionCommands.cs` L15、L49-66 的**非事务 CAS 语义**（`INonTransactionalCommand` 白名单登记 + `TryConfirmAsync` + 外部执行器 + 失败 `RevertToPendingAsync`）。
- `ConfirmAiToolActionCommandHandler` 注入 `IEnumerable<IAiToolActionExecutor>`，按提案 `ToolKey` 在字典中精确匹配（匹配 0 个时返回 1.0 Handler L41-42 既有"该提案类型的执行器未启用"可读错误分支，绝不用可空字段 `= null` 猜实现）。
- 各执行器唯一归属：
  - `DocumentToolActionExecutor`（`propose_document`）→ **`Documents.Application`**，直接非空构造注入本上下文文档草稿写入端口（**删除初稿 `IDocumentDraftWriter? writer = null` 可空参数**），复用文档 ACL 与用例。
  - `Scheduling*ActionExecutor` 4 个（`SchedulingToolActionExecutors.cs`）→ **`Platform.Application`**。
  - 工作流类提案执行器（业务工作流提案）→ **`Workflow.Application`**（直接调本上下文发起流程用例）。

**C. AiOrchestration 与 BPMN Workflow 独立但经契约集成（无环）**
- 两者不合并：`Workflow` 是人工审批流程引擎；`AiOrchestration` 的 `ApprovalNodeHandler`/`UserFillUpNodeHandler`（在 `modules/AiOrchestration` 迁移来的编排代码中）需要发起审批并立即拿流程实例 ID 时，注入 `ISender` 发送 **`Workflow.Contracts` 的 `StartProcessCommand`**（同步返回实例 ID）；审批节点完成回调由 `AiOrchestration` 订阅 **`Workflow.Contracts` 的 `TaskCompletedIntegrationEvent`**（事件入 Outbox，经 Inbox 幂等消费）。
- `Workflow` 只发布自己的契约事件，**不引用 `AiOrchestration.Contracts`**；`MudAdmin.AI/Workflow`（AI 表单 schema/工作流业务工具）随业务语义归 `Workflow.Application`。

**D. 配额解析核心唯一、试算与实扣同源**
- `MudAdmin.AI/Quota/`（`AiQuotaResolver`、`AiQuotaReserver`、`AiQuotaInvalidationService`）全部放 `AiGovernance.Application`（解析/预留编排逻辑，预扣通过 L0 `IAtomicScript` Lua 端口与 `ICache` 完成，Redis 实现在 L1 `Caching.Redis` 由 L3 注入）。
- **硬规则**：额度试算 `AiQuotaTrialQuery` 与实扣 `AiQuotaReserver` **必须调用同一个 `AiQuotaResolver` 入口解析配额上限与维度**，禁止试算一套逻辑、实扣另一套逻辑（由 ADR-0005 §4.7 单测保证）。
- 配额策略变更发布 `QuotaPolicyChangedIntegrationEvent`（`AiGovernance.Contracts`），`AiConversation` 等订阅后立即刷新会话内额度快照，不得只等后台定时任务或长 TTL 过期。

**E. 跨程序集可见性与 `internal` 审计**
- `Application/System/Ai*` 与 `MudAdmin.AI` 中大量 `internal` 类（如 `OrchestrationPublishRule`、`SkillFrontmatterParser` 等）：拆成多项目后，跨项目调用无法编译。迁移规则：①只被一个程序集使用的 `internal` 类随其调用方移入该程序集并保持 `internal`；②确需被同上下文另一层（如 Infrastructure 实现 Application 的 `internal` 接口）使用的，把接口与实现放在同一程序集，或将必须跨层/跨上下文的契约提升为 `public` 放进 `Contracts`（跨上下文）或 `Application` 公共端口（上下文内，但外部上下文因只引用 `Contracts` 依然无法访问它）。**禁止用 `InternalsVisibleTo` 连接不同上下文程序集**；测试可见性仅 `InternalsVisibleTo` 本上下文 `Tests` 程序集。

## 四、迁移映射表（1.0 → 2.0，逐目录/逐文件无遗漏）

### 4.1 `Domain/AI`、`Application/*` 与契约

| 1.0 单元 | 2.0 归宿 | 说明 |
|---|---|---|
| `Domain/AI` 治理实体 + 3 个 `Agent*Ref` 引用子表 | `AiGovernance.Domain` | 含 `Agent`/`AgentVersion`/`Model`/`Prompt`/`PromptVersion`/`Skill`/`SkillVersion`/`SkillEvent`/`McpServer`/`ProviderModelPreset`/`DataSource`/`ToolAction`/`ToolGrant`/`QuotaPolicy`/`QuotaAssignment`/`Usage` |
| `Domain/AI` 会话/记忆/偏好实体 | `AiConversation.Domain` | `ChatSession`/`ChatTurn`/`ChatCompaction`/`AgentMemory`/`UserPreference` |
| `Domain/AI` `AgentRun`（`SysAiAgentRun`） | `AiOrchestration.Domain` | 与 `Automation` 用例和 `AiAgentRunExecutor` 同上下文 |
| `Application/Ai` 治理/模型/Prompt/技能/MCP 配置相关命令查询（及治理资产在 `Application/System/Ai*` 中的部分） | `AiGovernance.Application` | 用例纵向切片 `Features/{UseCase}` |
| `Application/Ai` 配额文件（`AiQuotaAssignmentCommands`、`AiQuotaPolicyCommands`、`AiQuotaPolicyQueries`、`AiQuotaQueries`、`AiQuotaTrialQuery`） | `AiGovernance.Application` | 试算复用 `AiQuotaResolver` |
| `Application/Ai` `AiToolActionCommands`（提案确认/取消）、`AiToolCommands`/`AiToolQueries` 中工具授权与动作配置部分、`AiUsageQueries`/`AiUsageWindows` | `AiGovernance.Application` | **工具授权与提案配置归 AiGovernance**；跨上下文被调用的消息 record 放 `AiGovernance.Contracts` |
| `Application/Ai`（Session/Memory/Feedback/Preference） | `AiConversation.Application` | 偏好命令 `AiPreferenceCommands` 与 `UserPreference` 实体同上下文 |
| `Application/Ai/Automation`（4 文件含 `AiAgentRun` 命令查询） | `AiOrchestration.Application`（跨上下文需用的消息 record 入 `AiOrchestration.Contracts`） | 修正初稿把 Automation 留在 Application 表外或混入 AiConversation 的归属 |
| `Application/Ai/Ports`（约 40 接口）与 `AiChatContextSpec`/`AiChatHistoryRow`/`AiCompactionPolicy` | 按三规则分流：①纯技术模型/向量/文件解析端口已在 L0（如 `IAiModelRegistry` 用 L0 `IAiModelRegistry`，不重复定义）；②跨上下文被其他上下文调用的 SPI → 提供方 `.Contracts`（`IAiToolActionExecutor`/`IAiToolSource`/`IAiToolGrantProvider` 入 `AiGovernance.Contracts` 等，全部 `public`）；③仅本上下文使用的内部端口 → 该上下文 `Application/Ports`（如 `IAiChatSessionStore`→AiConversation、`IAiUsageStore`→AiGovernance） | 三个 `Ai*` 记录文件归 `AiConversation.Application` 内部模型；上下文内部端口签名不得含其他上下文实体 |
| `Application/Ai` 中 `AiDataSourceRepository` 接口、`AiSqlQueryService`、`AiSqlGuard` | 接口在 `AiGovernance.Application`，FreeSql/数据源连接实现（`AiDataSourceRepository` 实现与只读数据源查询执行）在 **`AiGovernance.Infrastructure`**（DataSource 实体已属 AiGovernance；`AiSqlGuard` 只读 SQL 守卫随服务放 `AiGovernance.Application` 或 `.Infrastructure` 纯函数） | 对外部/业务数据源只读查询工具链闭环在 AiGovernance；`SqlQueryToolSource` 也归 AiGovernance，不再需要暴露给 AiOrchestration 实现 |
| `Application/System/{AiGovernance,AiSkills,AiAsset,AiAgentPublish}`（48） | `AiGovernance.Application` | 技能包/Agent 发布规则跨程序集 internal 问题按 §三-E 处理 |
| `Api.Contracts/Ai`（62） | 本地 API DTO → 所属用例 `Features/{UseCase}`；跨上下文消息/事件/SPI → 提供方 `.Contracts`；`SysAiMcpServerProbeVo` → `AiGovernance.Application`（由 Application 把 L0 探针 DTO 映射成它） | 路由、JSON 字段名与权限码保持不变 |

### 4.2 `MudAdmin.AI` 文件夹与 `Tools/` 34 文件全表

| 1.0 单元 | 2.0 归宿（唯一） | 说明 |
|---|---|---|
| `MudAdmin.AI/Models` | **L1 `Ai.Providers`** | 模型连接/注册表/探针、OpenAI Chat/Embedding/Rerank 客户端；实现 L0 技术端口 |
| `MudAdmin.AI/Information` | **L1 `Ai.Providers`** | Web 搜索 provider 实现，实现 L0 `IWebSearchProvider` |
| `MudAdmin.AI/Chat`（29） | `AiConversation.Application`（运行时对话服务） | 轮次引擎/摘要/附件/视觉转录编排；文件/模型能力经 L0 端口或本上下文端口，构造函数不引入其他上下文 `Domain` |
| `MudAdmin.AI/Memory`（4）+ `MemoryToolSource.cs` | `AiConversation.Application` | 记忆检索/Embedding/向量同步 + 记忆工具服务（`AiMemoryToolService` 也在此），通过实现 `AiGovernance.Contracts` 的 `IAiToolSource` 注册；`AiChatTurnRecorder`/`AppendAiChatTurnCommand` 同上下文调用 |
| `MudAdmin.AI/Recommendation`（1） | `AiConversation.Application` | 推荐逻辑；正则用 L0 `QuestionTextPatterns` 常量 |
| `MudAdmin.AI/Governance`（2，PromptSlot 缓存） | `AiConversation.Application` | 对话 PromptSlot 缓存（若技能/Prompt 模板缓存供治理侧读已发布 Prompt，通过 `AiGovernance.Contracts` 查询契约取模板，缓存放消费方） |
| `MudAdmin.AI/Quota`（3） | `AiGovernance.Application` | 配额解析/预留/失效核心 |
| `MudAdmin.AI/Retrieval` | `AiKnowledge.Application`（检索改写/浓缩/增强业务逻辑）；纯视觉/OCR 技术实现 → L1 `DocumentProcessing` | AiOrchestration 的 Retrieval 节点通过 `AiKnowledge.Contracts` 检索查询调用，不复制一份检索逻辑到编排上下文 |
| `MudAdmin.AI/Orchestration`（5） | `AiOrchestration.Application` | 节点端口适配器，跨上下文调用经对方 `Contracts` |
| `MudAdmin.AI/Automation`（1，`AiAgentRunExecutor`） | `AiOrchestration.Application`（由 `AiOrchestration.Jobs` 或宿主 Worker 切片注册触发） | **只在 Worker/AiWorker 执行切片装配运行**，Api DI 测试断言不启动自动运行循环 |
| `MudAdmin.AI/Scheduling`（1） | **`Platform.Application`**（调度触发业务工具适配，与 `SchedulingAiToolService` 同归属） | 修正初稿归 AiOrchestration 的写法，避免调度业务工具分裂两处 |
| `MudAdmin.AI/Runtime/AiRuntimeInfoProvider.cs` | `AiConversation.Application` | 聚合 L0 `IAiModelRegistry` + `AiGovernance.Contracts` 的 `IAiAgentRuntimeReader` + 本上下文用户偏好，生成对话运行时入口信息 |
| `MudAdmin.AI/Runtime/AiMcpDirectoryLookup.cs` + `McpClientToolSource.cs` | `AiOrchestration.Application`（MCP 工具目录查询与工具源调用逻辑） | `AiMcpDirectoryLookup` 注入 Scoped 的 `AiGovernance.Contracts.IAiMcpServerDirectory` 接口（实现在 `AiGovernance`，数据归治理上下文），不直读他上下文表；MCP 底层连接由 L1 `Ai.Providers` 的 MCP 客户端端口提供 |
| `MudAdmin.AI/Workflow` | `Workflow.Application` | 工作流业务表单 schema/AI 业务工具（Approval 引擎节点本身在 `modules/AiOrchestration` 归 AiOrchestration） |
| `MudAdmin.AI/Tools` 根 18 文件（见下子表） | 分别归 L1 `Ai.Tooling`、L1 `DocumentProcessing`、`AiGovernance(.Contracts)`、`AiOrchestration.Application`、`Documents.Application` | 逐文件见下表 |
| `MudAdmin.AI/Tools/Sources` 16 文件（见下子表） | 分别归 `AiOrchestration`/`AiConversation`/`AiKnowledge`/`Documents`/`Platform`/`AiGovernance` 的 `Application` | 逐文件见下表 |

**`Tools/` 根 18 文件精确归属（合计 18，无重复）**：

| 文件 | 2.0 归宿 | 备注 |
|---|---|---|
| `AiAutoRunBudget.cs` | `AiOrchestration.Application` | 自动运行预算 |
| `AiBusinessToolService.cs` | `AiOrchestration.Application` | 业务工具调度路由，通过 `IAiToolActionExecutor`/工具契约调用，不直写业务表 |
| `AiDocumentToolService.cs` | 工具编排与 ACL/权限逻辑 → `Documents.Application`；纯文档解析 → L1 `DocumentProcessing`（经 L0 端口） | 消除跨上下文文档 ACL 散落，文档 AI 工具与文档 ACL 同一上下文 |
| `AiRemoteFileParser.cs` | **L1 `DocumentProcessing`** | 实现 L0 `IRemoteFileParser`，纯技术下载解析，出站必走 `OutboundPolicyGuard` |
| `AiSkillGuidanceTracker.cs` | `AiOrchestration.Application` | 技能运行时引导状态跟踪 |
| `AiSkillParameterInjector.cs` | `AiOrchestration.Application` | 技能参数注入 |
| `AiSkillSelection.cs` | `AiOrchestration.Application` | 技能选择 |
| `AiSkillToolBuilder.cs` | `AiOrchestration.Application` | 技能工具构建（技能快照经 `AiGovernance.Contracts` 读取） |
| `AiSkillTurnPlanner.cs` | `AiOrchestration.Application` | 技能轮次规划 |
| `AiToolCatalog.cs` | `AiOrchestration.Application` | 工具目录聚合运行时（实现 `AiOrchestration.Contracts` 的只读目录契约） |
| `AiToolDescriptors.cs` | `AiOrchestration.Application` | 工具描述符聚合（纯描述符 DTO 若跨上下文共享，放 L0 技术 DTO 或对应 `Contracts`） |
| `AiToolDisplayNames.cs` | `AiOrchestration.Application` | 工具显示名映射（技术默认名；业务名称可随工具源描述提供） |
| `AiToolProposalState.cs` | **`AiGovernance.Contracts`** | 提案状态枚举归提案所有者 AiGovernance，AiOrchestration 引用 `AiGovernance.Contracts` 使用，避免两份状态定义 |
| `AiToolService.cs` | `AiOrchestration.Application` | 工具调用入口编排（调用前经授权/预算校验，经 L0 `IGuardedAiFunctionFactory` 包装执行） |
| `AiToolTurnBudget.cs` | `AiOrchestration.Application` | 单轮工具预算（降级重投重置语义保留） |
| `AiTurnToolScope.cs` | `AiOrchestration.Application` | 单轮可用工具范围 |
| `GuardedAIFunction.cs` | **L1 `Ai.Tooling`** | **唯一物理位置**，通过 L0 `IGuardedAiFunctionFactory` 暴露 `AIFunction` |
| `IAiToolSource.cs` | **`AiGovernance.Contracts`** | 跨上下文工具源注册 SPI（`public`），使 Documents/Platform/Workflow/AiKnowledge 注册工具源时只需引用 `AiGovernance.Contracts`（接口参数只用原始 DTO/字符串） |

**`Tools/Sources/` 16 文件精确归属（合计 16，无重复）**：

| 文件 | 2.0 归宿（所在上下文的 `Application`） | 依赖路径（不引 L1） |
|---|---|---|
| `McpClientToolSource.cs` | `AiOrchestration` | 调 L0 MCP 客户端/连接端口（实现为 L1 `Ai.Providers`）与 `IAiMcpServerDirectory`（`AiGovernance.Contracts`） |
| `BuiltinToolSource.cs` | `AiOrchestration` | 内置编排工具经本上下文运行时与 L0 端口执行 |
| `BusinessToolSource.cs` | `AiOrchestration` | 经 `AiGovernance.Contracts` 查询已登记业务工具/动作配置，通过执行器 SPI 调用 |
| `DocumentToolSource.cs` | `Documents` | 文档功能权限门 → ACL 校验 → 读文档内容，权限不通过统一返回「文档不存在或无权访问」；复用本上下文可见性查询与内容端口（原 `DocumentVisibilityQuery` 若在宿主/模块 `internal`，随用例移入 `Documents.Application`） |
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

> 计数核验：根 18 + `Sources` 16 = **34 个文件**全部落位唯一；L2 消费工具执行防护通过 L0 `IGuardedAiFunctionFactory`、沙箱通过 L0 `ICodeSandbox`、网页搜索通过 L0 `IWebSearchProvider`、远程解析通过 L0 `IRemoteFileParser`、MCP 通过 L0 技术端口，因此各业务上下文 `Application` 无需引用 L1 项目。

### 4.3 模块与宿主剩余映射

| 1.0 单元 | 2.0 归宿 | 处理方式 |
|---|---|---|
| `modules/AiOrchestration`（`Api`/`Core`/`Jobs` 共 81） | `AiOrchestration` 的 `Domain`/`Contracts`/`Application`/`Infrastructure`/`Api`/`Jobs` | `git mv` 保历史；Controller 移 `AiOrchestration.Api`；Query 拆 Handler 到 `Application` + `Reader` 到 `Infrastructure`；跨上下文契约入 `Contracts`；业务定时任务入 `Jobs` |
| `modules/AIKnowledge`（`Api`/`Core`/`Jobs` 共 174） | `AiKnowledge` 五/六项目 + 向量存储客户端后端到 L1 `Ai.Providers` | 同上；`AiKnowledge` 检索/索引同步查询能力若供 AI 对话/编排同步调用，在 `AiKnowledge.Contracts` 暴露 `Query` record，Handler 在 `AiKnowledge.Application` |
| `Ai` 相关后台任务与 Worker 接线 | `AiGovernance`/`AiKnowledge`/`AiOrchestration` 各自 `Jobs`（若有）或 Worker 切片执行器注册 | 遵守 `EventOwnership`：消息与 Handler 在 `Application`，`Jobs` 只放 `[JobExecutor]` 触发壳 |
| 四个 AI 上下文种子（菜单/权限/字典等） | 各上下文 `Infrastructure/Seeding` 实现 `IInstallSeedContributor` | AI 菜单 `I18nKey` 与前端语言包同步（`MenuI18nSeedArchitectureTests`），AI 权限码由权限目录扫描并保持 `permissions.baseline.json` 一致 |
| AI 控制器（宿主 `hosts/MudAdmin.Api/Controllers` 中 AI 相关） | 按归属迁 `AiGovernance.Api`/`AiConversation.Api`/`AiOrchestration.Api`/`AiKnowledge.Api` | 路由/权限码/OpenAPI 分组不变；SSE 对话流式接口访问令牌继续走 `Authorization` 头（不进 URL） |

## 五、上下文协作（同步消息 + 集成事件，入 Outbox/Inbox）

| 发布方（`*.Contracts` 定义处） | 事件 / 契约消息 | 消费方与用途 |
|---|---|---|
| `AiGovernance.Contracts` | `AgentPublishedIntegrationEvent` / `SkillVersionPublishedIntegrationEvent` / `ModelChangedIntegrationEvent` | `AiConversation`、`AiOrchestration`（清运行时缓存/重载 Agent 快照，只读缓存失效走幂等消费） |
| `AiGovernance.Contracts` | `QuotaPolicyChangedIntegrationEvent` | `AiConversation` 立即刷新会话内额度快照（配合 `IAtomicScript` 配额版本键失效） |
| `AiGovernance.Contracts` | `QuotaExceededIntegrationEvent`（配额拒绝时如需异步审计/告警）+ 同步 `ReserveAiQuotaCommand` / `RecordAiUsageCommand` | 同步额度预扣由对话/编排 Handler 直接发 `ISender` 拿结果；异步告警发通知消费者（Platform） |
| `AiOrchestration.Contracts` | `AgentRunCompletedIntegrationEvent` / `AgentRunFailedIntegrationEvent` | 通知（Platform 消费发通知）、审计；`AiConversation` 若需展示运行结果可订阅，但注意 `AiConversation.Contracts` 不被编排引用，方向仍是单向的 |
| `AiKnowledge.Contracts` | `IndexCompletedIntegrationEvent`（`IndexRequested` 若为跨上下文发起索引指令，建议用 `AiKnowledge.Contracts` 的同步/排队命令 `RequestIndexCommand` 替代"事件请求写操作"，语义更清晰；事件用于完成事实通知） | 知识库文档状态更新（AiKnowledge 内部）、调用方只读状态缓存 |
| `AiConversation.Contracts` | `FeedbackRecordedIntegrationEvent` | `AiGovernance` 或运营统计消费（反馈记录本体在 AiConversation，治理侧如需读统计经 `AiConversation.Contracts` 查询或事件落统计表） |
| `Workflow.Contracts` | `TaskCompletedIntegrationEvent` | `AiOrchestration`（审批节点恢复执行，Inbox 幂等防重） |

> 表中的同步 `Query`/`Command` 消息与集成事件都严格按「谁处理/谁发布，契约就在谁的 `Contracts`」原则定义；消费者项目引用发布者 `Contracts`，不在 Contracts 之间引入反向边。

## 六、运行时 / 部署切片（与 ADR-0000 §2.5 一致）

- **Api 宿主**：装配 `AiGovernance`（CRUD + 工具提案确认 API + 配额策略）、`AiConversation`（对话 SSE 流式，`Ai.Providers` 在线模型调用）、`AiOrchestration.Api`（编排设计/调试运行 API，按部署切片决定）、`AiKnowledge`（知识库管理/同步检索 API）。
  - 默认**不引** `DocumentProcessing.Ocr` 与 OCR 模型包，不启动 `AiAgentRunExecutor` 后台循环、不启动批量向量索引 Worker 循环；对话中需要文档解析时经 L0 `IDocumentTextExtractor`/`IRemoteFileParser`（轻量实现）或调用 Worker 异步任务。
  - Api 宿主若通过 `ISender` 调用 `AiKnowledge` 的同步检索或 `AiOrchestration` 的调试运行，则必须引用其 `Application`/`Infrastructure`（由宿主切片矩阵显式声明），且 `MediatorAssemblyMarkers` 同步包含对应 `Application` 标记。
- **AiWorker 宿主**：装配 `AiOrchestration`（自动运行 `AiAgentRunExecutor`、编排运行任务）、`AiKnowledge`（索引/向量同步/Eval），按配置装配 `DocumentProcessing` 与 `DocumentProcessing.Ocr`、`Ai.Providers` 与 `Ai.Tooling`；需要持久化配额时 `AiGovernance` 的 `Application`/`Infrastructure` 也在装配矩阵内（否则配额命令 Handler 不在容器，启动 `ValidateOnBuild` 即报错，不会带病运行）。
- **JobWorker / Worker**：`JobWorker` 只装通用调度切片；`Worker` 合并两套隔离 Quartz 调度器并包含 AI 执行切片所需上下文，各调度器 `JobFactory`/Mediator 解析作用域按 `SchedulingSlices` 配置隔离。

## 七、Phase 2.x AI 专项七步（由内向外、每步真实可运行）

1. **L0 AI 技术端口定稿 + L1 `Ai.Providers` 与 `Ai.Tooling` 建立**：先把 `IAiModelRegistry`/`IVectorStore`/`IEmbeddingProvider`/`ITokenCounter`/`IAiReplyJsonExtractor`/`ICodeSandbox`/`IGuardedAiFunctionFactory`/`IWebSearchProvider`/`IMcpProbePort`/MCP 客户端端口 立到 L0（参数全技术 DTO）；迁移 `Models`/`Information`/`McpServerProbe` 与统一向量库客户端实现到 `Ai.Providers`；迁移 Token 计数/JSON 提取/沙箱/`GuardedAIFunction`/`DistributedEmbeddingCache` 到 `Ai.Tooling`。同步迁移 `DocumentProcessing` 与 `DocumentProcessing.Ocr` 拆分。此步 1.0 宿主可继续编译（旧适配类桥接 L0 端口），跑 Component 测试与 Api 发布产物无 OCR 检查。
2. **拆 `AiGovernance` 上下文**（纯治理 CRUD + 配额内核 + 工具提案状态机）：迁实体/映射/配额 3 文件/治理 48 文件/配额与工具授权用例/`AiUsageRecorder`/`SqlQueryToolSource` 链；建立 `AiGovernance.Contracts`（含 `IAiToolSource`/`IAiToolActionExecutor`/`IAiMcpServerDirectory` 等 SPI）；接入对应真实宿主切片跑 `ValidateOnBuild` 与 Component 测试，保留 `ConfirmAiToolActionCommand` CAS 并发测试。
3. **拆 `AiKnowledge` 上下文**：`modules/AIKnowledge` 按四层+Contracts 迁移，向量客户端已并入 `Ai.Providers` 后改为经 L0 `IVectorStore` 调用；`Retrieval` 检索增强与 `RetrievalToolSource`/`RemoteFileToolSource` 落入；接入 Api（知识库管理/检索）与 AiWorker（索引）宿主切片跑 Component 测试。
4. **拆 `AiConversation` 上下文**：迁 5 实体（含 `UserPreference`）、Session/Memory/Feedback/Preference 用例、`Chat/Memory/Recommendation/Governance` 运行时与 `AiRuntimeInfoProvider`；接入 Api SSE 对话跑流式黄金报文与配额试算/实扣同源测试。
5. **拆 `AiOrchestration` 上下文**：`modules/AiOrchestration`（81）+ `AgentRun` 实体 + `Automation`（4）+ `AiAgentRunExecutor` + `Orchestration` 运行时 + `Tools` 中归属编排的文件与 MCP/技能工具源迁入，形成完整工具目录与轮次预算运行时；`AiAgentRunExecutor` 仅在 Worker/AiWorker 切片注册运行，跑 Eval/Replay/编排节点 Component 测试。
6. **工具源与提案执行器跨上下文收口 + Contracts DAG 校验**：完成 Documents（`DocumentToolSource`/`AiDocumentToolService` 业务部分/`DocumentToolActionExecutor`）、Platform（调度 AI 工具与 4 执行器）、Workflow（`WorkflowToolSource` 与工作流执行器及 `MudAdmin.AI/Workflow`）的业务工具落位；核对 `AiToolService`/`AiBusinessToolService` 经 SPI 聚合；跑 `ContextDependencyGraphArchitectureTests`（Contracts 无环白名单）与 Mediator `options.Assemblies` 宿主矩阵核对（每个 Handler 都能被其目标宿主解析，且无跨宿主误注入）。
7. **宿主部署矩阵、AI 门禁与全量回归收口**：按 ADR-0000 §2.5 与本文 §六定稿四个运行宿主的 AI 上下文/L1 `AddXxx()` 装配矩阵；完成 `AiChatArchitectureTests`（依赖预算重基线）、`AiAssetOptionalPortNullArchitectureTests`（零可空端口参数）、`AiOrchestrationArchitectureTests`、`SingleImplementationArchitectureTests`（跨全局扫描）改写；跑 `gate.ps1` Fast（含离线 Component）、AI 相关 ContractTests 黄金报文验证。任何一步禁止"只 `git mv` 编译过但宿主 DI 未接线"累积债务，**每步必须通过该步涉及真实宿主的 `ValidateOnBuild` + 对应 `Category=Component` 测试**。

## 八、关联

- [ADR-0000](./0000-system-architecture-overview.md)（总览矩阵与迁移映射）、[ADR-0001](./0001-modular-monolith-context-layering.md)（分层模板）、[ADR-0002](./0002-cqrs-layering-and-transaction.md)（CQRS 与非事务补偿）、[ADR-0003](./0003-contract-ownership-and-building-blocks.md)（Contracts DAG）、[ADR-0004](./0004-persistence-freesql-isolation.md)（读端口与 FreeSql 隔离）、[ADR-0006](./0006-cross-cutting-and-platform-adapters.md)（L1 适配器与 OCR 隔离）、[ADR-0005](./0005-architecture-gates-rewrite.md)（测试方案）。
