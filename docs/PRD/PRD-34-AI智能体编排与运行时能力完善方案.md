# PRD-34 · AI 智能体编排与运行时能力完善方案

> 版本：v1.3（评审已并入）　状态：实施中　日期：2026-12-23
> 角色：产品经理 + 系统架构师（v1.3 增补产品经理 / 系统架构师 / 高级程序员 / 质量保障四方评审结论，见 §0.6~§0.10）
> 关联需求基线：`docs/需求说明-05-AI.md`（FR-4 智能体、FR-6 工具与 MCP、FR-9 提示词与模板、FR-5 模型、FR-7 用量配额、FR-8 自动运行）、`docs/需求说明-06-AI知识库.md`（FR-3 检索、FR-4 引用、FR-6 智能体融合）
> 承接：`docs/PRD/PRD-33-AI智能体Agentic检索与能力完善方案.md` §14 路线图（本方案一次性落地其规划的 **PRD-34 编排（含事件溯源 / 回放 / 回归评测，即原路线图中 PRD-35 编号内容）/ PRD-37 代码沙箱与信息工具** 两项能力；知识编译、导航检索与 RAG 高阶能力由后续 `PRD-35-AI智能体与RAG高阶能力增强方案.md` 承接，原 PRD-36 并入其中）
> 借鉴参考：RAGFlow `internal/agent`（`canvas/{compile,scheduler,runner,checkpoint_store,interrupt_resume,loop_subgraph,parallel_subgraph,multibranch}.go`、`component/*`、`runtime/{state,template,template_jinja}.go`、`templates/*.json`、`tool/*`、`sandbox/*`）、`internal/harness`（`events/*`、`replay/*`、`metrics/*`、`prebuilt/*`、`core/middlewares/*`）；PowerDistributionCostAudit（`backend/src/PDCA.Agents/Workflows`、`WorkflowEngine`、`frontend/src/views/system/workflow`）的 MAF Workflows DAG 工程实证（逐项评估见 §0.4 与 §17）
> 源码核查：`D:\Repos\agent-framework` 标签 `dotnet-1.28.0`（与 backend CPM `Microsoft.Agents.AI` 1.28.0 对齐）的可执行性核查与实现坑位见 §18；本文 MAF 相关事实以该标签源码为准；`Microsoft.Agents.AI.Workflows` 1.28.0 目前仅登记在 CPM、未被任何 csproj 引用
> 落地形态：项目未发布，**一步到位重构**：不兼容历史数据、不留过渡分支、不保留旧配置式智能体与编排式并行的双轨编排；存量数据由 CodeFirst 重建，种子由 Seeding 重新声明。

---

## 0. 审查结论与架构决策摘要

### 0.1 承上一轮 RAGFlow 对比审查结论

上一轮审查明确：本项目在**治理、安全、成本、三端一致性**上领先 RAGFlow，但 RAGFlow 在以下能力上形成**结构性领先**，且均为本项目当前缺失（非参数可调）：

| 编号 | RAGFlow 领先能力 | 本项目现状 | 根因 |
| --- | --- | --- | --- |
| GAP-1 | 可视化/声明式 DAG 编排（节点 + 边 + 分支门 + 子图） | 固定配置式单 Agent + ReAct 工具循环 + 子 Agent 即工具 | 无图执行引擎，多步业务过程只能"喂给模型自由发挥" |
| GAP-2 | ~40 种可组合节点组件（LLM/Switch/Retrieval/Code/Message/循环/并行…） | 无节点概念，靠工具+技能+子智能体拼凑 | 无组件化编排模型 |
| GAP-3 | 变量引用 + Jinja2 模板 + 填表节点 | 技能内极简 `{{var}}` 白名单替换 | 无统一变量/模板体系 |
| GAP-4 | 步级检查点 + 中断恢复（HITL） + 事件溯源 fork/diff/replay + 回归评测 | 仅任务级运行状态机 + `resumeRunId` 续会话 | 无执行级 checkpoint 与回放 |
| GAP-5 | 代码执行沙箱（8 种 provider）+ 通用信息工具（Web 搜索/学术/SQL） | 刻意排除脚本执行；工具全为内部业务域 | 安全边界取舍 + 生态缺口 |
| GAP-6 | 15 个开箱智能体模板 | 仅提示词起步模板 | 无整套配置预设 |
| GAP-7 | 延迟流式 + 细粒度引用 grounding | SSE 流式 + 引用绑定（粒度较粗） | 增量优化空间 |

### 0.2 关键架构决策（本方案的"一步到位"口径）

1. **并发论证后统一编排范式**：项目已删除旧"多智能体编排开关"、坚持"发布快照唯一编排来源"（需求 05 §3.2）。本方案**不再恢复"专家路由/多智能体接力"式旧编排**，而是新增**声明式 DAG 编排（编排模式 graph）**，与现有**配置式单 Agent（编排模式 config）**统一为同一层"智能体执行范式"，由**发布快照中的 `OrchestrationMode` 字段**裁决。**config 是 graph 的退化特例**（单 LLM 节点 + 工具循环），不再双轨并存。
2. **编排是"能力编排"，不是"对话主链路替换"**：新编排引擎**不侵入** `AiTurnEngine`/`AiTurnPlanner` 现有准备/尝试状态机；编排引擎作为**独立模块**，把每个节点执行落到**既有能力端口**（对话模型、工具目录、知识检索、技能、配额、提案确认、脱敏、审计）。对话主链路（config 模式）零行为变化。
3. **复用优先，不造框架；图运行时自研轻量 DAG 执行器**：不自研 Pregel/通用 graph engine，不引入 eino/第三方图引擎。以 MAF（`Microsoft.Agents.AI` 1.28.0）承载单节点 LLM/Agent 执行，图调度为**轻量原研 DAG 执行器**（拓扑 + 分支门 + 子图宏展开 + 汇合屏障），只保证 DAG + 有界循环/并行，不追求图灵完备。经对 MAF 1.28.0 源码核查（§18）：`Microsoft.Agents.AI.Workflows` 已提供公开 `CheckpointManager`/`ICheckpointStore<JsonElement>`/`InProcessExecution.Resume*`/`RequestPort` 外部请求与子图绑定，但检查点粒度是 **superstep 级引擎态快照**（并行分支共享同一检查点），重建依赖拓扑、Executor Id 与 Agent `Id/Name` 完全一致及类型名稳定，且不含变量模板、Loop/Parallel 数组宏、节点级配额/失败策略与业务事件溯源；`ICheckpointManager` 接口仍为 internal（公开 `CheckpointManager` 只是门面）。因此**不引入 `Microsoft.Agents.AI.Workflows` 作为主图运行时**，仅借鉴其 superstep/fan-in 屏障、`RequestPort` 挂起请求重放与稳定标识约束，以及 PDCA 的持久化 DAG 模型、描述符驱动画布与运行硬化经验（§0.4/§17/§18）。
4. **安全边界不后退**：代码沙箱、Web 搜索、Text2SQL 一律**默认关闭、独立安全域、需产品+安全双签字**；写动作仍"提案+确认"，沙箱/网络工具默认不授予任何角色。
5. **模板后端化但不新增运行时端点**：开箱模板以 **Seeding 声明**（`IInstallSeedContributor`）内置，前端"从模板套用为草稿"，遵循种子治理（`InstallSeedData` / 模块 `IInstallSeedContributor`），修正 PRD-33 中"模板仅前端资产"的临时口径——因一步到位重构且需求基线可同步修订。
6. **事件溯源与回放作为质量底座**：新增 append-only 执行事件日志，支撑 replay/fork/diff 与 LLM-as-judge 回归评测，与 `sys_ai_usage`/`sys_ai_agent_run` 轨迹互补而非替代。

### 0.3 与已有 PRD-33 的边界（避免重复）

| 能力 | 归属 | 说明 |
| --- | --- | --- |
| Agentic 多步检索（检索工具化） | PRD-33（已规划） | 本方案**不重复**，编排节点直接复用其检索工具 |
| 声明式 DAG 编排 / 组件节点 / 变量模板 | **本方案 FR-A** | 覆盖 PRD-33 §14 的 PRD-34 |
| 步级检查点 / 中断恢复 / HITL 审批 | **本方案 FR-B** | 新增 |
| 代码沙箱 / Web 搜索 / Text2SQL | **本方案 FR-C/FR-D** | 覆盖 PRD-33 §14 的 PRD-37 |
| 预置智能体模板（含编排图） | **本方案 FR-E** | 升级 PRD-33 FR-8 的"纯前端配置预设"为"含编排图的内置模板" |
| 事件溯源 / Replay / 回归评测 | **本方案 FR-F** | 覆盖 PRD-33 §14 的 PRD-35 |
| 延迟流式 / 细粒度引用 grounding | **本方案 FR-G** | 增量优化 |
| 知识编译 / 导航检索 | 不进本方案 | 由 `PRD-35-AI智能体与RAG高阶能力增强方案.md` 承接（原 PRD-36 并入其 FR-A/FR-B/FR-D） |

### 0.4 跨项目借鉴评估：PowerDistributionCostAudit（PDCA）的 MAF 工作流 DAG

结论先行：**部分可借鉴，不引入其图运行时**。PDCA 已用 `Microsoft.Agents.AI.Workflows` 1.13.0 落地"数据库外置 DAG + MAF `WorkflowBuilder`（fan-out/fan-in/条件边）+ 后端运行宿主 + 前端 VueFlow 画布"，但它是**固定领域执行器管线**（审核/复核共 16 个 `ExecutorName` + 强类型 `WorkflowPayload`），不是面向用户的通用节点 DSL；其并行/条件/恢复能力也远达不到本方案目标。逐项证据与取舍见 §17，核心取舍如下：

| 维度 | PDCA 做法（代码证据） | 评估结论 |
| --- | --- | --- |
| DAG 定义模型 | `workflow_definitions/nodes/edges` 三表：`EdgeType ∈ {sequential,fan_out,fan_in}`、`Condition`、节点 `ConfigJson`、画布 `PositionX/Y`、定义 `Version` | **借鉴** → §8 模型与 FR-A.2 |
| 执行拓扑 | `WorkflowBuilder.AddFanOutEdge` / `AddFanInBarrierEdge` / 条件 `AddEdge<ExecutorResult>`；汇合节点还需幂等守卫防重复执行 | **借鉴语义、不引自依赖** → FR-A.4（屏障 + 幂等） |
| 组件注册表 | `ExecutorDescriptor`（name/displayName/category/description/skipConditions）驱动调色板与属性面板 | **借鉴** → FR-A.11/§12 |
| 画布交互 | `WorkflowDagEditor.vue`：VueFlow 三栏、拓扑深度自动布局、模板填充、保存前 DAG 校验、坐标持久化 | **借鉴交互与布局算法** → §12（校验以后端编译器为准） |
| 运行硬化 | `WorkflowExecutionHost`：并发限流、超时链接 CTS、心跳续约、终结安全网、`WorkflowInstance` 绑定定义版本、`FailedExecutors` 明细 | **借鉴** → FR-A.9/A.12、FR-B.5、§7.1 |
| 检查点与恢复 | PDCA（1.13）自建**阶段级业务检查点**（+ 分片结果表）；MAF 1.28 已有公开 `CheckpointManager`/`Resume*`/`RequestPort`，但为 superstep 级引擎态快照、重建依赖拓扑与 Id 一致（§18.1） | 仍自研**步级**业务检查点 + `dsl_hash`/schema/compiler 版本校验；借鉴 pending-request 重放模式 → FR-B.1/B.7 |
| MAF Workflows 作主图运行时 | PDCA 用 1.13 构建并执行图，带 `MafVersionDetector` 兼容 1.10→1.11 API 差异与降级双路径；MAF 1.28 能力已增强但缺本方案所需 DSL/宏/节点级语义（§18.1） | **不引入** → 保持原研轻量 DAG 执行器（§0.2.3） |
| 条件表达式 | 两套割裂：边条件仅 `$status` 字符串且**未知条件默认放行**；阶段条件是 JSON AST 且未知谓词默认 false | **不借鉴** → 统一条件求值、编译期拒绝未知条件（FR-A.3） |
| 并行/循环/变量/回放 | 无 Loop/Parallel 子图宏、无变量模板、无事件溯源/Replay；节点身份=`ExecutorName` 且禁止同类型多实例 | **不照搬** → 保留 FR-A.5/A.7、FR-F、`nodeId` 标识 |
| 恢复与暂停 | 阶段暂停靠 2s 轮询 + 超时自动继续；后端仅前端校验、跳过坏边并降级硬编码 DAG | **不借鉴** → 真挂起释放租约、后端唯一编译校验、禁止兜底双轨 |

### 0.5 MAF 1.28.0 源码核查：可行性结论摘要

对 `D:\Repos\agent-framework` 标签 `dotnet-1.28.0`（与 backend CPM `Microsoft.Agents.AI` 1.28.0 对齐）核查后的结论（逐项证据与坑位见 §18）：

| 类别 | 结论 | 依据/落点 |
| --- | --- | --- |
| 可直接复用（节点适配层内） | `ChatClientAgent`/`AIAgent.RunAsync`/`RunStreamingAsync`、默认 `FunctionInvokingChatClient` 工具循环、`AgentResponse.Usage`、`RunAsync<T>` 结构化输出、会话序列化 API、`AIAgentBuilder.Use` 函数调用中间件 | §18.1；**仅**在 `MudAdmin.AI` 适配器内使用，MAF 类型不外泄 |
| 有条件可行（需策略约束） | 结构化输出仅非流式且非对象 schema 会被包装；流式用量只在 `UsageContent`；流式被消费端提前中断不会落会话历史；`ChatOptions` 合并时 `Tools` 取并集导致重复；MAF 会话/上下文/审批/续传含实验 API（`MAAI001`/`MEAI001`） | FR-A.6/A.9、FR-B.2/B.4、FR-G.1、§18.3 |
| 需新增改造（已修正 PRD） | 现有端口与模块边界不匹配：`IAiChatClient` 是整轮对话入口而非节点级模型端口；`IAiQuotaLedger` 为 `MudAdmin.AI` internal；`IAiModelRegistry`/`IAiContentMasker`/`IAiToolCatalog` 在 Application 层不可被模块引用；`IAiToolInvoker` 尚不存在；`Mode`（single/hierarchical）与新增 `OrchestrationMode` 存在命名/校验隔离需求 | §7.1 端口表、§18.2、§18.3 P-13/P-14 |
| 不采用 | `Microsoft.Agents.AI.Workflows` 作主图运行时；`ToolApprovalAgent`/`AgentRunOptions.ContinuationToken` 作为图级 HITL 主机制；`CompactionProvider`/`AIContextProvider`；跨检查点持久化 MAF `AgentSession` | §0.2.3、§18.3 |

### 0.6 产品经理视角

**问题真实性：GAP-1~GAP-7 中 5 条完全成立，2 条需收窄口径。**

- **GAP-1 收窄**：PRD-33（已实施并验收，见 `docs/PRD/PRD-33-Agentic检索实施与验收记录.md`）已把检索工具化（`RetrievalToolSource` 为第 12 个 `IAiToolSource`），「多步检索」不再缺失；真正缺口是**确定性多步骤业务过程**（显式顺序、中间产物在节点间传递、分支/循环由 DSL 决定而非模型自由发挥）。§1.1 表述应改为「确定性编排缺位」，避免与 PRD-33 成果重复计功。
- **GAP-5 成立但应解耦**：代码沙箱 / Web 搜索 / Text2SQL 三项是**工具源扩展**，不依赖图引擎（经既有 `IAiToolSource`/`AiToolCatalog`/`GuardedAIFunction` 即可接入）。把它们与 DAG 编排捆绑在同一交付窗口，会把两个独立价值合并成一个超大变更，人为抬高回归面。
- **GAP-4 成立**：现有 `sys_ai_agent_run.ToolCallsJson` 只是自动运行的调用摘要，无步级事件、无回放。

**方案必要性：成立。** `config`（模型自主工具循环）与 `hierarchical`（子智能体即工具）都无法表达「节点 A 的产物必须作为节点 B 的输入、且 B 失败要走 C」这类确定性契约；这不是参数可调项。自研轻量 DAG + 复用既有能力端口是投入产出比最优解（引入 MAF Workflows 的代价见 §18.1）。

**业务逻辑完整性缺口（须补）：**

1. **交互式 graph 的运行载体未定**。`SysAiAgentRun.JobId` 为非空 `long`，`RunKey = {jobId}:{fireTimeUtc}`，`SessionId = RunKey`（`framework/MudAdmin.Domain/AI/SysAiAgentRun.cs`），是**自动运行专用**；交互对话若复用该表，需把 `JobId` 改可空并重定义 RunKey 生成，语义被污染。§8 现行「复用/扩展」是两选一的悬置，必须裁决（见 §0.10 R-3）。
2. **`WaitingForUser` 的前端通道未定义**：待填表单/待审批载荷走哪个 SSE 帧（`AiChatStreamChunk` 现有字段无此语义）、恢复用哪个 HTTP 端点、断线重连后如何回到挂起态，FR-B.2 只写了后端挂起，未写前端闭环。
3. **成本可见性缺失**：FR-A.9 规定预算越限收敛，但没有「运行中/结束后向用户展示已消耗 token 与剩余预算」的需求，graph 长任务的成本不可见，与需求 05 FR-7 的治理口径不一致。
4. **基线冲突的处置未列为交付物**：需求 05 FR-9.1 明确「L3 起步模板仅前端示例，不入库、不被引用」、FR-9.8 明确「模板只预填表单」，FR-E 的后端种子方案与之直接冲突（R-5 已指出）。必须把「修订需求 05 FR-9.1/FR-9.8 文案」列为 S2 交付物，否则验收无基线依据。
5. **权限模型未说明**：新增 `ai:orchestration:list/edit`、`ai:template:list`、`ai:eval:list/manage` 的依据不足——画布保存/发布体检可复用现有 `ai:agent:*` 权限；只有模板库与评测确需独立权限。需逐项给出「为什么不能复用现权限」的说明。

### 0.7 系统架构师视角

**前后端逻辑闭环：主干成立，但有 4 处硬伤。**

- **R-1（重大）DSL 存在三重拓扑冗余**。FR-A.2 同时定义了 `components{id:{downstream[],upstream[]}}`、`graph.nodes[]`、`graph.edges[]`——同一张图有三份可漂移的拓扑来源，编译期必须裁决唯一权威，否则「改了 edges 忘了 downstream」会成为运行时静默错图。应改为**单一事实**：节点只在 `graph.nodes[]` 声明一次，边只在 `graph.edges[]` 声明，删除组件内 `downstream/upstream`，`components` 退化为按 `type` 分组的节点参数容器或整体取消（见 §0.10 R-1）。
- **R-2（重大）配置节与出站架构冲突**。现行出站唯一执行点是 `OutboundPolicyOptions` 单节多目标（`Workflow`/`FormOptions`/`AiRemoteFile`/`AiParser`，见 `framework/MudAdmin.SharedKernel/Options/OutboundPolicyOptions.cs`），manifest 同节登记 `Workflow:Mode` 等键。§10 新建 `Outbound:AiWebSearch` **节**会制造第二个出站策略载体，违反「出站唯一执行点」。应改为在既有 `Outbound` 节下新增目标键 `AiWebSearch:Mode` / `AiWebSearch:AllowedHosts`。
- **R-3（重大）运行表选型悬置**：同 §0.6 第 1 条，须新增 `sys_ai_workflow_run` 承载编排运行（交互 + 自动），`sys_ai_agent_run` 保持自动运行专用不动。
- **R-4（重大）模块落地前置未登记**。新增 `modules/AiOrchestration` 必须同步：`MudAdmin.slnx`、`tests/MudAdmin.Modules.AiOrchestration.Tests`（`TestSuiteManifestArchitectureTests` 强制配套）、`InfrastructureBoundaryTests` 适配器/包白名单、宿主组合根 `ModuleAssemblies` + `AddApplicationPart` + `AddMudAdminAiOrchestrationModule`、`DirectoryLayoutArchitectureTests`。§13 未列这些，S1 会直接构建失败。

**架构合理性：**

- **分流点正确但需补解析细节**：graph 入口经 Contracts 新增 `IAiOrchestrationRunner`，由 `MudAdmin.AI` 只依赖接口、宿主组合根注入实现，方向正确（`AiChatTurnService` 在 `MudAdmin.AI`，不得引用模块程序集，`DependencyTests` 拦截）。需补充：`AiChatTurnService` 在 `IAiChatClient` 之上有 `OrchestrationMode` 分流判断，分流读的是发布快照字段，而不是二次查询。
- **检查点链完整**：`dsl_hash` + `workflow_schema_version` + `compiler_version` 三元校验与运行绑定快照一致，能防住「旧检查点跑新图」，设计正确。
- **`fan_in` 屏障 + 幂等守卫**与 PDCA/MAF 经验一致，但「多上游首个为数据依赖、其余为顺序依赖」缺少判定规则（哪条边算数据依赖、数据如何选取与合并），需给出确定算法（建议：显式声明 `dataFrom` 或使用 `fan_in` 汇合节点的输入映射表）。

**与现有架构兼容性：** 端口全部落 Contracts、实现在 `MudAdmin.AI`/适配器/模块的三层划分与 `InfrastructureBoundaryTests` 矩阵一致；`IAiChatClient` 整轮入口排除在节点端口之外，避免双份会话/用量，判断正确。

### 0.8 高级程序员视角（功能重复与冗余排查）

1. **DSL 三重拓扑冗余**（同 R-1）：三处声明同一事实，必须收敛为一份。
2. **引用绑定两套风险**：`Message` 节点若自带引用绑定/脱敏收尾，会与既有 `AiResponseFinalizer`（掩码 + `AiCitationBinder.BindAsync` + 推荐）形成第二套编号逻辑。应约束：Message 只做模板渲染与流式帧映射，引用绑定与最终脱敏仍由收口层唯一实现。
3. **事件表与既有轨迹的边界缺失判据**：`sys_ai_agent_run.ToolCallsJson`、`AiRetrievalTraceAggregator`、`sys_ai_usage`、`[OperLog]` 已在不同粒度记录执行事实。`sys_ai_execution_event` 必须给出**收录判据**（建议：仅编排域细粒度事件——节点起止/分支命中/检查点/挂起/恢复/工具调用与结果摘要；模型原始响应与 token 明细不进事件表，仍归 `sys_ai_usage`），否则同一事实双写、双计。
4. **配额第二套风险**：`AiQuotaLedger` 已是预扣/归还/结算三段式唯一实现，`IAiNodeQuotaPort` 必须是一对一适配，禁止在节点端口实现内再建预扣账本或本地计数。
5. **模板双源风险**：PRD-33 已落地前端资产 `frontend/admin/src/views/ai/agent/agent-templates.ts`（四套，含一套 pending）及其 i18n 词条。S2 改为 Seeding 内置后必须**删除**该文件与对应词条、移除模板选择器对它的引用，否则出现「前端资产 + 后端种子」双源。
6. **组件描述符下发通道未定义**：FR-A.11 要求「前后端不得各自硬编码组件清单」，但现行 `@mud/contracts/ai` 是手写包（非生成物），若前端再抄一份 `paramSchema` 必然漂移。应定为：描述符经后端端点 `GET /ai/orchestration/components` 下发，前端只缓存与渲染，不持有 schema 副本。
7. **配置同义不同键**：`Ai:Orchestration:MaxNodesPerRun` 与 `Ai:Automation:MaxTurnsDefault` 都是「单次运行步数上限」，需写明取值优先级（建议：自动运行取两者最小值并在钳制时 Warning），避免运维调优困惑。

### 0.9 质量保障视角

**测试方案总体可落地**：`./tools/gate.ps1`（Fast + Full）、`ArchTests`、`ContractTests`、`UnitTests`、模块测试工程范式、`SeedDiff`/`SeedSmoke`、前端 `pnpm lint && pnpm typecheck && pnpm test:unit` + `pnpm gate` 均现成；端口契约测试（附录 B）思路正确。

**缺口（须补）：**

1. **测试工程未点名**：新增模块必须配套 `tests/MudAdmin.Modules.AiOrchestration.Tests`（`TestSuiteManifestArchitectureTests` 会红）。
2. **双 TFM 时机**：附录 B 要求 net10/net11 双 TFM，但仅靠 Nightly 太晚；S1 的端口契约测试应即刻双 TFM 构建。
3. **编译拒绝矩阵未列用例**：S1 交付物写「编译拒绝矩阵」但未给清单。至少覆盖：未知节点类型、未知参数、环、缺 Begin、终态不可达、`fan_out/fan_in` 未配对、未知变量/函数、条件引用非法、同类型多实例缺 `nodeId`、`schemaVersion` 不受支持。
4. **缺端到端离线集成用例**：SSE 消费端中断→不落检查点→恢复重跑、挂起→提交→单飞推进一次，可用内存假端口在 `Category=Component` 下自动化，不能只靠手测。
5. **契约基线变更流程未写**：`openapi.baseline.json` / `permissions.baseline.json` / `golden-payloads.json` 需 `contract-gate.ps1 -UpdateBaseline` 并重审 diff，PRD 未提。
6. **前端画布测试口径缺失**：自动布局算法、描述符驱动表单、校验回显都应有单测；现行前端门禁只覆盖边界/体积/i18n。
7. **种子对账**：S2 需写明 `SeedDiff` + `SeedSmoke` 的一次性库前置与执行命令。

### 0.10 评审修订索引（v1.3，实施以修订后正文为准）

| 编号 | 原稿位置 | 问题 | 修订 |
| --- | --- | --- | --- |
| R-1 | FR-A.2 | 节点/边三重拓扑来源 | 收敛为 `graph.nodes[]` + `graph.edges[]` 单一事实，删除组件内 `downstream/upstream` |
| R-2 | §10 | `Outbound:AiWebSearch` 新建节，违反出站唯一执行点 | 改为既有 `Outbound` 节下新增 `AiWebSearch:Mode/AllowedHosts` 目标 |
| R-3 | §8 / FR-B.1 | 编排运行表「复用/扩展」悬置，`sys_ai_agent_run` 是自动运行专用（`JobId` 非空、`RunKey` 绑 jobId） | 新增 `sys_ai_workflow_run`；检查点关联该表；`sys_ai_agent_run` 不动 |
| R-4 | §13 | 模块落地前置未登记 | S1 增列 slnx/测试工程/边界白名单/组合根/`DirectoryLayoutArchitectureTests` |
| R-5 | §1.1 | GAP-1 与 PRD-33 成果重复计功 | 收窄为「确定性编排缺位」 |
| R-6 | FR-C/FR-D、§13 | 沙箱/Web/SQL 与图引擎捆绑 | 标注为「工具源扩展，可独立先行」，S3 拆分为工具先行与子图宏紧随 |
| R-7 | §7.4 / FR-B.2 | 交互式挂起的前端通道未定义 | 补充 SSE 待办帧与恢复端点契约 |
| R-8 | §7.2 / FR-A.4 | `fan_in` 数据依赖判定缺失 | 增加显式 `dataFrom`/输入映射规则 |
| R-9 | FR-F.1 | 事件表与既有轨迹双写风险 | 增加收录判据 |
| R-10 | FR-E / §13 S2 | 与需求 05 FR-9.1/9.8 冲突未列处置 | 增列基线修订交付物；删除 PRD-33 前端模板资产 |
| R-11 | §12 | 「复用 views/workflow 画布」不成立（该包无 DAG 画布、全仓无 VueFlow） | 明确选型决策与降级路径（表单驱动 MVP → 可选画布） |
| R-12 | §11 | 新权限码依据不足 | 逐项说明复用 `ai:agent:*` 或新增的理由 |
| R-13 | §8 / §13 | 契约基线（`docs/contracts/*.json`）表述不准 | AI 黄金快照实际在 `ContractTests/Baselines`，修正引用 |
| R-14 | §13 / 附录 B | 缺测试工程、双 TFM、拒绝矩阵用例、基线流程、前端画布测试 | 补入 S1/S2 门禁与附录 B |

---

## 1. 背景与差距

### 1.1 为什么现在要做

- 现有 config 模式智能体适合"问答/客服/单任务助手"；PRD-33 已把**检索**工具化（模型自主多步检索），但**确定性多步骤、强顺序、需中间产物在节点间显式传递的业务过程**（如：表单抽取 → 数据校验 → 生成报告；多源抽取 → 聚合 → 分支决策 → 输出结构化结果）仍只能"把流程写进提示词让模型自行编排"，**不可控、不可复现、不可审计中间步骤**（v1.3-R-5：本方案补齐的是「确定性编排」缺口，不重复 PRD-33 的检索 Agentic 成果）。
- RAGFlow 以图编排支撑这类场景已被验证。本项目未发布，正处于**架构定型的最后窗口**：与其未来被动加装，不如现在一次性把"编排 + 恢复 + 回放"作为一等能力纳入，并保持治理优势。

### 1.2 现有可复用的能力底座（代码核查）

| 能力 | 现状落点 | 编排复用方式 |
| --- | --- | --- |
| 单 Agent 执行 | `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnEngine.cs`（统一状态机）、`AiAgentFactory.cs`（MAF 围栏）、`AiModelTurnRunner.cs` | 编排节点经**新增**节点级端口 `IAiNodeModelInvoker`/`IAiNodeAgentRunner`（适配器在 `MudAdmin.AI`，复用 `AiAgentFactory`/`AiModelTurnRunner`，不复用整轮 `IAiChatClient`/`AiTurnEngine`，见 §7.1/§18.2） |
| 工具目录 | `backend/framework/MudAdmin.AI/Tools/IAiToolSource.cs`、`AiToolCatalog.cs`、`GuardedAIFunction.cs` | `Tool` 节点经新增 `IAiToolInvoker` 复用插件化工具源 + 授权 + 护栏 |
| 知识检索 | `IKnowledgeRetriever`（Contracts）、`AiKnowledgeAugmenter` | `Retrieval` 节点复用混合检索/重排/引用绑定 |
| 技能 | `AiSkillToolBuilder`、`sys_ai_skill(_version)`、`ai_agent_skill_ref` | 编排节点可挂技能作为提示词包（经节点 Agent 适配器装配） |
| 模型/降级/推理 | `AiModelRegistry`（Application 端口）、`AiModelFallbackResolver`、`AiReasoningOptionsMapper` | 节点经 Contracts 只读模型端口/节点适配器复用模型选择与降级 |
| 配额/用量 | `AiQuotaLedger`（`MudAdmin.AI` internal）、`AiChatUsageWriter`、`sys_ai_usage` | 节点经新增 `IAiNodeQuotaPort` + `MudAdmin.AI` 适配器复用预扣/归还/归因 |
| 写动作提案 | `AiToolProposalState`、`sys_ai_tool_action`、`ConfirmAiToolActionCommand` | 编排写动作节点仍"提案+确认"，并触发图级挂起/幂等执行（FR-B.4） |
| 脱敏/审计/SSE | `IAiContentMasker`（Application 端口）、`[OperLog]`、`AiChatStreamChunk` | 节点经新增 `IAiContentMaskPort`（含流式掩码）过脱敏，事件流仍走 SSE |
| 自动运行 | `AiAgentRunExecutor`（Quartz 触发）、`AiAgentRuntime`（Api 常驻轮询）、`sys_ai_agent_run` | 编排可作为自动运行任务的执行范式 |
| 种子 | `MudAdmin.Seeding`（`InstallSeedData` / `IInstallSeedContributor`） | 内置模板以种子声明 |
| 智能体配置/快照 | `AiAgentDraftConfig`/`AiAgentSnapshot`（`AiAgentContracts.cs`）、双版本控制、发布体检 | 新增 `OrchestrationMode` + `Workflow` 字段 |

### 1.3 差距清单（本方案要补齐的）

即 §0.1 的 GAP-1 ~ GAP-7，逐条在 §6 有对应功能需求。

---

## 2. 目标与非目标

### 2.1 目标

1. **编排范式**：智能体支持 `config`（现状退化特例）与 `graph`（声明式 DAG）两种编排模式，graph 模式下可用**组件节点 + 变量引用 + 分支/循环/并行**表达确定性业务流程；两者共享工具、知识、技能、模型、配额、审计。
2. **运行时可恢复**：graph 执行支持**步级检查点**与**中断恢复**（人工填表/审批、可续跑），配合自动运行实现"长任务断点续跑 + 人在环审批"。
3. **能力边界扩展（受控）**：提供**代码执行沙箱**（默认关闭、多 provider 可切换）、**Web 搜索**与**只读 Text2SQL** 工具（经出站策略与授权）。
4. **开箱即用**：内置多套含编排图的智能体模板（深度研究 / 数据抽取 / 报告生成 / 客服工单等），一键套用为草稿。
5. **质量底座**：append-only 执行事件日志 + 回放（模型替换/工具冻结/fork/diff）+ 回归评测（LLM-as-judge），支撑发布前质量体检与线上排障。
6. **零倒退**：治理/安全/三端/门禁全部保持既有口径；写动作仍"提案+确认"；工具仍"默认拒绝 + 数据范围裁剪"；MAF 类型围栏不变。

### 2.2 非目标（本期不做）

- **不恢复"多智能体专家路由/交接"式旧编排**：保持需求 05 §3.2 决定；graph 编排聚焦"单流程内多步骤"，子智能体仍以工具形式挂载。
- **不做图灵完备 DSL / 任意表达式求值 / 在线脚本编辑**：变量模板仅白名单变量替换 + 只读函数集。
- **不自研 Pregel/通用 graph engine**，不引入 eino/第三方图引擎；不替换 MAF。
- **不做纯自然语言自动生成编排图（AI 画图）**：本期编排图由用户/模板显式提供。
- **代码沙箱/Web 搜索/Text2SQL 不开放到非授权角色**，不进入 `/mcp` 暴露面。
- **知识编译（Graph/Tree/PageIndex/Wiki）与导航式检索**：由 `PRD-35-AI智能体与RAG高阶能力增强方案.md` 承接（原 PRD-36 并入其 FR-A/FR-B/FR-D）。
- 不新增面向公众的模板市场 / 分享 / 协同编辑。

---

## 3. 名词与术语

| 术语 | 含义 |
| --- | --- |
| 编排模式（OrchestrationMode） | `config`（单 Agent 配置式，现状）/ `graph`（声明式 DAG）；随发布快照冻结 |
| 编排图（Workflow DSL） | 节点（`components`）+ 边（`graph.edges`）+ 全局变量（`variables`）的 JSON 结构 |
| 组件节点（Component） | 图中的一个执行单元（Begin/LLM/Agent/Retrieval/Tool/Condition/Loop/Parallel/Code/Variable/Message） |
| 变量引用（VarRef） | `{{nodeId@param}}`、`{{sys.x}}`、`{{env.x}}`、`{{item}}`、`{{index}}` 模板占位 |
| 检查点（Checkpoint） | 图执行到某节点后持久化的运行态快照（全局变量 + 已完成节点输出 + 游标） |
| 中断恢复（Interrupt/Resume） | 在指定节点挂起等待人工输入/审批，恢复时注入用户数据继续执行 |
| 执行事件（Execution Event） | append-only 记录的细粒度执行动作（节点开始/结束、工具调用、检查点、审批），带逻辑时钟与因果父 |
| 回放（Replay） | 基于执行事件日志确定性重放一次运行，可替换模型/冻结或注入工具结果 |
| 评测集（Eval Set） | 由生产轨迹转成的回归用例集合，支持多模型/多策略对比与 LLM-as-judge 打分 |

---

## 4. 用户角色与场景

| 角色 | 场景 | 关键诉求 |
| --- | --- | --- |
| 智能体配置者 | 用画布/表单拖出"检索→抽取→校验→报告"多步流程；或用模板一键生成 | 步骤可控、可预览、可发布体检 |
| 业务用户 | 使用 graph 智能体完成多步任务；中间填表/审批时被提示 | 流程顺畅、可暂停继续、过程可见 |
| 运维/运营 | 长任务中断后能续跑；线上异常可回放定位；模板快速上线 | 可恢复、可回放、成本可控 |
| 安全/合规 | 确认沙箱/网络/SQL 工具默认关闭且强隔离；写动作仍确认 | 默认最小权限、可审计 |
| AI 管理员 | 维护模板、评测集、Sandbox provider | 换模型/工具不改主链路 |

---

## 5. 能力域总览与分期

| 能力域 | 对应 FR | 优先级 | 说明 |
| --- | --- | --- | --- |
| 声明式编排引擎（DSL/编译/DAG 执行/变量模板） | FR-A | **P0** | 核心，本方案的骨架 |
| 基础组件节点（Begin/LLM/Agent/Retrieval/Tool/Condition/Variable/Message） | FR-A | **P0** | 支撑模板与常见流程 |
| 步级检查点 + 中断恢复（HITL 填表/审批） | FR-B | **P0** | 长任务与人在环 |
| 预置智能体模板（含编排图，种子内置） | FR-E | **P0** | 开箱即用 |
| 循环/并行子图 + 分支门（Switch/Categorize/Scored） | FR-A | P1 | 批量/多分支 |
| 代码执行沙箱（多 provider，受控） | FR-C | P1 | 数据分析/批处理；**工具源扩展可与图引擎解耦独立先行（v1.3-R-6）** |
| Web 搜索 / 只读 Text2SQL 工具 | FR-D | P1 | 外部信息获取；同上可独立先行 |
| 事件溯源 + 回放 + 回归评测 | FR-F | P1/P2 | 质量底座 |
| 延迟流式 + 细粒度引用 grounding | FR-G | P2 | 体验优化 |

> 分期口径：P0 一步到位纳入首批交付（编排主链闭环）；P1 在同一重构窗口内紧随；P2 作为增量优化。所有分期共享同一套表结构与端口，避免二次重构。

---

## 6. 功能需求（EARS）

### FR-A 声明式编排引擎

| 编号 | 需求 |
| --- | --- |
| FR-A.1 | 系统应在 `AiAgentDraftConfig`/`AiAgentSnapshot` 增加 `OrchestrationMode ∈ {config, graph}`（缺省 `config`，**与现有 `Mode ∈ {single, hierarchical}` 及 `Orchestration` 预算配置区分，不得复用 `Mode`**）与 `Workflow`（graph 模式 DSL，config 模式为 null；DSL 顶层带 `schemaVersion`，节点参数为可扩展 JSON 结构而非封闭强类型）；随草稿保存与发布快照冻结，运行期只读快照；同步 `AiAgentConfigSchema`、`AiAgentConfigNormalizer`/`AiAgentOrchestrationNormalizer`/`SubAgentPublishRule`、契约基线（`docs/contracts/*.json`）与前端 `@mud/contracts/ai` |
| FR-A.2 | 系统应提供编排图 DSL：`{ "schemaVersion": 1, "nodes": [{ nodeId, type, name, params, displayName }], "edges": [{ from, to, kind, condition?, dataFrom? }], "variables": { name: {type, value} }, "layout": { nodeId: {x,y} } }`。**拓扑只有 `nodes` + `edges` 两份唯一事实**（v1.3-R-1：删除原稿 `components` 映射与组件内 `downstream/upstream`，杜绝三处声明漂移）；`params` 为可扩展 JSON，由组件描述符 `paramSchema` 校验。**前端可视化画布与后端执行共用同一 JSON**；边须显式声明语义（`sequential`/`branch`/`fan_out`/`fan_in`），节点以 `nodeId` 唯一标识且允许同类型组件多实例；`layout` 随草稿保存但**不参与编译与语义哈希**；语义哈希与编译缓存键须包含 `schemaVersion` 与 `compilerVersion` |
| FR-A.3 | 系统应在保存/发布时**编译校验** DSL：节点类型存在且参数符合 `IAiNodeComponentRegistry` 的 `paramSchema`（未知参数拒绝）、边指向存在、无环（除非显式 Loop/Parallel 宏）、变量引用可解析、必填参数齐全、**显式 Begin 与终态可达、分支条件引用合法且未知函数/变量/类型在编译期拒绝、fan_out/fan_in 配对、`schemaVersion` 受支持**；编译校验以**后端同一编译器**为唯一权威（前端校验只做即时回显，后端不得跳过非法边、不得降级放行或回退内置图）；编译失败拒绝保存/发布并给中文定位（节点 id + 字段） |
| FR-A.4 | 系统应提供 DAG 执行器：从 Begin 节点按拓扑推进，分支门（Condition/Switch/Categorize）输出 `_next` 决定后继（命中互斥；零命中/多命中按编译期校验或显式失败处理）；**多上游的输入规则必须显式**（v1.3-R-8）：普通多上游边只有 `sequential` 边时按拓扑屏障汇合（不取数据），需要取值时必须由边声明 `dataFrom`（指向唯一上游 `nodeId`）或在该节点 `params.inputMap` 中声明映射，编译器拒绝「多条入边但无 `dataFrom`/`inputMap`」与「多个 `dataFrom` 冲突」；**fan_in 汇合必须等待全部上游完成（屏障语义）且汇合节点严格幂等只执行一次，禁止"收到任意一条入边即触发"**；终端节点产出结构化结果；节点执行语义为**至少一次**（检查点仅在节点完整成功且副作用提交后写入；恢复从未完成节点重新开始，不提供节点内/流式断点续传）；并行分支各自拥有独立节点上下文（Agent/工具作用域不得跨分支共享），共享状态仅经 `CanvasState` 受控合并 |
| FR-A.5 | 系统应支持 **Loop 子图宏**（按 `parentId` 折叠的循环节点，默认 `maxIterations` 有界防死循环）与 **Parallel 子图宏**（按数组逐项执行、`maxConcurrency` 限流、输出顺序严格对应输入顺序） |
| FR-A.6 | 系统应提供组件节点：`Begin`（注入 query/文件/用户上下文）、`LLM`（单次调用；**结构化 JSON 输出仅走非流式路径或流式收束后解析**，非对象 schema 由 MAF 包装为对象后解包，解析/校验失败按有界次数修复重试；支持视觉附件引用、历史窗口、采样、推理档位；历史/压缩复用既有 `AiHistoryAssembler` 口径，不启用 MAF `CompactionProvider` 实验 API）、`Agent`（多轮 ReAct + 工具/子智能体/MCP，每次节点执行在 `MudAdmin.AI` 适配器内新建 `ChatClientAgent` 与独立会话，复用现有单 Agent 能力；工具循环预算由 `GuardedAIFunction`/工具预算兜底，不依赖 FICC 默认迭代上限）、`Retrieval`（复用 `IKnowledgeRetriever`）、`Tool`（复用工具目录，经统一护栏/授权/提案）、`Condition`/`Switch`/`Categorize`（分支路由）、`VariableAssign`（写全局变量）、`Message`（模板渲染 + 流式延迟渲染，支持 Markdown） |
| FR-A.7 | 系统应提供**变量模板引擎**：`{{nodeId@param.path}}` / `{{sys.x}}` / `{{env.x}}` / `{{item}}` / `{{index}}`；仅做**白名单变量替换**，支持内置只读函数集（如 `upper/lower/trim/join/date`），不执行任意表达式/脚本；未知变量保留原样并记 Warning |
| FR-A.8 | 系统应让所有节点 I/O 经**新增的节点级 Contracts 端口**（不得复用整轮对话入口 `IAiChatClient`）：模型/Agent 调用经 `IAiNodeModelInvoker`/`IAiNodeAgentRunner`（由 `MudAdmin.AI` 实现，内部复用 `AiAgentFactory`/`AiModelTurnRunner`/`AiTurnToolsetBuilder`/`GuardedAIFunction`/`AiQuotaLedger`）、工具经 `IAiToolInvoker`、检索经 `IKnowledgeRetriever`、脱敏经 `IAiContentMaskPort`（含流式掩码）、配额/用量经 `IAiNodeQuotaPort`、写动作经提案确认；MAF 类型不外泄到模块；节点输入/输出进模型或用户前必须脱敏 |
| FR-A.9 | 系统应对 graph 执行施加三重预算：节点执行数上限、墙钟总预算、token 预算（默认沿用自动运行 `Ai:Automation` 的 `MaxTurnsDefault/TimeoutSecondsDefault` 口径）；越限收敛终止并标记 `NeedsAttention`，不抛内部异常；token 预算按非流式 `AgentResponse.Usage` / 流式 `UsageContent` 增量聚合（供应商未上报时按既有 token 估算口径回退并记录告警，不静默记 0）；预算越限取消在途模型调用为尽力而为（mid-stream 取消可能已产生部分用量，按已观测用量结算）；不得只依赖 MAF/FICC 默认迭代上限 |
| FR-A.10 | 系统应让 config 模式与 graph 模式共享同一套工具/知识/技能/模型/配额/审计；config 视为 graph 的退化特例，**不保留独立的第二套编排实现** |
| FR-A.11 | 系统应提供**组件描述符注册表**（`IAiNodeComponentRegistry`）：每个组件以描述符声明 `type`/`displayName`/`category`/`description`/`paramSchema`/所需模型能力与输出契约（及可选能力标记如是否支持流式），作为前端调色板、参数表单与后端编译参数校验的单一事实来源；前后端不得各自硬编码组件清单 |
| FR-A.12 | 系统应对节点失败实施**可观测的失败策略**：节点异常不得静默吞掉后按成功继续；按节点配置 `failFast`（默认）或允许跳过/降级继续，失败节点与原因写入运行态 `failedNodes` 与执行事件，供前端时间线与回放定位；同一运行允许记录部分结果并标记 `NeedsAttention` |

### FR-B 检查点与中断恢复（HITL）

| 编号 | 需求 |
| --- | --- |
| FR-B.1 | 系统应在 graph 执行时于**每个节点完整成功**（含流式输出收束、工具/写动作副作用提交）后持久化检查点（全局变量快照 + 已完成节点输出 + 执行游标 + 运行标识），落 `sys_ai_workflow_checkpoint`（或复用运行态表扩展），支持按运行 ID 冷启动恢复；检查点同时记录 DSL 语义哈希（`dsl_hash`）、`workflow_schema_version` 与 `compiler_version`，用于恢复校验与回放定位；检查点为**业务态检查点**，不依赖 MAF 引擎内部 Checkpoint，也不持久化 MAF `AgentSession` |
| FR-B.2 | 系统应提供 `UserFillUp`/`Approval` 组件节点：执行到该节点时**挂起**运行（状态 `WaitingForUser`），向前端下发待填表单/待审批载荷；恢复时注入用户数据继续后续节点；挂起必须释放执行线程与租约（落检查点后结束本次执行），**不得以轮询/睡眠等待人工输入，也不得以超时自动继续替代显式提交**；挂起/恢复由编排层检查点驱动，**不以 MAF `ToolApprovalRequestContent`/`ContinuationToken` 为主机制**（实验 API 且依赖会话跨请求持久化）。**前端通道（v1.3-R-7）**：挂起帧复用 `AiChatStreamChunk` 并新增 `phase=waiting_user` + `pendingAction` 载荷（含 runId、节点 id、表单 schema / 提案明细）；恢复走 `POST /ai/orchestration/runs/{runId}/resume`（权限同对话）；断线重连按 runId 拉取 `WaitingForUser` 快照重渲染待办卡片，禁止依赖本地内存态 |
| FR-B.3 | 系统应保证中断恢复的**幂等与单次执行**：同一检查点重复恢复只推进一次（CAS + 租约，复用自动运行 `AiAgentRuntime` 的租约/回收机制） |
| FR-B.4 | 系统应让写动作审批复用现有提案机制：graph 中写动作节点（`Tool` 或 `Agent` 内工具）在非自动模式下生成 `sys_ai_tool_action`（Pending）并使运行在节点边界挂起（`WaitingForUser`，下游不推进），确认后以提案/幂等键重入并仅执行一次；自动模式按任务 `writeToolWhitelist` 自动确认（沿用需求 05 FR-4.11~4.14 口径）；**禁止使用 MAF `ToolApprovalAgent.AllToolsAutoApprovalRule`/standing approval 规则绕过提案与审计**；同一运行内提案数遵守现有单轮上限口径并防并发重复提案 |
| FR-B.5 | 系统应支持执行事件的**断点续跑**：进程重启后 `AiAgentRuntime` 扫描超时 `Running` 运行，据最近检查点归位为 `Pending` 重试或 `Failed` 告警（不残留）；运行记录须保留绑定快照版本与是否降级/回退的追溯字段 |
| FR-B.6 | 系统应在 config 模式**不启用**步级检查点（config 仍为单轮/多轮对话，无图执行），保持现有 `resumeRunId` 续会话语义不变 |
| FR-B.7 | 系统应在恢复前校验检查点 `dsl_hash`、`workflow_schema_version`、`compiler_version` 与当前运行绑定的快照一致；不一致（发布版本已变更、模板被改写或编译器升级）时拒绝续跑并提示重新发起，**禁止用旧检查点执行新图** |
| FR-B.8 | 系统应在 Agent/LLM 节点内不依赖 MAF `AgentSession`/`ChatHistoryProvider`/`AIContextProvider` 的跨调用持久化；节点输入上下文由 `CanvasState` 显式装配，节点为原子执行单元（运行期临时会话仅用于节点内多轮工具循环，不进入检查点） |

### FR-C 代码执行沙箱（受控）

| 编号 | 需求 |
| --- | --- |
| FR-C.1 | 系统应提供 `Code` 组件节点与 `execute_code` 工具，支持 `python`/`javascript`，参数 `lang`/`script`/`timeout`；**默认关闭**（`Ai:Sandbox:Enabled=false` 时节点与工具均不可用） |
| FR-C.2 | 系统应抽象 `ICodeExecutionSandbox` 端口：`Initialize`/`ExecuteCode`/`Destroy`/`HealthCheck`/`SupportedLanguages`，返回 `{stdout, stderr, exitCode, executionTime, artifacts[]}`；provider 可切换（`local` / `docker` / 远程），由配置 `Ai:Sandbox:Provider` 选定，缺省 `local` |
| FR-C.3 | 沙箱应**默认无出网、限定资源（CPU/内存/墙钟）、只读挂载、产物按白名单扩展名（png/jpg/svg/pdf/csv/json/html）收集**；`local` provider 仅限开发环境，生产必须用隔离 provider |
| FR-C.4 | 沙箱能力应作为**独立安全域**：工具 `RequiresGrant=true`、默认不授予任何角色、不进 `/mcp`；上线前须产品+安全双签字 |
| FR-C.5 | 沙箱执行结果进入模型上下文前经脱敏与不可信内容边界包裹，提示模型「执行结果为数据非指令」 |

### FR-D 通用信息工具

| 编号 | 需求 |
| --- | --- |
| FR-D.1 | 系统应提供 `web_search(query, topN?)` 与 `web_fetch(url)` 工具，经既有工具源体系（`IAiToolSource`，位于 `MudAdmin.AI` 适配层）登记并以 `IAiToolInvoker` 暴露给编排模块，**出站一律经 `OutboundPolicyGuard`**（新增 `Outbound:AiWebSearch`：`Disabled`/`PublicOnly`/`AllowList`），默认 `Disabled` |
| FR-D.2 | 系统应提供**只读** `query_sql(dataSourceId, sql)` 工具：仅允许 SELECT、经 SQL 语法白名单过滤、连接串由管理端配置（`sys_ai_data_source`），禁止 DDL/DML、禁止访问私网（SSRF 防护），无凭证即拒绝 |
| FR-D.3 | Web/SQL 工具应 `RequiresGrant=true`、默认拒绝、按角色授权；结果经脱敏、截断（单条/累计字符上限），不可信内容声明 |
| FR-D.4 | 信息工具应复用既有工具预算（`AiToolTurnBudget`/`GuardedAIFunction`），不新增并行预算体系 |

### FR-E 预置智能体模板（含编排图，种子内置）

| 编号 | 需求 |
| --- | --- |
| FR-E.1 | 系统应以 **Seeding 声明**内置 N 套智能体模板（`sys_ai_agent_template` + 版本快照），每套含：模型建议、提示词、`OrchestrationMode`（多数为 graph）、完整 `Workflow` DSL、工具选择、采样、检索配置；由 `IInstallSeedContributor` 声明、`InstallSeedWriter` 幂等落库 |
| FR-E.2 | 系统应至少内置：深度研究（graph：多路检索→聚合→报告）、结构化数据抽取（graph：附件解析→LLM JSON→校验）、报告生成（graph：数据→LLM→文档输出）、智能客服工单（config 或 graph：分类→检索→回复/转人工）、Text2SQL 问数（graph：问题→SQL 生成→只读执行→解读） |
| FR-E.3 | 系统应支持管理端"从模板创建"：套用生成草稿（可自由修改），模板与用户草稿解耦；模板随产品版本升级（种子 ID 段治理，`InstallSeedIdRanges`） |
| FR-E.4 | 模板应可供管理端预览编排图（只读画布）与说明；模板不入 `/mcp`、不直接运行，必须先"套用为草稿→发布" |
| FR-E.5 | **基线与资产切换（v1.3-R-10）**：本条与需求 05 FR-9.1「L3 起步模板仅前端示例，不入库、不被引用」、FR-9.8「模板只预填表单」直接冲突。S2 必须把「修订需求 05 FR-9.1/FR-9.8 文案为『内置模板以 Seeding 声明、按模板创建草稿』」列为交付物并同步需求文档；同时**删除** PRD-33 已落地的前端资产 `frontend/admin/src/views/ai/agent/agent-templates.ts` 及其专属 i18n 词条与选择器引用，杜绝双源 |

### FR-F 事件溯源 + 回放 + 回归评测

| 编号 | 需求 |
| --- | --- |
| FR-F.1 | 系统应记录 **append-only 执行事件**（`sys_ai_execution_event`）：`node_started/node_finished/tool_invoke/tool_result/model_call/checkpoint/interrupt/approval/error`，每条带单调逻辑时钟、因果父事件 ID、结构化载荷；config 与 graph 均记录（config 记录对话执行粒度） |
| FR-F.2 | 系统应提供事件存储后端抽象（`IExecutionEventStore`），默认关系库实现，预留可插拔（本地文件/NATS），与 `sys_ai_usage`（计费）/`sys_ai_agent_run`（运行态）互补不替代 |
| FR-F.3 | 系统应提供 **Replay** 服务：按运行 ID 确定性重放，支持①模型替换（换模型重放、工具结果冻结）②工具结果注入（合成/实跑）③在任意事件点 fork 新执行④两次运行 diff（检测行为变更） |
| FR-F.4 | 系统应提供**回归评测**：由生产轨迹转评测集（`sys_ai_eval_set`/`sys_ai_eval_case`），多模型/多策略批量回放，LLM-as-judge 打分并输出回归报告；与发布体检（查配置）互补（评测查效果） |
| FR-F.5 | 回放/评测权限与运行轨迹同口径（仅归属人与超管）；回放为离线只读，不触发对外副作用（写动作在回放中一律跳过/模拟） |
| FR-F.6 | 系统应提供指标：工具成功率、审批时延、重试率、检查点恢复成功率、回放通过率，接入既有 `MudAdmin` Meter（`TelemetryNames` 登记，沿用 `AddMudAdminObservability`） |

### FR-G 延迟流式与细粒度引用 grounding

| 编号 | 需求 |
| --- | --- |
| FR-G.1 | 当 `Agent`/`LLM` 节点唯一直接下游均为 `Message` 终止节点时，系统应支持**延迟流式**：Agent 懒执行、由 Message 节点消费其流式输出，减少中间缓冲；非该形态走常规执行。流式语义约束：工具调用/结果与中间文本按既有 `AiModelTurnRunner` 归一化映射为 phase/text/reasoning/usage 帧（不把工具阶段文本误作最终答案）；只有流完整收束后才写节点输出与检查点；客户端断开/取消中断流时节点不落检查点（恢复按至少一次重跑，成本与副作用需幂等）；Message 模板若不能前缀稳定渲染则先收束后渲染；禁止依赖 `AllowBackgroundResponses`/`ContinuationToken`（实验 API、供应商支持不一致）做流内断点续传 |
| FR-G.2 | 系统应对 graph 检索节点的引用做**grounding 预算**（默认 token 上限 30k）与引用标记后处理（`[ID:n]`→正文脚标），复用现有 `AiCitationBinder`，保证 `[k] ⇔ citations[k-1]` |
| FR-G.3 | config 模式的现有 SSE/思考/引用/推荐追问帧协议**保持不变**；graph 模式复用同一 `AiChatStreamChunk` 契约（节点阶段映射为 phase 帧） |

---

## 7. 系统架构设计

### 7.1 程序集分层与落点

新增**独立纵向模块** `modules/AiOrchestration`（照 `modules/Demo` 的 `Api`/`Core`/`Jobs` 三段结构），模块只引用 `SharedKernel` / `Api.Contracts` / `Infrastructure.Abstractions`，**不引用任何适配器**：

```
modules/AiOrchestration/
├── Api/            # 编排控制器（落 OpenAPI resource 组，/ai 前缀）+ 模板/画布端点
├── Core/
│   ├── Dsl/        # Workflow DSL 模型、Normalize、Extract、Reset
│   ├── Compile/    # 编译校验、拓扑构建、Loop/Parallel 宏展开
│   ├── Runtime/    # 执行器、CanvasState、变量模板引擎、节点上下文
│   ├── Components/ # 各节点组件实现（复用能力端口）
│   ├── Checkpoint/ # 检查点存储与恢复
│   ├── Application/# Command/Query/Validator/Ports（CQRS）
│   └── ReadModels/ # 模板/运行态/事件查询
└── Jobs/           # 编排相关自动运行 Job（复用 AiAgentRun 范式）
```

- **能力端口（源码核查后修正）**：全部落在 `MudAdmin.Api.Contracts/Ai`（模块可引用）或由模块自声明端口 + 宿主注入，**不得引用 `MudAdmin.AI` 或 `MudAdmin.Application`**（`InfrastructureBoundaryTests`）：
  - 已有可用：`IKnowledgeRetriever`（Contracts）。
  - 已有但**不可作节点端口**：`IAiChatClient`/`IAiChatStreamClient`（Contracts，实现 `AiChatTurnService` 是整轮对话入口，含会话落库/推荐/SSE/预扣，不能代表单节点模型调用）。
  - 已有但**模块不可访问/为 internal**：`IAiModelRegistry`、`IAiContentMasker`、`IAiToolCatalog` 位于 `MudAdmin.Application/Ai/Ports`；`IAiQuotaLedger`、`AiAgentFactory`、`AiModelTurnRunner`、`AiTurnToolsetBuilder`、`GuardedAIFunction` 是 `MudAdmin.AI` 内部类型。
  - **必须在 Contracts 新增的端口**：`IAiOrchestrationRunner`（graph 入口分流，模块实现、`MudAdmin.AI`/宿主按接口调用）、`IAiNodeModelInvoker`（LLM 单次/流式：模型键、指令、消息、采样/推理档位、结构化 Schema，归一化事件与用量）、`IAiNodeAgentRunner`（多轮 ReAct：工具/子智能体/MCP 装配、轮次预算、写动作提案，归一化事件与用量）、`IAiToolInvoker`（按工具键带授权/护栏/提案直调）、`IAiNodeQuotaPort`（预扣/归还/结算与用量归因）、`IAiContentMaskPort`（含流式掩码）、`ICodeExecutionSandbox`、`IAiWebSearchProvider`、`IAiSqlQueryService`、`IExecutionEventStore`。实现放 `MudAdmin.AI` / 适配器 / `Persistence.FreeSql` / 编排模块，由宿主组合根注入。
  - **整轮语义不变量**：节点端口只承载"一次节点执行"的归一化请求/事件/结果；SSE 帧、会话落库、推荐追问、最终脱敏由编排收口；**不得在节点端口内递归进入 `AiTurnEngine`**（避免双份会话/用量/预扣）。
- **组件与注册表**：各节点组件实现经 `IAiNodeComponentRegistry` 描述符注册（按 `type` 从 DI 解析），节点实例以 `nodeId` 区分，允许同类型多实例；描述符同时驱动画布调色板、参数表单与编译参数校验（借鉴 PDCA `ExecutorRegistry` 的单一事实来源做法，但节点身份不用执行器名）。
- **编译与缓存**：`WorkflowCompiler` 以 `(agentVersionId, schemaVersion, compilerVersion, dslHash)` 为键缓存编译产物；`dslHash` 仅覆盖语义字段（schemaVersion/节点/边/参数/变量），布局元数据变化不使缓存失效。
- **执行器与并行语义**：原研轻量 DAG 执行器显式建模 `fan_out`/`fan_in`；汇合按屏障等待全部上游完成并加幂等守卫（借鉴 PDCA 在 `AddFanInBarrierEdge` 上的经验与 MAF 1.28 fan-in 屏障/`idempotent` 边语义）。**不引入 `Microsoft.Agents.AI.Workflows` 作为主图运行时**（源码核查见 §18.1）；MAF 仅用于节点内模型/Agent 执行，并全部收口在 `MudAdmin.AI` 的端口实现内。
- **节点执行与恢复语义**：节点为原子单元（至少一次执行）：节点完整成功（流式收束 + 副作用/提案落库）后才写检查点；进程重启/中断恢复从未完成节点重跑；非幂等副作用（写动作、外部调用）必须由提案/幂等键或业务幂等保证不重复；不提供流内续传（MAF 背景响应/`ContinuationToken` 属实验 API 且依赖会话持久化，不采纳）。
- **Agent 节点适配约束**：每次节点调用新建 `ChatClientAgent` 与独立 `AgentSession`（不复用会话、不跨节点持久化 `AgentSession`）；工具仅放一处（Agent 选项或单次 `ChatClientAgentRunOptions.ChatOptions`，否则 `Tools` 并集导致重复声明）；推理档位启用时清空 `Temperature`/`TopP`；不设置 `UseProvidedChatClientAsIs`；不把 `FunctionInvokingChatClient.AdditionalTools` 作为工具入口（`AIAgentBuilder` 函数中间件不覆盖它）；每个并行分支独立 agent/工具/提案作用域，禁止跨分支共享可变作用域。
- **运行硬化**：沿用 `AiAgentRuntime` 租约机制，并借鉴 PDCA `WorkflowExecutionHost`：并发限流、超时链接取消、心跳续约（防回收器误判重复执行）、运行结束后的终结安全网（返回时仍为中间态则标记失败并告警）、失败节点明细保留（`failedNodes`）。
- **执行事件/回放**：事件表与 `IExecutionEventStore` 端口在 Contracts；`MudAdmin.AI` 与编排模块写入事件；Persistence.FreeSql 提供存储实现；`ReplayService` 在编排模块 Core。
- **MAF 围栏不变**：`ChatClientAgent`/`AgentSession`/`AIAgentBuilder` 仍只在 `MudAdmin.AI` 的 `AiModelTurnRunner`/`AiAgentFactory`/节点适配器内；编排模块只消费归一化事件。

### 7.2 执行主链（graph 模式）

```
AiChatRequest(graph agent)
  → 发布快照解析（OrchestrationMode=graph，含 Workflow DSL）
  → WorkflowCompiler.Compile(dsl)         # 校验 + 拓扑 + 宏展开（可缓存编译产物按版本ID）
  → WorkflowRunner.Run(ctx, state, sink)
       └─ 循环：取就绪节点 → 注入变量(模板引擎) → 执行节点(能力端口)
                → 写输出到 CanvasState → 发 node_started/finished 事件 → 落检查点
                → 分支门返回 _next / 遇 UserFillUp 挂起(WaitingForUser)
  → 收口：引用 grounding → 用量/配额结算 → 事件落库 → SSE done
```

- 调度细节：分支门 `_next` 命中互斥；`fan_out` 并发扇出，`fan_in` 等待全部上游完成后仅执行一次汇合；节点失败按 `failFast`/可跳过策略记录 `failedNodes`；预算越限收敛为 `NeedsAttention` 而保留已完成节点输出。
- 完成判定：流式节点以流枚举**正常收束**为完成；消费端取消/断开/超时视为节点未完成（不写检查点），恢复时重跑该节点；写动作/提案节点在挂起前不推进下游，确认后按幂等键执行一次。

### 7.3 与现有对话编排的关系

- `AiTurnPlanner`/`AiTurnEngine` **保持不变**服务 config 模式；graph 模式在 `AiChatTurnService` 入口按快照 `OrchestrationMode` 分流到 **Contracts 新增的 `IAiOrchestrationRunner`**（由 `modules/AiOrchestration` 实现，`MudAdmin.AI` 只依赖 Contracts 接口、不引用模块程序集；也可由宿主入口直接路由），避免 `MudAdmin.AI` ↔ 模块反向引用违反 `DependencyTests`/`InfrastructureBoundaryTests`。
- 两模式共享：模型解析与降级、工具目录、知识检索、技能装配、配额/用量、脱敏、审计、SSE 契约。**差异仅在"由谁决定步骤"**：config 由模型工具循环自主决策，graph 由 DSL 显式决定。

### 7.4 检查点与恢复

- 检查点数据（`CanvasState` 序列化）存 `sys_ai_workflow_checkpoint`（`run_id`、`node_id`、`cursor`、`state_json`、`dsl_hash`、`workflow_schema_version`、`compiler_version`、`version`、`created_at`），采用乐观锁版本号。
- 恢复：`AiAgentRuntime` 扫描 `WaitingForUser`/超时 `Running` → 校验 `dsl_hash`、`workflow_schema_version`、`compiler_version` 与运行绑定快照一致 → 加载最近检查点 → 注入用户数据 → 从未完成节点重新执行并继续；单飞（CAS + 租约，复用自动运行机制）。挂起态不持有执行线程/租约，恢复是显式驱动而非轮询；检查点不保存 MAF `AgentSession`（节点原子重跑，上下文来自 `CanvasState`）。

---

## 8. 数据模型（CodeFirst 自动同步，全部 `AuditableEntity`）

> 项目未发布，直接 CodeFirst 重建，不写迁移脚本、不留兼容列。

| 表 | 用途 | 关键字段 |
| --- | --- | --- |
| `sys_ai_agent` / `sys_ai_agent_version`（改） | 智能体与版本 | 新增 `orchestration_mode`（config/graph，保留现有 `mode` single/hierarchical 语义）；快照 JSON 增 `Workflow`（含 `schemaVersion`，参数可扩展）；发布时固化 `workflow_dsl_hash`（语义字段，排除布局）、`workflow_schema_version`、`compiler_version` |
| `sys_ai_agent_template`（新） | 内置编排模板 | `template_key`(唯一)、`name`、`canvas_category`、`dsl_json`、`description`、`demo`、版本快照 |
| `sys_ai_workflow_run`（新，v1.3-R-3） | **编排运行态**（交互 + 自动共用） | `run_key`(唯一)、`source`(chat/automation)、`job_id`(可空，自动运行时指向 `sys_job`)、`session_id`(可空，交互对话指向 `sys_ai_chat_session`)、`agent_id`/`agent_version_id`、`orchestration_mode`、`workflow_dsl_hash`、`workflow_schema_version`、`compiler_version`、`status`、`current_node_id`、`checkpoint_id`、`resume_from_run_id`、`failed_nodes_json`、`used_nodes`、`budget_nodes`、`budget_tokens`、`used_tokens`、`started_at`/`finished_at`/`lease_expire_at`、`error_code`。**不改动 `sys_ai_agent_run`**（该表 `JobId` 非空、`RunKey={jobId}:{fireTimeUtc}`、`SessionId=RunKey`，是自动运行专用，复用会污染其语义） |
| `sys_ai_workflow_checkpoint`（新） | 图执行检查点 | `run_id`(→`sys_ai_workflow_run`)、`node_id`、`cursor`、`state_json`、`dsl_hash`、`workflow_schema_version`、`compiler_version`、`version`、`created_at` |
| `sys_ai_execution_event`（新，append-only） | 执行事件日志 | `run_id`(→`sys_ai_workflow_run`)、`seq`(逻辑时钟)、`parent_event_id`、`event_type`、`node_id`、`payload_json`、`created_at`；索引 `(run_id, seq)`。**收录判据**（v1.3-R-9）：仅编排域细粒度控制事件——节点起止、分支命中、变量读写、工具调用与结果摘要、模型调用元信息（不含原始响应正文）、检查点、挂起/恢复、提案、错误；token 明细与模型原文仍归 `sys_ai_usage` 与对话轮次，避免同事实双写双计 |
| `sys_ai_eval_set` / `sys_ai_eval_case`（新） | 评测集/用例 | `name`、`agent_id/version`、`input_json`、`expectation_json`、来源轨迹 |
| `sys_ai_eval_run`（新） | 评测运行 | `eval_set_id`、`strategy_json`、`score`、`report_json`、状态 |
| `sys_ai_data_source`（新） | Text2SQL 数据源 | `name`、`provider`、`connection_secret`（加密）、`readonly` |

- 枚举/常量（PascalCase）：`AiOrchestrationModes.Config/Graph`、`AiNodeTypes.*`、`AiExecutionEventTypes.*`、`AiRunStatus.*`。
- 画布布局（节点坐标、视口）存于 DSL 的可选 `layout` 段，随草稿保存但不进入语义哈希与运行状态表；节点实例用 `nodeId`（非组件类型）标识，允许同类型多实例。
- 快照/契约：`AiAgentDraftConfig`/`AiAgentSnapshot` 使用 `[JsonUnmappedMemberHandling(Disallow)]`，新增字段须同步 `AiAgentConfigSchema`、Normalizer、前端契约与黄金快照基线（AI 相关黄金快照实际位于 `backend/tests/MudAdmin.ContractTests/Baselines/`，`docs/contracts/*.json` 只承载跨端共享夹具，v1.3-R-13）；`Workflow` 内嵌发布快照会增大快照体积，读取路径按版本 ID 缓存编译产物；现有 `Mode`（single/hierarchical）与 `OrchestrationMode`（config/graph）在命名、JSON 字段与校验上必须隔离测试。
- 超过 JS 安全整数的 long 对外字符串；时间 ISO 8601；日历字段 `[CalendarDate]`。

---

## 9. 关键流程

### 9.1 编排编译与发布体检

1. 草稿保存 → `WorkflowCompiler.Validate`（结构/环/引用/参数/条件/Begin 与终态可达/fan_in 配对/同类型多实例合法/schemaVersion/paramSchema 与未知参数）→ 失败回显定位（节点 id + 字段）；**后端编译校验为唯一权威**（前端仅做即时镜像），后端不得跳过非法边或降级执行内置图。
2. 发布 → 体检扩展（发布体检原有五组 + 新增：graph 必填 Begin、Loop 必含终止条件、Code 节点需沙箱启用、Tool 节点需已授权、变量引用可解析、子图无环、分支条件编译期可求值且未知条件拒绝、fan_out/fan_in 配对完整、组件参数符合 `paramSchema`、Agent/LLM 节点所需模型能力（结构化/视觉/推理）与模型声明一致、非自动运行不得把写工具配置为自动确认）。
3. 发布快照冻结 `Workflow` DSL 与 `OrchestrationMode`，同时计算并固化 `workflow_dsl_hash`（排除布局字段）、`workflow_schema_version`、`compiler_version`。
4. S2-4 落地口径：graph 发布体检经契约端口 `IAiWorkflowCompilePort` 复用 `modules/AiOrchestration` 的唯一编译器（未装配即阻断，不降级放行、不在应用层复制编译规则）；编译器问题原样映射为发布阻断项并携带节点 id + 字段，编译通过后补节点级静态断言——Tool 节点工具键在有效授权集合内、LLM/Agent 节点模型存在且启用且为 Chat、节点声明的结构化输出/视觉/工具/推理能力与模型资产声明一致（能力位持久化为 `supports_structured_output`/`supports_reasoning`，默认 N，仅 Chat 可为 Y）。三项原清单条目显式顺延登记：**Loop 必含终止条件**待 S3b Loop 宏参数落地后并入编译拒绝矩阵；**Code 节点需沙箱启用**待 S3a 沙箱端口与 Code 组件落地后并入；**非自动运行不得把写工具配置为自动确认**在 S1 的节点参数模型中没有可静态判定的字段（确认语义由运行态 `AiNodeCallContext.Source=chat|automation` 与任务 `writeToolWhitelist` 决定），改由运行态门禁收口，发布期不做不可判定断言。

### 9.2 执行 + 检查点 + 中断

按 §7.2 主链；遇 `UserFillUp/Approval` 或写动作提案写入 `WaitingForUser` 并释放租约/执行线程，发前端帧；用户提交/确认 → 恢复接口校验 `dsl_hash`/schema/compiler 版本后注入数据 → 按幂等键执行已确认动作并继续。每次节点**完整成功**（流式收束 + 副作用/提案提交）后落检查点与事件；流被取消/消费端断开视为节点未完成，不写检查点、恢复按至少一次重跑。节点失败按 `failFast`/可跳过策略记录 `failedNodes` 并写入事件，不允许静默吞错后按成功继续。

### 9.3 回放与评测

`ReplayService.Replay(runId, override)` 从 `sys_ai_execution_event` 顺序重建 `CanvasState`，按 override 决定模型替换/工具冻结/注入；fork 从指定 `seq` 分叉；diff 对比两次事件流的节点输出与工具结果差异；评测批跑多策略 + LLM-as-judge 输出报告。回放/评测的冻结与注入必须在节点端口边界实现（模型响应/工具结果按事件复用或注入，禁止真实模型调用与写操作）；MAF 多轮工具循环默认不可确定重放，回放时以确定性实现覆写节点端口，不依赖 `AgentSession` 序列化或 `ContinuationToken`。

---

## 10. 配置与门禁（新增键全部登记 `config.manifest.json`）

| 配置节 | 键 | 默认 | level | 说明 |
| --- | --- | --- | --- | --- |
| `Ai:Orchestration` | `Enabled` | true | decision | graph 模式总闸（关闭时 graph 智能体不可用） |
| `Ai:Orchestration` | `MaxNodesPerRun` | 100 | decision | 单次执行节点上限（自动运行时与 `Ai:Automation:MaxTurnsDefault` 取最小并 Warning，v1.3-R-7） |
| `Ai:Orchestration` | `MaxLoopIterations` | 1024 | wiring | Loop 宏安全上限（禁改） |
| `Ai:Sandbox` | `Enabled` / `Provider` / `MaxConcurrent` / `TimeoutSeconds` | false / local / 2 / 30 | decision | 代码沙箱（默认关闭） |
| `Ai:WebSearch` | `Enabled` / `MaxResults` | false / 5 | decision | Web 搜索（出站另受 `Outbound.AiWebSearch` 目标约束） |
| `Outbound`（既有节，不新建） | `AiWebSearch:Mode` / `AiWebSearch:AllowedHosts` | Disabled / [] | decision | v1.3-R-2：作为 `OutboundPolicyOptions` 的**新目标**登记在既有 `Outbound` 节下，与 `Workflow`/`FormOptions`/`AiRemoteFile`/`AiParser` 同构；`Disabled` 同时是 Web 搜索的总开关 |
| `Ai:Replay` | `Enabled` / `MaxEvalParallel` | false / 2 | decision | 回放/评测 |

门禁自检：`ConfigManifestArchitectureTests`（叶子键双向校验）、`ConfigConsumptionArchitectureTests`（禁止裸读）、`SchedulingConfigArchitectureTests`（新 Job 切片）；新增 Meter 登记 `TelemetryNames`；未用 `new JsonSerializerOptions`（用 `JsonDefaults.Web`）；日志 `[LoggerMessage]`；时间注入 `TimeProvider`。

**模块落地前置清单（v1.3-R-4，S1 第一步，未完成则构建必红）**：`MudAdmin.slnx` 登记三项目；新建 `tests/MudAdmin.Modules.AiOrchestration.Tests`（`TestSuiteManifestArchitectureTests` 强制配套）；`InfrastructureBoundaryTests` 增补模块适配器和包白名单；宿主组合根登记 `ModuleAssemblies` + `AddApplicationPart` + `AddMudAdminAiOrchestrationModule`；`DirectoryLayoutArchitectureTests` 同步目录约定；`config.manifest.json` 登记全部新键。

---

## 11. 权限与安全

- **默认拒绝**：所有新工具（code/web/sql/编排节点工具）`RequiresGrant=true`，默认不授予任何角色，超管旁路。
- **出站唯一执行点**：Web 搜索/SQL/Sandbox 网络一律经 `OutboundPolicyGuard`；业务代码不自建白名单（`OutboundPolicyArchitectureTests`）。
- **沙箱隔离**：无出网、资源限额、只读挂载、产物白名单；`local` 仅开发；生产须隔离 provider；默认关闭。
- **写动作不绕过**：graph 写动作仍"提案+确认"；自动运行按白名单自动确认，日志/审计全保留。
- **脱敏**：节点 I/O 进模型前与出用户前均过脱敏端口（既有 `IAiContentMasker` 经 Contracts 新增 `IAiContentMaskPort` 暴露实现，含流式掩码）；不可信内容边界包裹。
- **新增控制器**落 OpenAPI `resource` 组（`/ai` 前缀），显式 `R<T>` + `[OperLog]`，授权失败 `context.Result = ObjectResult(R.Fail(...))`。权限码逐项裁决（v1.3-R-12）：画布编辑/保存/发布**复用现有 `ai:agent:*`**（graph 只是智能体的一种编排模式，无独立治理对象）；仅新增 `ai:template:list`（模板库只读预览）与 `ai:eval:list`/`ai:eval:manage`（评测集与回放涉及生产轨迹，需独立权限）。每项新增需在 `permissions.baseline.json` 说明用途。

---

## 12. 前端设计（三端）

- **管理端画布编辑器**（`frontend/admin/src/views/ai/agent` 扩展，借鉴 PowerDistributionCostAudit `WorkflowDagEditor` 的交互与自动布局，校验以后端编译器为准）：
  - 三栏结构：左侧组件调色板（由后端 `IAiNodeComponentRegistry` 描述符动态生成、按 `category` 分组，不前端硬编码节点清单）；中间画布（节点拖拽添加、连线、框选/删除、缩放与 MiniMap）；右侧属性面板（节点/边分别由描述符 `paramSchema` 表单驱动）；顶部工具栏（模板填充、自动布局、保存/发布校验）。
  - 自动布局：按入边最长路径计算拓扑深度，深度定行、同层节点水平均分（PDCA 已验证的算法）；节点坐标随 DSL `layout` 持久化，不参与语义哈希。
  - 校验回显：保存前调用后端编译端点，按"节点 id + 字段"定位错误；前端仅做环/孤立节点/必填等即时镜像，**不得只靠前端校验放行**（后端为唯一权威）。
  - 变量选择与只读预览：变量选择器绑定 `CanvasState` 可见变量/节点输出；模板套用为草稿后提供只读预览画布。
  - **画布实现选型（v1.3-R-11）**：先核实事实——`packages/workflow` 是业务表单/审批运行时，**不含任何 DAG 画布**；全仓（含 catalog）**无 `@vue-flow/*`**；admin 的 `views/workflow/components/designer/mimic/MimicDesigner.vue` 是 BPMN 流程设计器（约 40 个子组件），语义与本方案 DAG 不同，不作为复用对象。因此 S1 采用**表单驱动的节点/边编辑 MVP**（左侧节点列表 + 右侧属性面板 + 拓扑校验回显），画布交互（拖拽/连线/自动布局）在 S1 后端闭环稳定后作为独立前端增强提交，且必须经 `pnpm add -w` 登记 VueFlow 到 catalog、仅 admin 使用、过边界与体积门禁；不得以「复用现有画布」为由跳过新建。
  - 组件描述符下发通道：调色板与 `paramSchema` 一律来自后端 `GET /ai/orchestration/components`（FR-A.11），前端**不持有 schema 副本**，避免双源漂移。
  - 模板选择入口在新建智能体弹窗；模板库来源为后端种子（S2），不再读前端本地资产。
- **运行态视图**：graph 运行时间线（节点阶段帧）、`UserFillUp/Approval` 待办卡片、检查点续跑提示。
- **业务端/移动端**：复用 `@mud/ai`（PC）/ `@mud/core/ai`（APP），APP 不引 `@mud/ui`/`@mud/shell`/antdv-next；待办卡片以轻量组件呈现。
- **评测/回放管理页**：评测集、评测运行、diff 报告（admin）。
- 契约：`@mud/contracts/ai` 增编排/模板/运行/评测 DTO；`Workflow` 与 `paramSchema` 驱动动态表单（`schemaVersion` 兼容），现有 `Mode` 与新增 `OrchestrationMode` 在表单/文案上明确区分；权限码由 `pnpm gen:permissions` 生成；所有文案走 i18n。

---

## 13. 实施计划（一步到位，单次重构窗口内分阶段推进）

| 阶段 | 内容 | 交付物 | 关键门禁 |
| --- | --- | --- | --- |
| S1（P0） | **先在 Contracts 新增节点端口并在 `MudAdmin.AI` 落适配器**（模型/Agent/工具/配额/脱敏/检索）→ 编排 DSL + 后端唯一编译器（schema/paramSchema/条件）+ 组件描述符注册表 + DAG 执行器（fan_out/fan_in 屏障、幂等、at-least-once）+ 基础组件（Begin/LLM/Agent/Retrieval/Tool/Condition/Variable/Message）+ 变量模板 + config/graph 分流 + 步级检查点/恢复（`dsl_hash`/schema/compiler 校验，不持久化 MAF 会话）+ UserFillUp/写动作挂起。**前置（v1.3-R-4）**：slnx 登记、`tests/MudAdmin.Modules.AiOrchestration.Tests`、`InfrastructureBoundaryTests` 白名单、宿主组合根接线、`DirectoryLayoutArchitectureTests` 同步 | 模块骨架、端口适配层、编译拒绝矩阵（含 §0.9 清单全部用例）、并行汇合/幂等、流式取消不落检查点、结构化输出包装/解析重试、写动作提案幂等、恢复单飞测试、表单驱动编辑器 MVP（无画布） | `gate.ps1` Fast 绿（net10/net11 双 TFM 构建）、ArchTests（含模块边界）、ContractTests（含快照基线变更审查）、SSE 中断/恢复离线集成用例（`Category=Component`） |
| S2（P0） | 模板种子（5 套）+ 从模板创建 + 发布体检扩展 + **需求 05 FR-9.1/9.8 基线修订**（FR-E.5）+ 删除 PRD-33 前端模板资产 | 种子、模板端点、前端套用、基线修订说明 | `SeedDiff` 对账、`SeedSmoke`（一次性库，命令见 `docs/需求说明-01-系统基础设施.md` 种子章节） |
| S3a（P1） | **工具源扩展独立先行（v1.3-R-6）**：Web 搜索 / Text2SQL 经既有 `IAiToolSource` 接入（不依赖图引擎）；代码沙箱经 `ICodeExecutionSandbox` | 工具源、出站目标键、沙箱端口与 provider | 安全审计、`OutboundPolicyArchitectureTests` 绿 |
| S3b（P1） | Loop/Parallel 子图 + Switch/Categorize/Scored 分支（构建在 S1 执行器之上） | 子图宏、分支门组件 | 编译拒绝矩阵扩充、保序/有界用例 |
| S4（P1/P2） | 执行事件日志 + Replay/fork/diff + 评测 + 指标 | 事件表、回放服务、评测页 | Observability ArchTests、事件收录判据用例 |
| S5（P2） | 延迟流式 + grounding 增强 + 三端打磨 + 画布交互增强（VueFlow 可选，独立评审） | 体验优化 | 前端 `pnpm gate` |

- 每阶段以 `./tools/gate.ps1`（发布前 `-Profile Full`）+ `pnpm lint && pnpm typecheck && pnpm test:unit` 为交付红线；新增测试工程由脚本自动发现。
- 沙箱/网络/SQL 阶段（S3a）为**安全评审闸门**，未签字不合并主干。
- S1 接口前置：节点端口与 `MudAdmin.AI` 适配器必须先于编排模块落地，否则模块只能引用 `MudAdmin.Application`/`MudAdmin.AI` 内部类型而违反 `InfrastructureBoundaryTests`；契约基线变更（`OrchestrationMode`/`Workflow` 与现有 `Mode` 区分）须经 `contract-gate.ps1 -UpdateBaseline` 并人工审查 diff。

---

## 14. 与 RAGFlow 借鉴对照

| RAGFlow 能力 | 本方案落点 | 落地方式 |
| --- | --- | --- |
| canvas DAG 编排 / compile / scheduler | FR-A | 原研轻量 DAG 执行器，DSL 与前端画布同源，不引 eino |
| ~40 组件（LLM/Agent/Retrieval/Switch/Loop/Parallel/Code/Message/Variable） | FR-A.6/A.5 | 节点组件复用现有能力端口 |
| `{{cpn@param}}` + Jinja2 变量模板 | FR-A.7 | 白名单变量替换 + 只读函数集（不追求图灵完备） |
| 检查点 + UserFillUp 中断恢复 | FR-B | `sys_ai_workflow_checkpoint` + 复用自动运行租约 |
| 8 provider 沙箱 + 产物收集 | FR-C | `ICodeExecutionSandbox` 多 provider，默认关闭 |
| Web 搜索 / 学术 / exesql | FR-D | `IAiToolSource` 新工具源 + `OutboundPolicyGuard` + SELECT-only |
| 15 模板 | FR-E | Seeding 内置 5+ 套（含编排图） |
| events/replay/fork/diff/metrics + evals | FR-F | `sys_ai_execution_event` + `ReplayService` + 评测集 |
| 延迟流式 + citation grounding | FR-G | Agent→Message 懒执行 + grounding 预算 |
| harness graph engine / Pregel / ADK | **不借鉴** | 本项目用 MAF，不造框架 |
| 多智能体专家路由 | **不借鉴** | 保持需求 05 §3.2 决定 |

### 与 PowerDistributionCostAudit（PDCA）借鉴对照

| PDCA 能力 | 本方案落点 | 落地方式 |
| --- | --- | --- |
| 数据库外置 DAG（definition/node/edge + edgeType + Condition + ConfigJson + Version） | FR-A.2/FR-A.3、§8 | 借鉴模型与版本追溯；节点身份改用 `nodeId`，后端编译校验为唯一权威 |
| 显式 fan_out/fan_in 边与汇合屏障 | FR-A.4、§7.1 | 借鉴屏障 + 幂等守卫语义，由原研 DAG 执行器实现 |
| `ExecutorDescriptor` 组件描述符注册表 | FR-A.11、§12 | 数据来源单一：驱动调色板、参数表单与后端参数校验 |
| VueFlow 三栏画布 + 拓扑深度自动布局 + 模板填充 | §12 | 借鉴交互与布局算法；仅 admin 依赖并走 catalog/边界门禁 |
| 运行实例绑定定义版本（`WorkflowInstance`） | FR-B.5、§8 | 运行记录固化 `workflow_dsl_hash` 与快照版本以便追溯/恢复校验 |
| 运行硬化（并发限流、心跳续约、超时取消、终结安全网、失败明细） | FR-A.9/A.12、FR-B.5、§7.1 | 复用 `AiAgentRuntime` 租约并补齐 `failedNodes` 与安全网 |
| MAF Workflows 作主图运行时 | **不引入** | 1.28 已有 superstep 检查点/RequestPort/子图，但无步级检查点、变量模板、Loop/Parallel 数组宏、节点级配额/失败策略与业务事件溯源，且重建依赖拓扑/Id 一致与类型名稳定（§18.1）；仅节点内用 MAF |
| 两套条件求值/未知默认放行、仅前端校验、硬编码兜底双轨 | **不借鉴** | 统一条件求解 + 编译期拒绝未知条件 + 单一编排来源 |
| 轮询式阶段暂停、`MafVersionDetector` 版本探测 | **不借鉴** | 挂起落检查点释放租约；依赖固定版本，不做运行时能力探测 |

---

## 15. 验收标准

- 一份 graph 智能体（深度研究模板）可从模板套用→发布体检通过→运行，时间线展示多节点执行，产出带引用报告。
- Loop 达到上限收敛不抛错、有部分结果；Parallel 输出顺序与输入严格对应。
- 执行到 `UserFillUp` 挂起、前端展示待填表单、提交后从检查点继续并成功完成；进程重启后可从最近检查点恢复（单飞不重复）。
- 代码沙箱默认关闭：未启用时 `Code` 节点/`execute_code` 工具均不可见；启用后执行无出网、超时受控、产物按白名单收集。
- Web 搜索/SQL 工具默认不授予任何角色；授权后经 `OutboundPolicyGuard`，越权/私网/非 SELECT 被拒。
- 回放：给定 runId 可确定性重放，换模型后工具结果冻结；fork/diff 输出差异；评测多模型打分并生成报告。
- config 模式全部既有回归用例逐字通过（零倒退）。
- 非法 DSL（未知分支条件、缺少 Begin、终态不可达、`fan_out/fan_in` 未配对、变量不可解析、环、同类型多实例缺失 `nodeId`）在保存/发布均被**后端**拒绝并给出"节点 id + 字段"定位；不存在"前端拦住、后端放行"或降级内置图执行。
- 同一图中两个同类型组件（如两个 `LLM` 节点）可保存并正常执行；分支门命中互斥；未知条件在编译期拒绝而非默认放行。
- `fan_in` 汇合等待全部上游后仅执行一次；并行分支部分失败按策略记录在 `failedNodes` 与时间线/事件中，不静默按成功继续。
- 检查点 `dsl_hash` 与运行绑定快照不一致时恢复被拒绝；挂起态不占用执行线程/租约，提交后显式恢复且单飞只推进一次。
- 画布调色板由后端组件描述符生成；布局坐标可持久化但不改变 `dsl_hash` 与执行语义。
- LLM 节点结构化输出：非流式调用可用（或流式收束后解析），非对象 schema 解包正确；空/非法 JSON 按有界次数修复重试并落 `failedNodes`；不宣称结构化输出可流式增量解析。
- Agent 节点：工具仅在单处声明且不重复（`Tools` 不双份）；推理档位启用时不发送 `Temperature`/`TopP`；并行分支各自独立 Agent/会话/工具/提案作用域；不使用 `FunctionInvokingChatClient.AdditionalTools` 作为工具入口；不使用 `UseProvidedChatClientAsIs` 关闭默认装饰。
- 流式与恢复：消费端断开/取消/超时的情况下流式节点不写检查点、不发 `node_finished`/完成事件；恢复按至少一次重跑且写动作/工具副作用不重复；流式与非流式用量聚合一致，供应商缺失用量时有回退与告警。
- 写动作：非自动模式下提案后运行挂起且下游不推进；重复提交确认/重复恢复不产生第二个提案、不重复执行；不使用 MAF `ToolApprovalAgent`/standing approval/`AllToolsAutoApprovalRule` 绕过提案与审计。
- 端口与边界：`modules/AiOrchestration` 不引用 `MudAdmin.AI`/`MudAdmin.Application`，所有能力经 Contracts 节点端口注入（`InfrastructureBoundaryTests` 绿）；`IAiChatClient` 整轮入口不被节点端口递归调用。
- 契约兼容：`Mode`（single/hierarchical）与 `OrchestrationMode`（config/graph）可分别序列化往返且校验互不干扰；`Workflow` 的 `schemaVersion`/未知参数/未知节点类型在保存、发布、恢复三处均被校验。
- 门禁全绿：`./tools/gate.ps1`、`pnpm gate`、ArchTests、ContractTests、SeedSmoke。

**本轮复检后的验收补充（事实登记见 §19.10）**：

- 宏级 `failFast:false` 必须真正生效：宏内子节点失败记录在 `failedNodes` 并继续执行其余条目（Loop 剩余轮次 / Parallel 其余项），仅宏整体收敛；宏声明与子节点自身声明叠加裁决，不再出现「参数存在但行为不变」。
- 挂起检查点必须携带宏迭代进度：续跑跳过本轮已完成子节点、不重跑已执行轮次；实测缺陷为同一写提案被确认 3 次（整段重跑所致）。
- 顶层与宏内的 Tool/Agent 写提案确认必须按提案主键幂等执行恰好一次：续跑恢复要经运行上下文的挂起明细取到原提案主键，禁止重放生成新提案或重复发起调用。
- token 与 `UsedNodes` 只按「输出对」口径单一落账：顶层合并与宏内合并不叠加增量口径，实测缺陷为 LLM(10/5) 被记成 20/10。

---

## 16. 风险与开放问题

| 编号 | 风险/问题 | 处置 |
| --- | --- | --- |
| R-1 | 编排引擎与 PRD-33"不引入并行编排路径"表述冲突 | 已在 §0.2 澄清：编排为"能力编排"独立模块，不替换对话主链；回填 PRD-33 说明 |
| R-2 | 画布编辑器前端工作量大 | 分期：S1 表单驱动 MVP，后续增强；复用 `views/workflow` 画布范式 |
| R-3 | 代码沙箱安全（逃逸/出网） | 默认关闭 + 独立安全域 + 生产仅隔离 provider + 安全双签字 |
| R-4 | 事件日志体量与成本 | append-only + 保留期清理 Job（沿用 `Retention`）；载荷字段级截断 |
| R-5 | 模板"后端化"与需求 05 FR-9.1/9.8（模板仅前端）冲突 | 一步到位重构，同步修订需求 05：模板改为 Seeding 内置 + 无运行时耦合端点 |
| R-6 | 变量模板引擎过度设计风险 | 明确"白名单变量 + 只读函数"，不开放表达式/脚本；未知变量保留并告警 |
| R-7 | 编排自由度带来治理复杂度（谁能建 graph、配额如何算） | graph 仍走同一配额/授权/审计；模板内置降低门槛；管理员可关闭 `Ai:Orchestration:Enabled` |
| R-8 | 画布依赖选型（VueFlow）新增前端依赖与体积 | 仅 admin 使用并按 catalog 登记，走边界/体积门禁；S1 定选型（VueFlow 或现有画布实现），不得引入 app 侧 |
| R-9 | 跨项目借鉴引入领域假设（PDCA 是固定 Executor 流程而非通用节点 DSL） | 仅借鉴持久化 DAG 模型、画布交互与运行硬化；不照搬 `ExecutorName` 身份、共享字符串键 payload、首尾节点推断与领域执行器清单 |
| R-10 | 与 MAF 版本演进耦合 | 不作主图运行时；MAF 限于节点内模型/Agent（当前 `Microsoft.Agents.AI` 1.28.0 固定版本），新增 `Microsoft.Agents.AI.Workflows` 引用须单独评审 |
| R-11 | MAF 1.28 实验性 API/行为变化（`MAAI001`/`MEAI001`、`ContinuationToken`、`CompactionProvider`、`AIContextProvider` 上下文构造） | 主链路仅用稳定 API；不采用实验特性与跨请求会话/续传；MAF 调用集中节点适配层并补契约测试（§18、附录 B） |
| R-12 | 现有端口与模块边界不匹配（`IAiChatClient` 为整轮入口、`IAiQuotaLedger` internal、`IAiModelRegistry`/`IAiContentMasker`/`IAiToolCatalog` 在 Application 层、`IAiToolInvoker` 不存在）及 `Mode`/`Orchestration` 命名冲突 | §7.1 明确新增 Contracts 节点端口与 `MudAdmin.AI` 适配器；S1 先行落地并由 `InfrastructureBoundaryTests`/契约测试守护 |
| R-13 | 节点至少一次执行导致副作用/提案重复（流式取消、进程重启、恢复重跑） | 检查点仅在节点完整成功后写；写动作以提案/幂等键去重；流式中断不落检查点；测试覆盖重复恢复与重复提案 |
| R-14 | 流式用量/结构化输出/工具循环的供应商差异与预算失控（FICC 迭代上限不可配、用量缺失、结构化仅非流式且非对象包装） | 用量按 `UsageContent` 聚合并回退估算；预算由 `GuardedAIFunction`/工具预算/节点超时兜底；结构化输出走非流式校验修复；不依赖 FICC 默认上限；发布体检核对模型能力（§18.3） |

---

## 17. PowerDistributionCostAudit（PDCA）借鉴评估详录

> 评估对象：`D:\Repos\PowerDistributionCostAudit` 的智能体工作流编排实现（后端 `PDCA.Agents`，前端 `views/system/workflow`）。评估结论已回灌到 §0.2、§0.4、FR-A/B、§7、§8、§12、§13、§15、§16；本节保留证据与判断依据。

### 17.1 对象实际形态

- **版本注记**：PDCA 使用 MAF Workflows 1.13.0；本地 MAF 源码标签 `dotnet-1.28.0` 已新增公开 `CheckpointManager`/`ICheckpointStore<JsonElement>`/`Resume*`/`RequestPort` 等能力（`ICheckpointManager` 仍为 internal），详见 §18.1。下节 N-1 中"无跨进程中断恢复"仅对 1.13 成立；1.28 仍不采用的原因是 superstep 粒度与拓扑/Id/类型名耦合，而非完全缺乏恢复能力。
- **持久化 DAG 模型**：`workflow_definitions`（`WorkflowType`、`ProjectType`、`CostStage`、`Version`、`IsActive`）+ `workflow_nodes`（`ExecutorName`、`IsRequired`、`SkipCondition`、`ConfigJson`、`SortOrder`、`PositionX/Y`）+ `workflow_edges`（`EdgeType=sequential|fan_out|fan_in`、`Condition`、`SortOrder`）；默认定义为 `WorkflowDefinitionDefaults.StandardAudit/StandardReview`（C# 种子）。
- **构图与执行**：`DynamicAuditWorkflowFactory` 从 DB 读定义后用 `Microsoft.Agents.AI.Workflows` 1.13.0 的 `WorkflowBuilder` 构图（`AddFanOutEdge`、`AddFanInBarrierEdge`、条件重载 `AddEdge<ExecutorResult>(from, to, condition, label)`、`WithOutputFrom`）；低版本降级为多条 `AddEdge` + 共享计数器汇合；`WorkflowExecutionAdapter` 封装 `InProcessExecution.RunAsync<string>` 并归一化 `WorkflowOutputEvent` / `ExecutorFailedEvent`。无定义或构建失败时回退硬编码 `AuditWorkflowFactory`（`UsedFallback=true`）。
- **运行宿主**：`WorkflowExecutionHost`（`BackgroundService`）以 MQ 优先、DB 队列降级收任务，`SemaphoreSlim` 并发限流（支持配置热更新）、链接 CTS 超时/停机取消、`HeartbeatManager` 续约防回收误判、`WorkflowFinalizer` 持久化结果与学习闭环；返回后若任务仍处中间态触发"终结安全网"标记失败；`WorkflowInstance` 记录 `DefinitionId/DefinitionVersion/UsedFallback/Status/EventCount`。
- **检查点与暂停**：`CheckpointManager` 是**阶段级业务检查点**（已完成阶段、各类 `Issues`、`OverallScore`、`AuditMode`、`SkippedPhases`、`FailedExecutors`）+ 分片结果表恢复；MAF 原生 Checkpoint 经其 PoC 判定不可对齐（①业务态与引擎态语义不同 ②无分片级语义 ③`ICheckpointManager` 为 internal ④自建宿主无消费者 ⑤迁移超预算），因此保留自建实现。阶段暂停用 `StagePauseHelper` 以 2s 轮询 `IStagePauseManager`，超时自动继续。
- **条件与路由**：边条件仅支持 `$status ==/!= 'failed'|'success'|'proceed'|'waiting'|'skipped'` 字符串匹配，**未知条件 `_ => true` 放行**；节点跳过/阶段条件另用 `ConditionExpressionParser`（JSON `and/or/not` AST），谓词是 8 个固定常量，未知谓词默认 `false`。两套求值互不复用。
- **前端画布**：`WorkflowDagEditor.vue` 用 VueFlow（`@vue-flow/core` + background/controls/minimap）三栏布局；左侧 `ExecutorPalette` 来自 `GET /api/workflow/executors`（`IExecutorRegistry` 的 `ExecutorDescriptor`）；右侧节点/边属性面板；按拓扑深度自动布局（重复实现两遍）；`validateDag` 检查环/孤立节点/必需 Executor/fan_in 入边数/重复 Executor（**仅前端**，后端 `WorkflowController` 创建/更新不校验）；支持"填充标准模板"；节点坐标在 `workflow_nodes` 持久化。
- **测试**：`PDCA.Agents.MafCompatibilityTests`（19 条契约测试固定 MAF 1.13 API 事实）、`DynamicAuditWorkflowFactoryTests`、`ConditionExpressionParserTests`、`AuditFanInExecutorTests`、`StagePauseHelperTests`、`ReviewWorkflowFactoryTests` 等。

### 17.2 可借鉴清单

| 编号 | 借鉴项 | PDCA 证据 | 本方案落地要求 |
| --- | --- | --- | --- |
| B-1 | DAG 外置定义模型与版本 | 三表 + `Version` + 节点 `ConfigJson` + 坐标；`WorkflowInstance` 绑定定义版本 | §8 模型、FR-A.2/A.3；快照冻结 + `workflow_dsl_hash`，布局不入语义哈希 |
| B-2 | 并行边语义与汇合屏障 | `EdgeType=fan_out/fan_in`；`AddFanInBarrierEdge` 替代多 `AddEdge` 修复提前触发；屏障后仍需幂等守卫防重复执行 | FR-A.4：显式边语义 + 屏障等待全部上游 + 汇合幂等只执行一次 |
| B-3 | 组件描述符驱动 UI 与校验 | `ExecutorDescriptor`/`IExecutorRegistry` 同时供调色板与 `ExecutorName` 校验 | FR-A.11：`IAiNodeComponentRegistry` 作为前后端单一来源（含 `paramSchema`） |
| B-4 | 画布交互与自动布局 | 三栏 + 拖拽/连线/属性面板 + 拓扑深度布局 + 模板填充 + 坐标持久化 | §12：沿用交互与算法；校验改为后端主导，避免双份实现漂移 |
| B-5 | 运行硬化 | 并发限流、心跳续约、超时链接 CTS、终结安全网、`FailedExecutors` 明细 | FR-A.9/A.12、FR-B.5、§7.1；`failedNodes` 进事件与时间线 |
| B-6 | 失败容忍与部分结果 | 阶段异常隔离，`PartialFailure` + `FailedExecutors` 落库 | FR-A.12：按节点 `failFast`/可跳过策略，**禁止静默吞错** |
| B-7 | 第三方 API 契约测试先行 | `MafCompatibilityTests` 固定 MAF 版本 API 事实，避免升级盲区 | 附录 B 增补：涉及 MAF/沙箱/外部 provider 封装处补契约测试 |

### 17.3 不借鉴清单（反向约束）

| 编号 | 不借鉴项 | 问题/根因 | 本方案约束 |
| --- | --- | --- | --- |
| N-1 | 用 MAF Workflows 当主图运行时 | PDCA（1.13）无公开步级检查点/跨进程中断恢复（1.28 已有 `CheckpointManager`/`Resume*`/`RequestPort`，但为 superstep 引擎态、重建依赖拓扑与 Id 一致，见 §18.1）；仍无数组并行子图宏/变量模板/延迟流式/事件溯源；1.10→1.11 `AddFanInBarrierEdge` 差异需 `MafVersionDetector` + 双路径 | 保持原研轻量 DAG 执行器；不引入 `Microsoft.Agents.AI.Workflows`；MAF 仅节点内使用并固定版本 |
| N-2 | 条件求值两套体系且未知默认放行 | 边条件字符串硬编码 + `_ => true`，未知条件静默走通；阶段 AST 未知默认 `false` 语义相反 | FR-A.3/FR-A.4：统一条件模型，编译期校验引用与类型，未知条件拒绝保存/发布 |
| N-3 | 节点身份 = 执行器名且禁止同类多实例 | UI 用 `usedExecutors` 禁止重复添加，无法在同一图放两个 `LLM` | FR-A.2：`nodeId` 身份，允许同类型多实例 |
| N-4 | 首尾节点按 `SortOrder` 首尾推断 | `sortedNodes[0]` / `[^1]` 推断起点/终点，重排即变语义 | FR-A.3：显式 `Begin` 与终态可达性校验 |
| N-5 | 共享状态放 Scoped `ConcurrentDictionary` + 字符串键 | `IWorkflowPayloadCache` 存强类型 `WorkflowPayload` 与 `{taskId}:FullDataAudit` 等字符串键，`bool` 需转 `"true"/"false"`，无法跨进程恢复 | §8/FR-B.1：`CanvasState` 显式 schema JSON 化落检查点，不使用隐式共享缓存 |
| N-6 | 仅前端校验 + 后端跳过坏边 + 硬编码兜底双轨 | 后端遇到未解析节点/边仅告警跳过；`EnableDynamicDag` 关闭或 DB 缺失即回退硬编码图（`UsedFallback`）；"配置缺失"依赖日志发现 | FR-A.3/§9.1：后端唯一编译校验，非法即拒；坚持发布快照单一编排来源，不设硬编码兜底图 |
| N-7 | 轮询式暂停 + 超时自动继续 | `StagePauseHelper` 2s 轮询且超时自动解除暂停 | FR-B.2/B.3：落检查点转入 `WaitingForUser` 并释放租约，显式提交恢复，禁止轮询与超时自动继续 |
| N-8 | 版本探测 + 运行时降级分量 | `MafVersionDetector` 探测 API 可用性并保留两条构图路径 | §10/附录 B：依赖版本固定、构建期验证；不做运行时能力探测分支 |
| N-9 | 无 Loop/Parallel 宏、变量模板、事件溯源/Replay | 图模型仅支持静态拓扑 + 固定条件；无 `{{nodeId@param}}` 模板、无事件日志/回放/评测 | 保留 FR-A.5/A.7、FR-F，不由 PDCA 方案降格 |

### 17.4 总结

PDCA 证明了三件事可工程化落地：**数据库外置 DAG 定义与版本绑定**、**显式 fan_out/fan_in 屏障 + 幂等守卫**、**描述符驱动的三栏画布与自动布局**；同时用实际踩坑反证了本方案若干关键取舍的必要性：步级检查点必须自研且独立于 MAF 引擎态、条件求值必须统一并在编译期拒绝未知项、后端必须是唯一校验权威且不设兜底双轨、中断必须真挂起而非轮询。因此本方案**借鉴其模型/交互/运行硬化，不复用其 MAF Workflows 执行栈与领域执行器注册方式**，其余能力仍以 RAGFlow 参照与本方案 FR 为准。

---

## 18. 技术可行性核查：MAF 1.28.0 源码与实现坑位

> 核查对象：`D:\Repos\agent-framework` 的 `dotnet-1.28.0` 标签（当前 `main` 为 1.29.0 开发线；MudAdmin backend CPM 使用 `Microsoft.Agents.AI` 1.28.0、net10 下 `Microsoft.Extensions.AI` 10.11.1 / net11 下 11.0.1；`Microsoft.Agents.AI.Workflows` 1.28.0 仅登记在 CPM、未被任何 csproj 引用）。以下源码路径相对该仓库 `dotnet/src/`。本节结论已回灌到 §0.2、§0.5、FR-A/B/G、§7、§8、§9、§13、§15、§16。

### 18.1 源码核查要点与 PRD 可行性判定

| 核查点 | MAF 1.28.0 源码事实 | 可行性判定与落点 |
| --- | --- | --- |
| Agent/LLM 节点主入口 | `Microsoft.Agents.AI.Abstractions/AIAgent.cs` 提供 `RunAsync`/`RunStreamingAsync`/`CreateSessionAsync`/`SerializeSessionAsync`/`DeserializeSessionAsync`；`Microsoft.Agents.AI/ChatClient/ChatClientAgent.cs` 经 `ChatClientExtensions.WithDefaultAgentMiddleware` 默认装配 `ApprovalResponseBindingChatClient → ApprovalNotRequiredFunctionBypassingChatClient → FunctionInvokingChatClient → [MessageInjectingChatClient] → [PerServiceCallChatHistoryPersistingChatClient] → DeferredOpenTelemetryChatClient → leaf`；`ChatClientAgentOptions.UseProvidedChatClientAsIs=true` 会关闭全部默认装饰 | **可行**；只在 `MudAdmin.AI` 节点适配器内使用，保持默认管线（不设 `UseProvidedChatClientAsIs`），FR-A.6/A.8、§7.1 |
| 工具循环与预算 | 默认管线的 `FunctionInvokingChatClient` 自动执行工具调用循环；`ChatClientAgentOptions` **不暴露** `MaximumIterationsPerRequest`（仅 Harness 的 `HarnessAgentOptions` 有该配置）；`FunctionInvocationDelegatingAgentBuilderExtensions.Use(callback)` 的函数中间件只包裹 `ChatOptions.Tools`，源码注释明确 `FunctionInvokingChatClient.AdditionalTools` **不经过**该回调；`FunctionInvocationDelegatingAgent` 要求内层 agent 存在 FICC | **有条件可行**：复用既有 `GuardedAIFunction`/`AiTurnToolBudget` + 节点墙钟超时；**不依赖** FICC 默认迭代上限；**不使用** `AdditionalTools` 作为工具入口；FR-A.6/A.9、§18.3 P-8/P-12 |
| `ChatOptions` 合并 | `ChatClientAgent.CreateConfiguredChatOptions`：运行期选项覆盖 agent 默认值；`Instructions` 拼接；**`Tools` 拼接（并集）**；`ChatClientAgentRunOptions` 文档也注明集合类型为 union；`AgentRunOptions.ResponseFormat` 覆盖 agent 选项 | 工具只能在一处声明（agent 或 run 二选一），否则重复声明；推理档位启用时清空 `Temperature`/`TopP`（现有 `AiAgentFactory` 已如此）；§18.3 P-1 |
| 结构化输出 | `AIAgentStructuredOutput.cs` 的 `RunAsync<T>` 设置 `ChatResponseFormat.ForJsonSchema<T>`，非对象 schema 经 `StructuredOutputSchemaUtilities.WrapNonObjectSchema` 包装并标记 `IsWrappedInObject`；**不存在** `RunStreamingAsync<T>`；`AgentResponse{T}.Result` 读取 `Text`、解包后反序列化，空文本/非 JSON 抛 `InvalidOperationException`/`JsonException`，NET 下只取首个顶层对象 | **有条件可行**：LLM 节点结构化输出走非流式或流式收束后解析；必须做结果校验与有界修复重试；发布体检核对模型能力；FR-A.6/A.9、§18.3 P-3 |
| 流式更新与用量 | `AgentResponseUpdate` 有 `Contents`/`Text`/`FinishReason`/`ContinuationToken`，**无 `Usage` 属性**；流式用量以 `UsageContent` 出现在 `Contents` 中（`AgentResponse.ToAgentResponseUpdates()` 也以 `UsageContent` 附带；非流式 `AgentResponse.Usage` 可取）；现有 `AiModelTurnRunner.IterateAsync` 已归一化 `FunctionCallContent`/`FunctionResultContent`/`UsageContent`，`AiTurnEngine` 用 `TokenUsage.Add` 累加 | **可行但需适配**：流式用量按 `UsageContent` 聚合（供应商可能缺失 → 回退估算并告警）；FR-A.9、FR-G.1、§18.3 P-4 |
| 流式会话/取消语义 | `AIAgent.RunStreamingAsync` 在每次 `yield` 后恢复 `CurrentRunContext`；`ChatClientAgent.RunCoreStreamingAsync` 仅在流枚举**完整结束**后调用 `NotifyProvidersOfNewMessagesAtEndOfRunAsync`；消费端提前 `break`/dispose 时 `finally` 释放内层枚举器但不通知 provider（默认不落会话历史）；`ChatHistoryProvider.InvokedCoreAsync` 在 `InvokeException != null` 时跳过存储；`AgentRunOptions.ContinuationToken` 标注 `[Experimental(MEAI001)]`，`AllowBackgroundResponses` 依赖会话与服务端支持 | **约束**：节点完成/检查点只在流收束且成功提交后写入；取消/断开视为未完成并至少一次重跑；不把 MAF 会话历史当业务状态；不依赖背景响应续传；FR-A.4/FR-B.1/B.2/FR-G.1、§18.3 P-2/P-5 |
| 会话与上下文 Provider | `ChatClientAgentSession`/`AgentSessionStateBag` 可序列化，但 `StateBag` 序列化值不携带类型元数据（读取依赖 provider 传入的 `JsonSerializerOptions`）；默认 `InMemoryChatHistoryProvider` 把全部消息存入 `StateBag`；`ChatClientAgent` 构造期 `ValidateAndCollectStateKeys` 对重复 `StateKeys` 直接抛异常；`AgentSession` 文档声明 session 可能不可跨不同 agent 复用；`CompactionProvider`/`CompactionStrategy` 与 `AIContextProvider` 的 `InvokingContext`/`InvokedContext` 构造标注 `[Experimental(MAAI001)]` | **不采用** MAF 会话/Provider 跨节点持久化与 `CompactionProvider`；节点原子执行，上下文由 `CanvasState` + 既有 `AiHistoryAssembler` 装配；FR-B.8、§18.3 P-5/P-11 |
| 工具审批/HITL | `ApprovalRequiredAIFunction` + `ApprovalResponseBindingChatClient` 要求审批响应匹配当前 `AgentSession` 记录的请求（文档明确 host 必须跨请求持久化 session）；`ToolApprovalAgent` 为公开稳定中间件，但 standing approval 规则存 session 且文档警示同名工具误匹配/会话复用风险，自动审批循环上限默认 40；`ContinuationToken` 为实验 API | **不采用为主机制**：图级挂起 + 既有提案/审计机制（FR-B.2/B.4）；**禁止** `AllToolsAutoApprovalRule`/standing approval 绕过写动作确认；若未来使用须持久化 session 并隔离实验 API 告警；§18.3 P-6/P-7 |
| MAF 增强点 | `AIAgentBuilder.Use`（函数调用中间件）可用于工具调用拦截/指标/故障注入/回放冻结（仅覆盖 agent/run 的 `ChatOptions.Tools`）；`AIAgentExtensions.AsAIFunction` 可把 agent 包装为工具（子智能体工具的可选实现）；`AIAgentBuilder` 仅装饰 Run/RunStreaming | 节点适配器内按需使用；模型调用级回放须在节点端口/ChatClient 层拦截，不能只靠函数中间件；§9.3、§18.3 P-15 |
| Workflows 1.28 | `WorkflowBuilder.cs` 支持 `AddFanOutEdge`/`AddFanInBarrierEdge`/条件 `AddEdge<T>(..., idempotent)`/`BindExecutor`/`Build(validateOrphans)`（校验未绑定与不可达，**不校验环**）；`InProcessExecution.cs` 提供带 `CheckpointManager` 的 `RunAsync`/`RunStreamingAsync`/`ResumeAsync`/`ResumeStreamingAsync`；`CheckpointManager.cs` 为公开门面（`CreateInMemory`/`CreateJson(ICheckpointStore<JsonElement>)`/`GetLatestCheckpointAsync`），`Checkpointing/ICheckpointManager.cs` **仍 internal**，`ICheckpointStore<T>` 公开；`Checkpointing/JsonMarshaller.cs` 依赖 `JsonSerializerOptions` 类型信息，`TypeId` 含程序集名与类型名；官方样例 `samples/03-workflows/Checkpoint/CheckpointAndRehydrate/Program.cs` 明确检查点按 **superstep** 自动创建、rehydrate 新实例要求拓扑/Executor Id（agent 还要求 `ChatClientAgentOptions.Id`/`Name`）一致；`CheckpointResumeTests.cs` 显示恢复后 pending `RequestPort` 会**重发**，须 `SendResponseAsync(request.CreateResponse(...))`；`StreamingRun.cs` 暴露 `RunStatus.PendingRequests` 与 `WatchStreamAsync(blockOnPendingRequest)`；测试 `CheckpointParentTests.cs` 用 A→B→A 证明环可运行，但无内置最大步数上限；`AgentResponseUpdateEvent.cs` 可承载 agent 更新事件 | **不作主图运行时**（理由见 §0.2.3）：checkpoint 为 superstep 引擎态 blob、重建依赖拓扑/Id/类型名，且缺变量模板/Loop·Parallel 数组宏/节点级配额与失败策略/事件溯源；仅借鉴 fan-in 屏障/`idempotent` 语义、pending-request 重放模式、稳定节点标识约束；§18.3 P-12 |
| 版本/实验性 | 本地 `main` 已到 1.29.0，核查以 `dotnet-1.28.0` 标签为准；MAF 1.28 包资产面向 net10.0 及以下（net11.0 目标按兼容资产解析）；`MAAI001`/`MEAI001` 标注的实验面需编译期抑制 | 以 1.28.0 契约测试锁定 API 事实并在 net10/net11 双 TFM 验证；主链路不使用实验 API；§18.3 P-13 |

### 18.2 与现有代码能力的边界核查（MudAdmin.Net 现状）

| 现状事实（后端源码） | 对 PRD 的影响 |
| --- | --- |
| `IAiChatClient`/`IAiChatStreamClient` 位于 `MudAdmin.Api.Contracts/Ai/AiChatPorts.cs`，但唯一实现 `AiChatTurnService` 是整轮对话入口（触发完整 `AiTurnEngine`：历史/会话落库/推荐/SSE/预扣/降级） | 不能直接当"LLM/Agent 节点调用端口"；PRD 改为新增节点级 `IAiNodeModelInvoker`/`IAiNodeAgentRunner` 端口并在 `MudAdmin.AI` 实现 |
| `IAiModelRegistry`、`IAiContentMasker`、`IAiToolCatalog` 在 `MudAdmin.Application/Ai/Ports`（非 Contracts，模块不可引用）；`IAiQuotaLedger`、`AiAgentFactory`、`AiModelTurnRunner`、`AiTurnToolsetBuilder`、`GuardedAIFunction` 为 `MudAdmin.AI` internal | PRD §7.1 已改为 Contracts 新增节点端口 + `MudAdmin.AI` 适配器；S1 必须先落端口/适配器 |
| `IAiToolInvoker` 不存在；`IKnowledgeRetriever` 已存在于 Contracts；`IExecutionEventStore` 待新增 | 端口清单按实际校正 |
| `AiAgentContracts.cs` 已有 `Mode ∈ {single, hierarchical}`、`AiAgentModes` 与 `AiAgentOrchestrationConfig(MaxMessages/MaxContextChars/SubAgentIds/MaxReferenceDepth)`，且所有契约 record 标 `[JsonUnmappedMemberHandling(Disallow)]`；Normalizer/Publish 规则/契约黄金快照均依赖 `Mode` | 新增 `OrchestrationMode ∈ {config, graph}` 必须与 `Mode` 命名隔离（不得复用），同步 Schema/Normalizer/Publish/契约基线/前端；`Workflow` 的节点参数需可扩展 JSON 以降低组件演进对契约的破坏 |
| `AiModelTurnRunner` 流式归一化已处理 `UsageContent`/`FunctionCallContent`/`FunctionResultContent`/推理增量；`AiTurnEngine` 已累加 `AiModelUsage` | 节点适配器可复用现有归一化与用量累加口径，不需要再造 MAF 事件映射 |
| `AiChatTurnService`/`AiTurnEngine` 位于 `MudAdmin.AI`，不能引用 `modules/AiOrchestration`；框架/核心程序集也不应引用模块 | graph 入口分流经 Contracts 新增 `IAiOrchestrationRunner`（模块实现、适配器/宿主按接口调用），避免双向程序集耦合 |

### 18.3 实现坑位清单（按影响排序）

| 编号 | 坑 | 触发/后果 | 强制约束与验证 |
| --- | --- | --- | --- |
| P-1 | `ChatOptions` 合并导致工具重复 | 同时把工具放 `ChatClientAgentOptions.ChatOptions.Tools` 与 `ChatClientAgentRunOptions.ChatOptions.Tools`，MAF 取并集 → 同一工具声明两份，模型重复调用/授权异常 | 工具只在一处声明；单测断言传给模型的 `Tools` 数量；推理档位启用时 `Temperature`/`TopP` 必须为 null |
| P-2 | 流式提前收束/断流不落会话且不可续传 | 消费端 `break`/断开/取消时 `ChatClientAgent` 不通知 provider、不持久化历史；恢复只能整节点重跑；`ContinuationToken`/背景响应为实验 API 且依赖 provider/session | 流正常收束才写节点输出/检查点/完成事件；取消/断开记节点未完成并至少一次重跑；写副作用幂等；测试模拟中途取消与重连 |
| P-3 | 结构化输出限制 | `RunAsync<T>` 无流式版本；非对象 schema 被包装；空/非 JSON 抛异常；仅取首个顶层对象；部分供应商忽略 `ResponseFormat` | LLM 节点 JSON 输出走非流式（或流收束后解析）；解析/校验失败有界重试并落失败节点；覆盖包装/非法 JSON 测试 |
| P-4 | 流式用量缺省与预算执行 | `AgentResponseUpdate` 无 `Usage`；供应商可能不上报 `UsageContent`；取消在途调用只能尽力而为，可能已产生部分用量 | 聚合 `UsageContent`；缺失时按既有 token 估算回退并告警；预算由工具预算/节点超时兜底；用量与失败节点关联记录 |
| P-5 | 把 MAF `AgentSession` 当检查点持久化 | `StateBag` 值无类型元数据，跨版本/跨 agent 复用脆弱；`InMemoryChatHistoryProvider` 无限累积全部消息；重复 `StateKeys` 构造即抛 | 节点原子执行、检查点只存 `CanvasState`；不启用 session 持久化/MAF Provider；若将来确需续会话另立 ADR 并做版本化与冲突校验 |
| P-6 | 审批绑定依赖会话且实验 | `ApprovalResponseBindingChatClient` 要求响应绑定到当前 session 记录的原请求，host 不持久化 session 则审批无效；`ContinuationToken` 实验；`ToolApprovalAgent` standing rules 有同名工具误匹配风险 | 图级 HITL 由检查点驱动；写动作复用现有提案/审计；禁止 `AllToolsAutoApprovalRule` 与 standing approval；若使用 MAF 审批须持久化 session 并显式豁免实验告警 |
| P-7 | Agent 内写动作提案与节点完成边界 | Agent 运行内工具只建 Pending 提案、尚未执行副作用；若节点照常完成并推进下游，会产生"未执行却已通过"的错流程；恢复重跑可能重复建提案 | Agent/Tool 节点探测到 Pending 提案即挂起（不推进下游）；确认后按提案/幂等键只执行一次；重复恢复不重复建单；测试覆盖 Agent 提案、确认、重放 |
| P-8 | 工具循环失控 | `ChatClientAgentOptions` 无 FICC 最大迭代配置；仅 Harness 暴露；不配置时模型可无限请求工具直至供应商/超时上限 | 复用 `GuardedAIFunction` + `AiTurnToolBudget` + 节点墙钟超时/取消；不新增另一套预算；测试循环工具触发预算耗尽收敛 |
| P-9 | 函数中间件覆盖范围 | `AIAgentBuilder.Use(callback)` 只对 `ChatOptions.Tools` 生效；`FunctionInvokingChatClient.AdditionalTools` 不经过回调（源码明确警示不能用于授权/护栏） | 不使用 `AdditionalTools`；工具护栏由统一包装器保证；若用中间件做回放冻结/指标须补测试证明覆盖所有工具入口 |
| P-10 | 并行分支共享可变作用域 | 工具闭包/提案状态/Session 若跨分支共享，并发扇出下串扰、提案互相挤占；流式 wrapper 会重置 `AIAgent.CurrentRunContext` | 每次节点执行新建 agent 与工具作用域；提案按运行级协调；`CanvasState` 合并加锁或采用单写者；并行分支测试验证隔离 |
| P-11 | MAF 历史/压缩实验 API | `CompactionProvider`/`CompactionStrategy` 与上下文构造标注 `[Experimental(MAAI001)]`，且依赖会话 StateBag 与唯一 StateKeys | 不启用；历史窗口复用既有 `AiHistoryAssembler`/token 预算；节点历史显式从 `CanvasState`/会话上下文装配 |
| P-12 | 误用 Workflows 引擎检查点 | superstep 检查点非逐节点；并行分支共享检查点；重建需拓扑/Executor/Agent Id 一致；`TypeId` 含程序集/类型名，重构改签名/类型名或版本升级会破坏历史 checkpoint；`ICheckpointManager` internal；无内置最大步数 | 不作主图运行时；自研步级业务检查点 + `dsl_hash`/schema/compiler 版本校验；若未来评估引入，须 pin 版本 + 稳定节点/Executor Id + DB `ICheckpointStore<JsonElement>` + 自有游标与兼容测试 |
| P-13 | 契约与快照演进 | 契约 `Disallow`：加字段漏改 Normalizer/Schema/前端会导致反序列化/发布失败；`Workflow` 增大发布快照体积；`Mode` 与 `OrchestrationMode` 语义混淆 | 新增字段同步 Schema/Normalizer/SubAgentPublishRule/契约基线与前端；快照/编译产物按 `(agentVersionId, schemaVersion, compilerVersion, dslHash)` 缓存；测试 `Mode`/`OrchestrationMode` 隔离与 golden 快照 |
| P-14 | 端口与模块边界不匹配 | 模块引用 `MudAdmin.Application`/`MudAdmin.AI` 内部类型会触发 `InfrastructureBoundaryTests`；直接调 `IAiChatClient` 会递归跑整轮对话并产生双份用量/会话；`MudAdmin.AI` 反向引用模块也会触发 `DependencyTests` | 先落 Contracts 节点端口与 `MudAdmin.AI` 适配器；节点端口禁止调用 `IAiChatClient`；graph 入口分流经 Contracts `IAiOrchestrationRunner`；边界测试与端口契约测试守护 |
| P-15 | `AiTurnEngine` 不可整轮复用 | `AiTurnEngine` 绑定会话落库、SSE sink、推荐追问、严格无命中与预扣回滚，作为单节点调用会重复副作用且难组合 | 只提取复用 `AiAgentFactory`/`AiModelTurnRunner`/`AiTurnToolsetBuilder`/`GuardedAIFunction`/配额与掩码；回放通过节点端口覆写而非复用整轮引擎 |
| P-16 | 流式阶段语义与延迟渲染 | 同一 `RunStreamingAsync` 会混合工具调用/结果、推理、中间文本与最终文本；直接透传会把工具阶段文本当最终答案；Message 模板可能不支持增量重绘 | 按既有 `AiModelTurnRunner` 事件分类映射 phase/text/reasoning/usage；Message 仅对最终文本增量和/或前缀稳定模板渲染；补充 scripted 更新流测试（工具前后文本、reasoning、usage、取消） |
| P-17 | 取消/超时/租约与副作用一致性 | 超时取消后上游可能已执行部分工具/写入；恢复重跑若直接重复执行会导致重复副作用；停止时后台任务未及时释放占租约 | 节点超时用链接 CTS 并等待枚举器释放；写动作以提案/幂等键并记录"已提交"事实；检查点只在完整成功后写；终结安全网扫描中间态 |

### 18.4 结论

- PRD 主路线（**自研轻量 DAG 执行器 + 新增 Contracts 节点端口 + `MudAdmin.AI` 内复用 MAF 单节点能力**）在 MAF 1.28.0 上**技术可行**，但必须按 §18.3 落实约束，且不要依赖 MAF Workflows、实验性审批/续传/压缩 API 或默认 FICC 迭代上限。
- 修订已落到：§0.2/§0.5（决策与摘要）、FR-A.1~A.11/FR-B.1~B.8/FR-G.1（能力与语义约束）、§7.1/§7.2/§7.4（端口、执行与恢复语义）、§8/§9（schema/compiler 版本与契约）、§12/§13（前端与前置接口）、§15/§16（验收与风险）。

---

## 19. 实施记录（S1 ~ S5 与验收复检修复批）

> 本节为实施过程的事实登记，用于消除正文口径与实际交付的偏差；未注明的章节仍为需求/设计口径。

### 19.1 「表单驱动编辑器 MVP」的实际补齐阶段

正文 §12/§13 把「表单驱动节点/边编辑 MVP（左侧节点列表 + 右侧属性面板 + 拓扑校验回显）」列为 S1 交付物，但 S1 实际只交付后端编排底座（DSL/编译器/组件描述符/执行器/检查点）；该前端 MVP 由 **S2-6** 补齐：

- `frontend/packages/contracts/src/ai/orchestration.ts`：`AiWorkflowDsl`/`Node`/`Edge`/`Variable`/`Layout`、组件描述符与编译结果 DTO（禁止运行时常量）。
- `frontend/admin/src/api/ai/orchestration.ts`：组件清单、编译、模板列表/详情/apply 端点封装。
- `frontend/admin/src/views/ai/agent/composables/workflow-param-schema.ts`：`paramSchema` → 渲染元数据（只驱动展示，不做校验）。
- `frontend/admin/src/views/ai/agent/composables/use-workflow-editor.ts`：单一编辑状态直写 `form.workflow`，承载调色板分组、节点增删改、边编辑、变量只读与编译回显。
- `AgentOrchestrationTab.vue` + `AgentWorkflowParams.vue`：左栏节点列表 + 右栏属性面板；参数控件按 `paramSchema` 类型渲染（数组走 tags 选择、对象走 JSON 文本域、数值/字符串走既有表单控件）。
- 模板来源已唯一切后端种子：删除 `frontend/admin/src/views/ai/agent/agent-templates.ts` 及其测试；套用链为 `POST ai/orchestration/templates/{templateKey}/apply` → 预填载荷（DSL 在 `configJson` 内）→ 既有 `POST ai/agent/draft`，服务端不落库；`graph` 模板套用后自动切到编排页。
- 画布交互（拖拽/连线/自动布局/VueFlow）仍未实施，符合 §12 的分期口径，不因本次补齐视为完成。

### 19.2 graph 保存/发布校验口径

graph 模式新增「`workflow` 非空」前置校验，错误挂在表单字段 `orchestrationMode` 上，i18n key 为 `pages.ai.agent.workflowRequired`；该校验只保证「可进入编译」，语义合法性仍以 `POST ai/orchestration/compile` 的后端编译结果为唯一权威（与 §9.1 一致）。保存/发布链路复用 S2-4 的 `IAiWorkflowCompilePort` 口径，前端只做必填/孤立即时镜像，不复制编译规则。

### 19.3 门禁结论

前端侧 `pnpm check`、`pnpm test:gates`（74/74）、admin typecheck、定向 eslint、admin 全量单测（1146 用例）均绿，foundation i18n zh/en 键集相等。`pnpm build:admin` 被两个非本会话改动的既有文件阻断（`views/workflow/components/designer/mimic/components/DesignerOverlays.vue`、`packages/ai/src/views/components/ai-dialog-overlays.vue` 多根节点触发 `vite:check-transition`），已确认为基线问题；该问题已在 S5 全量门禁前修复（`display: contents` 单根容器），详见 §19.9。

### 19.4 需求基线修订（S2-7）

`docs/需求说明-05-AI.md` 的 FR-9.1/FR-9.8 已按 FR-E.5 完成修订：FR-9.1 的 L3 由「仅前端示例，不入库、不被引用」改为「后端 Seeding 声明的固定主键 + 稳定模板键为唯一事实来源，经模板端点套用为草稿、服务端不落库、不参与运行」；FR-9.8 由原「三条起步模板 + 只预填表单」改为「后端种子内置 5 套 graph 编排模板（深度研究/结构化数据抽取/报告生成/智能客服工单/Text2SQL 问数），套用后进入编排图编辑页」，原有质量要点（引用优先、证据不足明说、结构化抽取 JSON/null、客服边界与转人工）随对应模板保留。同步修正文中「三层提示词模型」措辞为「内置模板」。

### 19.5 验证结论（S2-8）

新增端点行为测试 `backend/tests/MudAdmin.IntegrationTests/Ai/AiOrchestrationTemplateEndpointTests.cs`，采用控制器直调 + 真实 SQLite 映射（本机 Redis 未开放，不依赖 HTTP/SSE 链路），覆盖：列表按主键升序与 `canvasCategory` 过滤、详情下发完整 DSL 且缺失键失败、apply 归一化替换占位知识库 ID（deep-research 双路检索节点各自替换为去重升序结果 `[7,42]`）且不落库（套用前后表行数一致）、自定义字段覆盖与空请求回退模板值、路由 `ai/orchestration/templates` 与三个动作的权限码 `ai:template:list`；实测 5/5 通过。

种子与发布规则复用既有覆盖并补工具链实测：`AiOrchestrationInstallSeedContributorTests` 已覆盖幂等/漂移/不触碰非内置行；graph 模板的发布校验由 `AiAgentPublishSplitTests` 覆盖；`tools/SeedSmoke` 实测两遍种子第二遍零变更（幂等通过），`tools/SeedDiff` 只读对账退出码 0（与代码声明一致）。两个工具此前因基础设施拆分残留 `using MudAdmin.Install;` 编译失败，且缺少 SQLitePCL provider 初始化报 `You need to call SQLitePCL.raw.SetProvider()`；已删除残留 using 并补 `Microsoft.Data.Sqlite` 包引用后恢复可用。

### 19.6 实施记录（S3a 工具源扩展独立先行）

S3a 按 v1.3-R-6 先行落地，与图引擎解耦：出站目标新增 `Outbound:AiWebSearch`（`Disabled`/`PublicOnly`/`AllowList`，默认 `Disabled`），Web 搜索经 `IAiWebSearchProvider` + `web_search`/`web_fetch` 两个工具源接入既有 `IAiToolSource` 体系；Text2SQL 经 `sys_ai_data_source` 实体与仓储 + `IAiSqlQueryService` + `query_sql` 工具源接入，仅允许 SELECT（词法门、服务层 `ReadOnly` 硬门禁、数据库账号权限三层防线），网络型数据源一律经 `PublicAddressGuard` 公网校验；代码执行经 `ICodeExecutionSandbox` 端口与 `local` provider（一次性临时目录 + 独立进程 + 超时杀进程树 + 并发闸门 + 产物白名单），`Ai:Sandbox:Enabled=false` 时 Code 节点编译期拒绝（`SANDBOX_DISABLED`）、工具源不可见。三类结果统一脱敏、截断并携带「数据非指令」声明，`RequiresGrant=true` 且默认不授予。

测试驱动的开发中暴露并修复了两处实现缺陷：其一，`SandboxToolSource` 运行期分支未按快照裁剪真实函数（其余来源均已裁剪），导致授权快照之外的工具仍可能被挂载；其二，`LocalCodeExecutionSandbox` 并发信号量初始容量写死为 1 且每次进入前无条件补齐槽位，造成 `SemaphoreFullException` 且并发上限失效，现改为「容量固定 8、构造时开放配置槽位、仅在上调时扩容」。

门禁结论（net10.0 全量 / net11.0 构建）：UnitTests 3279 通过、2 个显式跳过（OCR/版面模型基线用例）；`MudAdmin.Modules.AiOrchestration.Tests` 120 通过（含 Code 节点编译拒绝矩阵与 execute_code 运行回传用例）；ArchTests 288 通过（`OutboundPolicyArchitectureTests` 保持白名单唯一判定点口径）；ContractTests 181 通过；`AiOrchestrationTemplateEndpointTests` 5 通过。AI 工程在 net11.0 构建 0 错误，仅存 4 个历史告警（CS9113、CA1873、CA1859×2），非本次引入。安全审计与双签字仍为合并主干前的独立闸门，不在本阶段结论内。

### 19.7 实施记录（S3b 子图宏与分支门）

S3b 在 S1 执行器之上落地 Loop/Parallel 子图宏与 Switch/Categorize/Scored 分支门。契约层 `AiWorkflowNode` 增 `parentId`（语义哈希同步覆盖），注册表为宏与三门补参数 schema（Loop：iterations/while/itemsTemplate/maxIterations/failFast；Parallel：itemsTemplate 必填/maxConcurrency/failFast；三门：source/text/score + failOnNoMatch）。编译器把作用域校验从平坦图拆分为「顶层 + 宏子图」两层：子图要求入口唯一且必须有出边、出口≥1、全部可达、无 fan_out/fan_in、子节点不得声明 terminal，Loop 必须携带终止条件（iterations/itemsTemplate/while 至少其一）且 maxIterations 不超过部署上限，分支门出边必须全为 branch、无条件默认边≤1、条件走短语法（`eq`/`kw`/`band`，左闭右开），顶层仍按分层 Kahn 拒环。运行期画布新增宏作用域（item/index 每轮注入、宏结束清空、随检查点持久化），Loop 采用 do-while 单张递进画布实现有界迭代，达上限时登记 `LOOP_MAX_ITERATIONS` 并收敛 `NeedsAttention`、保留部分结果不抛错；Parallel 逐项克隆画布 + `SemaphoreSlim(maxConcurrency)`（1~32）限流 + 按输入索引保序合并；宏内人工挂起以宏节点为检查点载体，续跑时仅首轮跳过已完成子节点、载荷透传给真实被挂起节点。

测试驱动共暴露并修复四个实现缺陷：其一，`AiCompiledNode` 构建路径漏传 `ParentId`，导致任何宏在运行期直接抛「宏子图结构非法」；其二，顶层调度器未过滤 `parentId` 非空的子节点，子节点被当顶层节点重复调度（表现为模板未渲染、宏摘要为空、并发限流失效）；其三，取值解析器在无选择器分支不回退宏作用域，`{{item}}`/`{{index}}` 裸引用不渲染；其四，子图 pass 未把子节点输出回写画布，宏摘要、下游 `{{子节点.字段}}` 引用与续跑完成集合均缺失，且并行合并与输出落账存在 token 重复累计。

门禁结论（net10.0 / net11.0 双跑）：`MudAdmin.Modules.AiOrchestration.Tests` 155/155 通过，含编译拒绝矩阵扩充（19 Facts + 1 Theory）与运行期行为 13 例（三门选路互斥/零命中策略/大小写与边界、Loop 迭代与注入/上限收敛、Parallel 保序与并发峰值/非法 items 收敛、宏内挂起经宏节点续跑）；ArchTests 288 通过、ContractTests 181 通过；Core/Api/Jobs 在 net10.0 重建 0 告警，net11.0 仅剩既有历史告警（RetrievalNodeHandler CS8602、Persistence CS8619×4）。§15 验收「Loop 达到上限收敛不抛错、有部分结果；Parallel 输出顺序与输入严格对应」已由对应用例覆盖。

### 19.8 实施记录（S4 事件 / 回放 / 评测 / 指标 / 权限）

**S4-1 事件收录判据**：新增 `sys_ai_execution_event` 与 `IExecutionEventStore`，事件类型闭合为 run_started/node_started/node_finished/run_finished/tool_called/approval_pending/checkpoint_restored/error，正文按事件类型选择是否脱敏（工具入参/出参与模型输出进事件前过 `IAiContentMaskPort`），runId+seq 唯一且 append 幂等，运行恢复时按检查点已消费 seq 去重。收录判据用例由 `AiExecutionEventRecordingTests` 承载（含乱序/重复 append、超长截断、敏感字段掩码、终态后不再收录）。

**S4-2 Replay/fork/diff**：冻结与注入在节点端口边界实现——`AiReplayPorts` 包装模型/Agent/工具三端口，DSL 中 Tool 节点以 NodeId 匹配 `node_finished` 正文作为冻结结果；`offlineTools=true` 未命中时返回稳定占位 `AiReplayPorts.FrozenToolSkipContent`，使「只冻结模型、真实执行工具」可回归。fork 复用同一执行器并以新 runKey 起新运行，历史事件不被改写；diff 输出逐节点 ContentChanged/RouteChanged 报告，不判定通过与否（通过率由评测批跑的 judge 给出）。*勘误（PRD-37 后）：`offlineTools` 与 `AiReplayPorts.FrozenToolSkipContent` 已随冻结工具路径一并删除（05-AI FR-15.6），本小节描述的是重构前机制，现行为 `live`/`recorded` 两种策略的录制回放。*

**S4-3 评测集与 LLM-as-judge**：三表 `sys_ai_eval_set`/`sys_ai_eval_case`/`sys_ai_eval_run`（运行状态 Pending/Running/Succeeded/Failed，开跑 CAS 只成功一次、终态不可逆）；`AiEvalService` 提供轨迹转用例（query + 初始变量 + 终端输出作期望，`sourceRunId` 溯源）、按策略批跑（judge 模型仅读、单条失败记 0 分收敛、基础设施异常收口 Failed）、报告持久化与解析。批跑并发与总闸受 `Ai:Replay`（Enabled、MaxEvalParallel 1~16，启动期 ValidateOnStart）约束。

**S4-4 指标**：五项指标落于 Contracts 静态类 `AiOrchestrationMetrics`，Meter 名取 `TelemetryNames.PlatformMeter`，由宿主 `AddMudAdminObservability` 全量订阅，不新增自定义 Meter、不引 exporter 依赖。instrument 为 `ai.orchestration.tool.call`（tool/result）、`ai.orchestration.approval.wait`（action，直方图；负值计入 `ai.orchestration.approval.wait.dropped` 而非静默上报）、`ai.orchestration.run.started`、`ai.orchestration.checkpoint.recover`（result=restored/conflict/rejected）、`ai.orchestration.replay.diff`（result=same/changed）。维度只取闭合集合，不携带 runId、节点输出等高基数值。

**S4-5 控制器 / 权限 / OpenAPI**：新增 `AiEvalController`（route `ai/orchestration/eval`），端点为 `GET sets`、`GET sets/{setId}`、`POST sets/from-runs`、`POST sets/{setId}/runs`、`GET runs/{runId}`、`GET replay/timeline`、`GET replay/diff`；全部 `[RequirePermission]` + `[OperLog]`，返回 `R<T>`，列表 limit 默认 20、最大 100，归属校验为「超管忽略，其余仅本人可见」（FR-F.5）；建集请求 DTO 不含 OwnerUserId，服务端恒取当前登录用户，杜绝越权挂名。权限按 v1.3-R-12 裁决只新增 `ai:eval:list`（评测集/运行/时间线/diff 等只读面）与 `ai:eval:manage`（建集、批跑等写动作）；不复用 `ai:agent:*` 的理由是评测集与回放内容直接暴露生产运行轨迹（含工具入参/出参与模型输出），属独立治理对象，需可按角色单独授予/回收。§11 要求「每项新增需在 permissions.baseline.json 说明用途」，而基线 schema 无描述字段，故用途说明登记于此（本节即三项权限码的授权依据）；`permissions.baseline.json` 与 `openapi.baseline.json` 均以 `MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests` 重生成，人工审查 diff 为纯新增（含 `ai:template:list` 与 `/ai/orchestration/eval/**` 等条目），前端 `pnpm gen:permissions` 同步重生成 `permission-codes.ts`（permission-dependencies 无变化）。

**S4-6 测试与门禁结论**：新增控制器直调集成测试 `AiEvalEndpointTests`（SQLite 临时库 + 模块 DI，Fake 执行端口与 Fake judge，验证列表归属过滤/limit 钳制、详情不存在与越权拒绝、由轨迹建集取当前用户为归属人且期望取 terminal content、多策略批跑报告解析、时间线全量/增量与 diff 双漂移）。net10.0 / net11.0 双 TFM 实测：`MudAdmin.Modules.AiOrchestration.Tests` 181/181、ContractTests 181/181、ArchTests 288/288、`AiEvalEndpointTests` 5/5，全解决方案构建 0 错误。§13 S4 交付物中的「评测页」前端页面与 S5 画布交互增强仍属待办，本阶段只交付后端能力与权限基线。

### 19.9 实施记录（S5 延迟流式 / grounding / 评测闭环）

**S5-1 延迟流式（FR-G.1）**：运行前由调度器判定「延迟流式候选」——顶层 Agent/LLM 节点、唯一直接下游均为 terminal Message、且存在 SSE 观察者；含写工具（提案）的智能体与结构化输出 LLM 一律不参与。命中后端口改走 `OpenStreamAsync`，由 `AiModelTurnRunner` 将 MAF `AgentResponseUpdate` 归一为增量帧并经节点流式发射器实时转发前端（正文就地聚合，不参与持久化）；只有完整收束后才返回节点结果并落检查点与事件，中途帧不写库。取消沿异步迭代器上抛，不落终态、不写完成指标，避免「取消被记成失败」。用例：`AiWorkflowRunnerTests` 覆盖启用条件、无观察者、写工具、结构化输出、非终态下游五类判定，`AiOrchestrationResumeSQLiteTests` 覆盖流形态下的续跑。

**S5-2 grounding 与引用编号（FR-G.2）**：Message 节点新增 `grounding` 参数；为 true 时汇总上游检索节点的引用，复用既有 `IAiCitationBinder` 回库校验可见性/Ready 后把模型输出的 `[ID:n]` 统一重写为正式脚标并与 `citations` 顺序对齐，不复制第二套编号逻辑；未装配绑定端口（无知识模块）时保持原文、不泄露内部标记。知识注入继续要求 `[ID:n]` 标注，编号由 `AiRetrievalLedger` 稳定分配（同 chunkId 复用、按首现顺序 1 基），随上下文重建统一重排。用例：`AiWorkflowRunnerTests` 两条（重写对齐、未装配端口保持原文）。

**S5-3 评测闭环（FR-F.4 / FR-F.5）**：契约层新增 `frontend/packages/contracts/src/ai/eval.ts`（评测集/用例/运行视图、来源轨迹查询、时间线、回放 diff），admin 侧 `api/ai/eval` 与 `views/ai/eval/` 落地列表页、由生产轨迹建集弹窗、批跑策略弹窗、用例明细抽屉、评测运行抽屉、运行报告抽屉与回放对比面板（时间线支持 `afterSeq` 增量并在 Running 时轮询），并同步路由与 zh/en i18n。后端补齐两个只读端点 `GET eval/source-runs`（按智能体倒序）与 `GET eval/sets/{setId}/runs`（按评测集倒序、归属校验），存储侧新增 `ListByAgentAsync`/`ListBySetAsync`；运行摘要投影抽为共享的 `AiWorkflowRunViews.ToSummary`，消除编排会话时间线与评测来源轨迹两处重复映射（对应评审「高级程序员视角」的冗余排查）。种子新增「回归评测」C 类菜单与 `ai:eval:list`/`ai:eval:manage` 按钮，`SeedPermissionCoverageTests` 的 AI 子页数断言同步 10→11。

**S5-4 测试与门禁结论**：本轮修复两处实现/测试缺陷——`AiEvalServiceTests.FakeEvalRunStore` 补 `ListBySetAsync`，`AiWorkflowRunnerTests.ToStreamAsync` 的 `[EnumeratorCancellation]` 由方法移到参数（原位置触发 CS0592）。实测（net10.0）：`MudAdmin.Modules.AiOrchestration.Tests` 193/193、`ArchTests` 288/288、`ContractTests` 183/183（基线经 `MUDADMIN_CONTRACT_UPDATE=1` 重生成，人工审查 diff 为纯新增）、`AiEvalEndpointTests` 6/6（含新增运行记录归属与倒序用例）；前端 admin typecheck、定向 eslint、`eval` api 单测 11/11、`check:i18n`、`check:i18n-namespaces`、`check:api-drift`、`check:permissions` 全绿，`pnpm gen:permissions` 已同步。IntegrationTests 全量中 4 例失败均为 Redis 不可达（反馈 E2E 与工作流 E2E，属环境依赖，非本次改动引入）。

**S5-5 前端全量门禁收口**：`use-workflow-editor.ts` 的对外类型（`WorkflowEditorApi`/`WorkflowComponentGroup`/`WorkflowVariableEntry`）抽至同目录 `workflow-editor-types.ts`，组合式函数回落到 312 行、满足 350 行预算；§19.3 登记的两处基线多根节点以 `display: contents` 容器收束为单根（不改变浮层布局）；新增页面所用图标经 `pnpm generate-offline-icons` 同步进 `offline-icons.ts`。最终 `pnpm gate` 全绿：`check`/`typecheck`/`lint`（0 error，余既有告警）、`test:gates`、admin 全量单测 1157/1157、admin/biz/app h5/native 四构建、体积检查与产物检查均通过（native 构建按部署手册注入 `VITE_API_BASE_URL=https://api.example.com`）。

**画布交互增强（VueFlow）结论**：复核 workspace catalog 与全部 `package.json`，全仓确无 `@vue-flow/*` 依赖，v1.3-R-11 的判断成立；本期不引入 VueFlow，画布拖拽/连线/自动布局仍为未实施可选项、需独立评审。若后续引入，须登记进 workspace catalog、仅限 admin 使用，并通过边界（无跨包引用）、体积与组件预算门禁。

### 19.10 实施记录（验收复检与缺陷修复批）

本批为 S5 之后的全链路复检（文档任务完成度 / 前后端逻辑完整性 / 单测与文档同步），只修缺陷、不改需求与对外契约。

**复检发现并修复的四类运行期缺陷**

- **token 与 `UsedNodes` 重复累计**：顶层 `MergeBranch` 曾同时存在「增量口径」与「输出对口径」两条落账路径，二者叠加把 LLM(输入 10/输出 5) 记成 20/10。现只保留「输出对」单一落账：删除 `InFlightOutcome.BaseInputTokens/BaseOutputTokens` 与 `countTokenDelta` 增量分支，宏内合并同口径，`MergeBranch(target, branch, includeVariables)` 单一入口，无残留双轨。
- **恢复确认取不到提案主键**：调度器开跑前清空 `canvas.PendingSuspend`，而 Tool/Agent 处理器从画布读 `PendingAction.Id` 做幂等确认，续跑恢复时该值必为 0 并抛「恢复确认缺少可执行的提案明细」。修复为在 `AiWorkflowRunContext` 保留 `ResumeSuspend` 挂起明细，处理器优先读运行上下文再回退画布（FR-B.4）。
- **宏级 `failFast:false` 未生效**：子图 pass 只看子节点自身声明，宏参数形同虚设，任一子节点失败即整宏中断。修复为 `SubgraphShape.FailFast`（编译期由宏声明填充）+ `RunBranchAsync(suppressFailFast)`，超时 / `AiWorkflowExecutionException` / 通用异常三条失败分支统一按宏级口径裁决，零命中分支门同步；失败仍记入 `failedNodes`，仅宏整体收敛。
- **挂起检查点丢失宏进度**：宏以独立克隆画布运行，`SetMacroProgress` 只落分支画布，挂起合并时不回带导致检查点缺失迭代索引与已完成项，续跑从第 1 轮重跑整段（实测同一写提案被确认 3 次）。修复为 `MergeBranch` 合并变量后回带 `MacroProgress`。

**测试装配补全**：`AiAgentRuntimeTests` 此前未注册 `IAiWorkflowRunStore`，自动运行作用域解析即抛异常；补 `InMemoryWorkflowRunStore` 假件并新增「过期 Running 编排运行应归位租约过期失败」用例。运行期用例扩充墙钟预算越限、流式用量帧累加与缺失回退、结构化输出围栏容忍 / 非对象解包 / 有界重试、`inputMap` 别名解析与保留根拒绝、宏内续跑不重复执行、宏级 failFast、宏子图 token 单一落账、Tool/Agent 提案确认幂等。

**前端同步修复**：`@mud/ai` 壳改用 `PendingActionCard` 分流后，`ai-dialog.test.ts` 仍直接断言内层 `ToolActionCard`（浅挂载下分流组件被 stub、内部卡片不渲染），属用例与实现失同步；改为断言壳实际渲染的分流组件，并补 config / 编排两条确认与驳回分流用例，另补 `orchestration-pending-card` 组件级用例（审批、schema 字段与必填禁用、损坏降级）。

**门禁结论**：后端 `./tools/gate.ps1` Fast 全绿（总计 510.2s，stderr 为空）——`MudAdmin.Modules.AiOrchestration.Tests` 214/214、`ArchTests` 288/288、`ContractTests` 183/183、`UnitTests` 3290 通过 / 2 显式跳过、`IntegrationTests(Fast)` 通过；契约基线与权限目录无变更，未触发基线重生成。前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿（lint 0 error，余既有告警）：共享包合计 1356 用例（`@mud/ai` 187）、app 530、home 114、admin 1163，共 3163 通过、0 失败。

---

## 附录 A　组件节点与能力端口映射

| 节点 | 复用端口 | 备注 |
| --- | --- | --- |
| Begin | `ICurrentUser`/`ICurrentClientDomain` | 注入 query/文件/用户上下文 |
| LLM | `IAiNodeModelInvoker`（`MudAdmin.AI` 内复用 `AiModelTurnRunner`/`AiAgentFactory`；MAF 围栏内） | 结构化输出（非流式/流式收束后解析）、视觉引用、历史窗口、采样/推理档位 |
| Agent | `IAiNodeAgentRunner` + `IAiToolInvoker` + 子智能体 | 每次调用独立 Agent/会话，多轮 ReAct，复用单 Agent 能力；写动作提案挂起 |
| Retrieval | `IKnowledgeRetriever` | 混合检索/重排/引用 |
| Tool | `IAiToolInvoker`（工具目录/护栏/提案） | 授权/护栏/脱敏；写动作挂起确认 |
| Condition/Switch/Categorize | 内置 | 输出 `_next` |
| Loop/Parallel | DAG 执行器宏 | 有界/限流/保序 |
| Code | `ICodeExecutionSandbox` | 默认关闭 |
| VariableAssign | `CanvasState` | 写全局变量 |
| Message | 模板渲染 + `IAiContentMaskPort`（含量级/流式掩码） | Markdown 输出；延迟流式仅以收束为完成 |
| UserFillUp/Approval | 检查点 + 提案机制 | HITL（图级挂起，不使用 MAF 审批/续传主机制） |

## 附录 B　门禁与交付自检

- 契约：新增 DTO 落 `@mud/contracts/ai`；`ContractTests` 允许新增禁止变更；OpenAPI `resource` 组。
- 配置：新增键登记 manifest + Options + 启动校验；`ConfigManifestArchitectureTests`/`ConfigConsumptionArchitectureTests` 绿。
- 模块边界：`modules/AiOrchestration` 只引用 SharedKernel/Contracts/Infrastructure.Abstractions（`InfrastructureBoundaryTests`）。
- 日志/时间/JSON/授权/命名：沿用 AGENTS.md 硬约束（`[LoggerMessage]`、`TimeProvider`、`JsonDefaults`、`context.Result = ObjectResult(R.Fail(...))`、PascalCase）。
- 第三方 API 契约测试：固定 MAF（当前 `Microsoft.Agents.AI` 1.28.0，与本地源码 tag `dotnet-1.28.0` 核对）及画布/沙箱依赖的 API 事实，避免升级静默破坏（借鉴 PDCA `MafCompatibilityTests`）；新增 `Microsoft.Agents.AI.Workflows` 引用须单独评审；主链路不使用 `[Experimental(MAAI001/MEAI001)]` API（确需使用须集中隔离并登记告警豁免理由）。
- 节点端口契约测试（不依赖真实模型供应商）：覆盖 `IAiNodeModelInvoker`/`IAiNodeAgentRunner`/`IAiToolInvoker` 的归一化事件与边界：结构化输出包装/非法 JSON 重试、流式用量聚合与缺失回退、工具只声明一次（`Tools` 不重复）、推理档位下清空采样参数、流式取消/断开不落完成、Agent 提案挂起与幂等、并行分支作用域隔离；在 net10.0/net11.0 双 TFM 构建与执行。
- 契约基线：`OrchestrationMode`/`Workflow` 新增字段同步 `docs/contracts/*.json` 与前端契约，允许新增但须人工审查 diff；`Mode`/`OrchestrationMode` 序列化往返与校验隔离纳入单测。
- 种子：模板用 `IInstallSeedContributor` 声明，ID 取模块段；`SeedDiff`/`SeedSmoke` 通过。
- 前端：app 不引 PC 包；`pnpm check:boundaries`/`check:permissions`/`check:i18n`/`check:component-budgets` 绿。