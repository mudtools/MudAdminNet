# PRD-40 · AI 智能体运行态可控与可信增强方案（会话中断/追加 · 回答期引用审计 · 重放回归闭环 · 判定可插拔）

> 定位：本方案承接 `PRD-33`（Agentic 检索）、`PRD-34`（声明式编排 + 检查点 + 事件/回放/评测）、`PRD-35`（知识编译 + 导航检索 + 图谱本体 + 中间件/动态工具/Push）、`PRD-37`（RAGFlow 深度对齐：模型/工具护栏、Agentic 预算、Claim 证据链、节点重试、recorded/live 回放、评测策略）、`PRD-38`（节点参数配置修复）、`PRD-39`（编译库级开关），**不重复**上述已立项、已定案或已实施的条目。本方案只面向 2026-12-30 二轮代码级复核确认的**下一层净增量差距**，以当前代码现状为唯一基线，一次到位落地。

| 项 | 内容 |
| --- | --- |
| 文档版本 | v1.1（2026-12-30，产品经理 + 系统架构师联合制定；v1.1 为三视角代码级复核修订，见 §0.0） |
| 角色 | 产品经理 + 系统架构师 |
| 状态 | 现行实施方案（承接 `PRD-37`，与之间一重构窗口一体落地） |
| 适用代码 | `backend/framework/MudAdmin.AI/*`、`backend/framework/MudAdmin.Api.Contracts/*`、`backend/framework/MudAdmin.Application/*`、`backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs`、`backend/framework/MudAdmin.Hosting/Configuration/*`、`backend/hosts/MudAdmin.Api/Controllers/AI/*`、`backend/modules/AiOrchestration/*`、`backend/modules/AIKnowledge/*`、`backend/config.manifest.json`、`backend/appsettings*.json`、前端 `frontend/packages/{contracts,ai,core}` 与 admin/biz/app 相关视图 |
| 前置依据 | 2026-12-30《MudAdmin 与 RAGFlow Go 智能体功能/架构对比（代码级）》二轮复核；`PRD-37` v1.1；`PRD-34` v1.3；`PRD-35` v1.1；`docs/需求说明-05-AI.md`、`docs/需求说明-06-AI知识库.md` |
| 借鉴来源 | RAGFlow `internal/harness/core/agent_loop*.go`（Layer 3 推送式循环：preempt/stop/late-input）、`internal/agentic_rag/decisionhead/*`（可外置判定头）、`internal/harness/{events,replay,metrics}/*`（trace → 回归集）；Apache-2.0，移植登记见附录 A |
| 约束前提 | **项目未发布**：不兼容历史数据、不保留过渡双轨、不维护旧配置键/旧端点；允许 CodeFirst 重建、允许在同窗口删除旧路径；`PRD-37` 已定案的护栏链、预算表、Claim 证据门、recorded/live 回放原样复用，本文不改写其语义 |

---

## 0.0 三视角代码级复核结论（v1.1 修订）

> 本节为 2026-12-30 对当前仓库逐文件取证后的评审结论，正文各表已按此校正。结论：**方案方向正确、净增量成立，但 H-01/H-03/H-05 的「无」表述过重、个别结构与既有运行态重复、一处构造参数事实错误**；测试方案可落地但需补三处落点。以下按高级程序员 / 系统架构师 / 质量保障三视角记录，正文修订见对应条目。

### 0.0.1 高级程序员视角（真实性 / 必要性 / 冗余 / 最优解）

- **H-01 部分不实（真实缺口存在，但基数被低估）**：仓库并非「无运行态基础设施」。`MudAdmin.AI/Runtime/AiPushTurnRuntime.cs` + `AiPushTurnHandle.cs` + `Api.Contracts/AI/IAiPushTurnController.cs` 已提供 DB 权威 Push 运行态（Attach/Heartbeat/CAS 租约/重启恢复/immediate CTS），并在 `AiOrchestrationController` 暴露 `/ai/orchestration/runs/{runId}/preempt|stop|state`；`AiTurnPlanner` 已按 `AutoRun != null || AgentId > 0` 登记长任务句柄。真实缺口是**交互 SSE 链路未纳入该运行态**（`AiChatController.ChatStream` 注释明确「请求内短流：不登记推送会话」），且对话侧无 stop/append/query 端点。正文 H-01 证据段已按此改写为「交互对话未接入既有 Push 运行态」，避免实施时误推翻既有运行态。
- **H-03 大部分已实现**：`SysAiEvalCase.SourceRunId` 列已在库（非「若无列则加列」）；`AiEvalSetBuilder.CreateSetFromRunAsync / BuildCaseFromRunAsync` 已实现 trace→数据集（含终态输出提取、变量冻结、阈值入参）；`recorded/live` 策略与 `/ai/orchestration/eval/sets/from-runs` 端点已在库。真实缺口仅：①单 run 快捷入参（现为 `sourceRunIds[]` 多选）；②基线对比 + `DriftThreshold` 漂移告警（现无 `regressions`/基线快照比对）；③`Ai:Eval:AutoRegression` 自动入集。FR-3.1/3.2 已按「复用既有实现」改写。
- **H-05 部分不实**：`SysAiWorkflowRun` 已有 `Cancelled` 取值且 `IsValidTransition` 已允许 Pending/Running/WaitingForUser→Cancelled（`Core/Domain/SysAiWorkflowRun.cs:127-164`）。真实缺口仅为 Cancel 命令/端点/执行端节点边界检测/`run_cancelled` 事件类型。正文已改写为「复用既有状态机，缺取消命令与执行端检测」。
- **冗余 / 最优解**：本文 §4.3 的 `IAiChatRunController` 若另造一套状态词汇将与既有 `AiPushTurnStatuses/AiPushStopModes/AiPushErrorCodes`（含前端 `push-turn.ts` 同名契约）平行，属冗余。最优解为：**复用既有常量与错误码**，新注册表只新增「交互内存模式 + 追加队列」这两项既有运行态没有的能力；命名保持 `AiPush*` 前缀族（如 `AiPushChatRunRegistry`），不新建 `AiChatRunStopMode` 之类第二套枚举。停止/查询 DTO 与 `AiPushTurnStateDto` 对齐字段（status/stopMode/updatedAt）。
- **事实错误修正**：§0.4 第 9 条与 §7.1 称 `AiTurnEngine` 为 11 参构造——实际主构造 **9 参**（`AiTurnEngine.cs` 主构造：planner, fallbackResolver, ledger, sequencer, pushCoordinator, streamPump, idGenerator, timeProvider, logger），架构红线 `TurnsMaxDependencies=10`。已改为「当前 9 参、上限 10、禁止再加」。
- **业务逻辑完整性**：FR-1.2「graceful 收口 + 正常结算」与 FR-1.6「不重复落库/扣配额」闭环成立；但需注意既有 Push 语义中 immediate 走 `OperationCanceledException` 会冒泡到 `AiChatController` 被当「客户端断开」吞掉，实施时必须由运行态句柄把「用户主动 immediate」与「客户端断连」区分（状态 `stopped` vs 静默结束），否则 H-01 验收口径「SSE event: stopped」无法达成。已补入 FR-1.2 注记。

### 0.0.2 系统架构师视角（闭环 / 分层 / 兼容性）

- **闭环成立**：控制面（stop/append/query）与数据面（模型步）经既有 `AiRunGuardingChatClient` 步间钩子解耦，符合「每模型步之间可响应」目标；运行态对象经 `AttemptScope`/`AiTurnToolsetBuilder` 下发，与 PRD-37 对合成兜底、并发门的处置同构，未破坏既有分层。
- **与既有架构兼容**：`AiTurnEngine` 主构造 9 参无需变更；`AiResponseFinalizer` 后接审计为纯增量；`IDecisionJudge` 保留内部契约、外层 `IDecisionHead` 适配，调用点仅切换注入，符合「模块只依赖契约」红线。**唯一需门禁确认的新增**：交互对话若要拿 `runId`，需在 `AiTurnPreparation.Push` 同级新增交互句柄属性（AttemptScope 扩展），属结构变更而非新构造参数，需在 ArchTests 白名单内。
- **取消命令归属**：`CancelAiWorkflowRunCommand` 走默认事务并在 `tests/MudAdmin.ArchTests/CommandTransactionInventory.json` 登记 `Category=Transactional`（仓库已废弃 `ITransactionalCommand` 类型，改为默认事务 + `INonTransactionalCommand` 例外）；CAS 迁移复用既有 `IsValidTransition` 即可，无需改状态机。执行端检测点落在节点边界（`AiNodeExecutionContext`），不引入新引擎。
- **架构风险**：进程内 `AiPushChatRunRegistry` 与既有 `AiPushTurnRuntime`（DB 权威）是两套真相源。定案：**交互链路用内存注册表（单实例），长任务沿用 DB 运行时**，两者不互转；文档已标注多实例演进 R-1，不在本期半实现。

### 0.0.3 质量保障视角（可落地测试方案）

- 原 §7.1 矩阵方向正确，但缺**工程落点**，补充如下：
  - 后端单测：`tests/MudAdmin.UnitTests` 或模块测试工程（`tests/MudAdmin.Modules.Tests` 若存在）承载 `AiChatRunRegistry`、`AiCitationAudit`、`BuildCasesFromEvents`、`LocalDecisionHead` 纯函数用例；`AiRunGuardingChatClient` 用脚本化 `IChatClient`（既有 `MudAdmin.AI` 测试工程）。
  - 契约/架构：`tests/MudAdmin.ContractTests`（OpenAPI 分组 + 权限基线 + 黄金报文）、`tests/MudAdmin.ArchTests`（OperLog/授权/可观测/配置清单/AiChat 分层预算）。
  - 前端：`frontend/packages/{contracts,ai,core}` 单测走各包 `vitest`（pnpm test:unit），三端控件在 admin/biz/app 各自视图测试覆盖。
- **基线更新**：新端点必须经 `tools/contract-gate.ps1 -UpdateBaseline` 生成 OpenAPI 基线并人工审查 diff；黄金报文补 `run/end/input_accepted/stopped` 控制帧。
- **测试盲点补齐**：①`AiChatRunRegistry` 需覆盖「append 在下一步前/后到达」「重复 stop 幂等」「结束 TryRemove」；②引用审计需断言「零额外 IChatClient 调用」；③判定头 remote 失败降级、私网出站被拦；④cancel CAS 并发只一方成功；⑤门禁需显式断言 `AiTurnEngine` 依赖数仍为 9~10，防止实施中违规加参。

### 0.0.4 正文修订索引（已直接改写）

| 位置 | 修订 |
| --- | --- |
| §0.2 H-01 | 证据与影响改为「交互对话未接入既有 Push 运行态；chat 无 stop/append/query 端点」 |
| §0.2 H-03 | 改为「trace→数据集/SourceRunId/recorded 已具备；缺单 run 入口、基线对比、漂移告警、自动回归」 |
| §0.2 H-05 | 改为「Cancelled 状态与合法迁移已在库；缺 cancel 命令/端点/执行端检测/run_cancelled 事件」 |
| §0.4-9 / §7.1 | `AiTurnEngine` 修正为 9 参（红线 10） |
| §4.2 | `sys_ai_eval_case.source_run_id` 列已在库，改为复用既有列 |
| §4.3 / W1 | 交互注册表复用 `AiPush*` 状态/停止模式/错误码，禁止第二套枚举 |
| §7.1 | 补测试工程落点与 `AiTurnEngine` 依赖数断言 |

---

## 0. 承接边界与差距

### 0.1 承接矩阵（避免重复造轮子）

| 能力 | 归属（已完成/已定案） | 本文动作 |
| --- | --- | --- |
| 模型步上限 / 瞬态重试 / 部分输出不重试 / 合成兜底 / `AiRunGuardingChatClient`·`AiRetryingChatClient` 护栏链 | `PRD-37` FR-1（**已实施**：`Chat/Turns/AiRunGuardingChatClient.cs`、`AiRetryingChatClient.cs`、`AiRunGuardOptions.cs` 已在库） | **复用**；在其步间钩子内追加「停止 / 追加输入」控制信号检查，不另建第二套护栏 |
| Agentic 五维预算表 / 必调首检索 / 账本去重 / 判官 intent·KeepTopN·熔断按模型键 | `PRD-37` FR-1/FR-2 | **复用**；本文只在判官外层加「判定头可插拔」选路，不改编判定义 |
| Claim 原子事实编译 / 逐字证据门 / `[ID:n]` 账本绑定 / `IAiCitationBinder` 回库重写 | `PRD-37` FR-2.6/FR-3 + `AiKnowledge` Phase 5（`Api.Contracts/AI/IAiCitationBinder.cs`、`IAiSentenceCitationAnnotator.cs`、`IAiClaimFilter.cs` 均在库） | **复用**；补偿「回答期引用可验证性审计与可信度呈现」，不重写绑定器 |
| 节点重试 / 剩余墙钟 / 检查点 fork / `recorded` 回放 / 事件 `replay` 载荷 / `AiEvalStrategy(ReplayMode)` | `PRD-37` FR-4（**部分已实施**：`AiEvalContracts.cs:63` 已含 `ReplayMode`） | **复用**；补齐「生产 trace → 回归数据集 → 多策略批量回归 → 漂移告警」闭环 |
| 声明式 DAG / 16 类节点 / 检查点 HITL / 事件溯源 / diff / 评测 | `PRD-34`（已实施 S1~S5） | **复用**；仅新增「运行停止」控制端点与运行态快照查询 |
| 子智能体「即工具」声明式挂载（`SubAgentMiddleware`/`SubAgentToolSource`/`IAiSubAgentInvoker`） | `PRD-37`/`PRD-34`（在库） | **复用**；不改为 flowAgent 专家路由（见 §1.2 非目标） |
| 通用 Pregel/StateGraph 图引擎、eino/harness 框架、多智能体专家路由 | `PRD-37`/`PRD-34` 明确**非目标** | **不做**；本文运行态控制用自研轻量注册表实现 |

### 0.2 本轮确认的净增量差距（代码事实）

> 结论来自 2026-12-30 对当前仓库源码逐文件取证；`PRD-37` 已覆盖项不再列为差距。

| 编号 | 类型/优先级 | 差距（代码事实） | 证据 | 影响 |
| --- | --- | --- | --- | --- |
| H-01 | 产品能力缺口 / P0 | **交互对话未接入既有 Push 运行态**：仓库已有 `AiPushTurnRuntime`/`AiPushTurnHandle`/`IAiPushTurnController`（DB 权威）与 `/ai/orchestration/runs/{runId}/preempt\|stop\|state`，但仅对自动运行或指定智能体的长任务登记；`AiChatController` 仅暴露 `POST /ai/chat`、`POST /ai/chat/stream`、`POST /ai/attachment`，**无「停止当前生成」「运行中追加输入/纠偏」端点**，且 SSE 链路显式不登记运行态，取消仅能靠客户端断开触发 `OperationCanceledException` | `hosts/MudAdmin.Api/Controllers/AI/AiChatController.cs:37,54,103,108-113`；`framework/MudAdmin.AI/Runtime/AiPushTurnRuntime.cs`、`AiTurnPlanner.cs`（登记条件 `AutoRun != null \|\| AgentId > 0`）；`AiChatReply.pushRunId` 已预留字段 | 长回答/多步 Agentic 不能主动停止（只能整页断连），也不能「先问一半再补充」，与 RAGFlow Layer 3 可中断语义存在结构性差距。**复用**既有 Push 状态/停止模式/错误码词汇与句柄语义，仅向交互链路延伸，不新建第二套运行态 |
| H-02 | 可信度缺口 / P1 | **回答期引用缺确定性审计与降级呈现**：`IAiCitationBinder` 仅基于回库结果重写 `[ID:n]→[k]`，`IAiSentenceCitationAnnotator` 产候选，但**无「无法在源 Chunk 文本定位的引用」的显式 `unverified` 标记、审计覆盖率指标与前端可信度角标** | `Api.Contracts/AI/IAiCitationBinder.cs:23`、`IAiSentenceCitationAnnotator.cs`、`IAiClaimFilter.cs` | 引用「看似都有」但可能指向不支撑的原文；用户无法区分「逐字可追溯」与「模型自述来源」 |
| H-03 | 闭环缺口 / P1 | **重放回归已通到数据集，但未闭合成「基线对比 + 漂移告警」**：`recorded/live` 策略、`AiEvalStrategy(ReplayMode)`、`/ai/orchestration/eval/sets/from-runs` 与 `AiEvalSetBuilder.CreateSetFromRunAsync/BuildCaseFromRunAsync`（trace→用例）、`SysAiEvalCase.SourceRunId` 列均已在库；真实缺口是**单 run 快捷入参**（现为 `sourceRunIds[]` 多选）、**基线快照对比与 `DriftThreshold` 漂移告警**（现无 `regressions` 输出）、**`Ai:Eval:AutoRegression` 自动入集** | `modules/AiOrchestration/Core/Runtime/Eval/AiEvalSetBuilder.cs:30,70`、`Domain/SysAiEvalCase.cs:33`（SourceRunId 已有）、`Api/Controllers/AiEvalController.cs:89`（from-runs 已有）；`AiEvalReportComposer.cs` 无基线 diff | 「线上跑过的失败」已能沉淀为用例，但跨配置/跨模型质量劣化无自动比对与告警，仍需人工盯 |
| H-04 | 可插拔缺口 / P2 | **判定后端不可插拔**：`DecisionJudge` 内嵌模型解析+调用，无法外置为独立服务、无法按租户/灰度切换、无法显式「关闭判定」而不改代码 | `framework/MudAdmin.AI/Retrieval/DecisionJudge.cs:25-90` | 判官无法独立扩缩与灰度；大流量下判官与主链争抢同一模型配额 |
| H-05 | 观测缺口 / P2 | **交互侧无运行态注册与快照查询**：对话侧无面向客户端的 `runId` 生命周期登记与「运行中/已停止/已追加」状态快照（既有 Push 运行态只覆盖自动运行/指定智能体长任务）；编排侧 `SysAiWorkflowRun` 已有 `Cancelled` 取值且 `IsValidTransition` 允许 Pending/Running/WaitingForUser→Cancelled，但**无 Cancel 命令/端点/执行端节点边界检测**，故仍缺「长运行人工叫停」操作面 | `AiChatController.cs` 无 run 端点；`modules/AiOrchestration/Core/Domain/SysAiWorkflowRun.cs:127-164`（Cancelled+迁移已在库）；`Api/Controllers/AiOrchestrationController.cs:104-147`（仅 preempt/stop/state，无 cancel） | 无法观测/运营交互侧「正在生成多少、停了几个、追加了几次」；编排长运行无法人工叫停。**复用**既有 Cancelled 状态机，仅补取消命令与执行端检测 |

### 0.3 产品经理视角

- 用户可感知的核心问题是**「对话一旦发出就失控」**：长回答停不下来（只能关页/刷新，且已扣配额）；想「边看边补充」只能等它答完再发一条，导致答非所问、重复检索（H-01）。
- 第二层痛点是**「引用不敢信」**：回答里的引用标记看起来齐整，但无法确认每条都真有原文支撑（H-02）；运营/评测口径也**「跑一次算一次、无法沉淀」**（H-03）。
- 价值排序：**先给用户「刹车与方向盘」（H-01，P0）→ 再让回答「可核对」（H-02，P1）→ 再让质量「可回归」（H-03，P1）→ 最后把判定「可运营」（H-04/H-05，P2）**。
- 默认姿态保持务实：运行态控制默认开启（`Ai:Chat:RunControl:Enabled=true`，纯本地无额外模型成本）；引用审计默认 `warn` 模式（不阻断、只标注与计数，避免误伤正常回答）；自动回归默认关闭（`Ai:Eval:AutoRegression:Enabled=false`，需真实评测达标后放量）。

### 0.4 系统架构师视角：一步到位重构决策

1. **运行态控制不引入 harness/Pregel/eino**（遵守 `PRD-34`/`PRD-37` 非目标）。控制点落在 `PRD-37` 已建立的 `AiRunGuardingChatClient`（位于 `FunctionInvokingChatClient` 内层、每个模型步必经），只在其步前钩子读取「停止/追加」信号；信号来自进程内单例 `AiChatRunRegistry`，经 SSE 控制帧与 HTTP 控制端点驱动。此路径保证「每模型步之间」都能响应停止/追加，而非只能在轮次边界。
2. **停止分两档**：`stop-graceful`（不再发起新模型步/工具调用，基于已有上下文强制收口并正常落库引用/用量，等价 `PRD-37` 超步收口的「去工具+强制终答」）+ `stop-immediate`（立即以 `OperationCanceledException` 中断当前模型流，落库已产生增量、标记 `stopped`，不计失败）。二者复用同一 `AiRunGuardingChatClient` 收口通道，不新建第二套终答逻辑。
3. **追加输入复用同一状态机**：`append` 把用户新消息写入本轮 `RunControl.PendingInputs`，`AiRunGuardingChatClient` 在下一步请求前将其合并进 `ChatOptions` 消息副本（与 `PRD-37` FR-1.1「在 `ChatOptions.Clone()` 副本改工具/模式」同范式），不开启新 `AiChatRequest`、不重置账本与配额，保证「边看边补充」上下文连续。
4. **控制面与数据面分离**：控制端点（stop/append/query）走轻量鉴权（`ai:chat:use` + 会话归属），只写 `AiChatRunRegistry`（内存，单机）并经既有 SSE 通道下发控制帧；不落库、不引入跨实例分布式锁——单实例语义明确。若未来多实例，扩展为 Redis 发布通道，本期以「单实例运行态控制」定案并在文档标注边界（见 §8 R-1）。
5. **引用审计不改绑定器**：在 `AiResponseFinalizer`（`PRD-37` 已定案：`Snapshot → Mask → IAiCitationBinder`）之后新增只读 `IAiCitationAudit` 审计阶段——对每个 `[k]` 检查其源 Chunk 文本是否包含被支撑的关键句（归一化子串/词项覆盖阈值），命中记 `verified`，未命中记 `unverified` 并保留引用但对前端下发可信度角标；`warn` 模式不删引用、`strict` 模式将未命中引用降级为纯文本。审计只读取引用与源文本，绝不重写编号、不重复绑定。
6. **重放回归闭环复用 `Eval` 体系**：新增「从 runId 的 `sys_ai_execution_event` 抽取输入与期望（该 run 的实际输出作为基线期望）→ `AiEvalSetBuilder` 生成 `AiEvalSet/AiEvalCase`（`SourceRunId` 必填）→ 以 `recorded` 策略重放校验一致性、以 `live` 策略跨模型回归 → 与基线 `score` 比对超阈值告警」。复用既有 `AiEvalService`/`IAiEvalExecutionPort`/`AiEvalReportComposer`，只新增「数据集生成器」与「基线对比」两个纯函数组件。
7. **判定头可插拔**：把 `DecisionJudge` 抽为 `IDecisionHead` 端口的 `LocalDecisionHead`（现实现迁移）+ `RemoteDecisionHead`（HTTP 外置，受 `OutboundPolicyGuard` 出站策略）+ `NullDecisionHead`（关闭时全量保留、不判定）三实现，经配置 `Ai:Rag:Judge:Head:Mode` 选路，熔断按实现隔离。`IDecisionJudge` 保留为内部契约，`LocalDecisionHead` 适配之，避免大面积改调用点。
8. **编排运行停止**：`SysAiWorkflowRun` 已有 `Status`；新增 `Cancel` 命令（CQRS）将运行迁到 `Cancelled`（CAS `Running/WaitingForUser → Cancelled`）、释放租约、执行端在节点边界检查运行态并停止推进（复用 `PRD-37` 墙钟/取消检查点）。不引入新引擎。
9. **一条硬约束**：`AiTurnEngine` 主构造当前为 **9 参**（`planner, fallbackResolver, ledger, sequencer, pushCoordinator, streamPump, idGenerator, timeProvider, logger`），`AiChatArchitectureTests` 红线上限 10，**禁止再加构造参数**；交互运行态句柄经 `AiTurnPreparation`/`AttemptScope` 扩展属性与 `AiTurnToolsetBuilder` 下发（同 `PRD-37` 对合成兜底、并发门的处置），不触碰主构造。

### 0.5 与现有需求基线/文档的修订清单

| 文档/基线 | 需修订内容 |
| --- | --- |
| `docs/需求说明-05-AI.md` | 新增「对话运行态控制（停止/追加）」与「回答期引用审计（verified/unverified）」小节、对应端点与权限、控制帧协议；评测章节补「trace→回归集→漂移告警」闭环；用例补「引用审计不重写编号」「停止不重复落库」 |
| `docs/需求说明-06-AI知识库.md` | 判定头可插拔（local/remote/off）与 `Ai:Rag:Judge:Head` 配置；remote 判定头出站须走 `OutboundPolicyGuard` |
| `backend/config.manifest.json` + `backend/appsettings.Shared.json` | 登记新键 `Ai:Chat:RunControl`、`Ai:Rag:CitationAudit`、`Ai:Eval:AutoRegression`、`Ai:Rag:Judge:Head`（写清 consumer 与 level）；未落共享文件的纯默认内部键不入 manifest 白名单 |
| `backend/tests/MudAdmin.ContractTests/Baselines/` | OpenAPI 增 `POST /ai/chat/{runId}/stop`、`POST /ai/chat/{runId}/input`、`GET /ai/chat/runs/{runId}`、`POST /ai/orchestration/runs/{runId}/cancel`、评测 trace 生成端点；黄金报文补控制帧；由 `contract-gate.ps1 -UpdateBaseline` 生成并人工审查 diff |
| 根 `AGENTS.md` / `backend/AGENTS.md` | 若新增控制器动作/端点，同步 OpenAPI 分组（`auth`/`system`/`resource`/`tool` 归属）与权限登记说明 |
| 前端 `@mud/contracts` / `@mud/ai` / admin·biz·app | 补停止/追加控件、引用可信度角标、评测「从运行生成用例」入口与漂移报告 |

---

## 1. 目标与非目标

### 1.1 目标（可验证口径）

| 目标 | 验收口径 |
| --- | --- |
| 对话可停止 | 流式对话运行中，`POST /ai/chat/{runId}/stop`（graceful）在下一模型步边界停止，返回已生成增量并落库 `stopped` 状态、正常结算已产生用量；`immediate` 在 ≤1s 内中断当前模型流；两种停止都**不重复落库、不重复扣配额**，SSE 下发 `event: stopped` 控制帧 |
| 对话可追加 | 运行中 `POST /ai/chat/{runId}/input` 追加一条用户消息，若在下一个模型步之前到达，则被合并进本轮上下文（不新开 run、账本编号连续）；超出追加窗口/次数上限返回结构化拒绝；SSE 回执 `event: input_accepted` |
| 引用可核对 | `Ai:Rag:CitationAudit:Enabled=true` 时，每个回答 `[k]` 标注 `verified/unverified`（未在源 Chunk 文本定位支撑句判 `unverified`）；下发 `event: citations` 帧含 `audit` 摘要；`warn` 不删引用、`strict` 将 `unverified` 降级为无标记文本；审计不重写编号、不重复绑定 |
| 质量可回归 | 给定生产 `runId` 可一键生成 `AiEvalSet`（`SourceRunId` 必填）；`recorded` 策略重放同 run 输出一致率 100%，`live` 策略跨配置回归；与基线 score 比对，跌破 `DriftThreshold` 生成告警报告 |
| 判定可插拔 | `Ai:Rag:Judge:Head:Mode∈{local,remote,off}` 运行期生效：`off` 时全量保留候选不调判官、指标标记 `head=off`；`remote` 经 `OutboundPolicyGuard` 出站到外置头，失败按 `PRD-37` 批降级语义回落保留 |
| 编排可叫停 | `POST /ai/orchestration/runs/{runId}/cancel`（`ai:eval:manage`）将运行 CAS 迁 `Cancelled`、释放租约，执行端在下一节点边界停止推进，事件时间线出现 `run_cancelled` |
| 不倒退 | 既有 9 个测试工程、`ArchTests`/`ContractTests` 全绿；`gate.ps1 -Profile Full` 与前端门禁全绿；`PRD-37` 相关机制用例零回归 |

### 1.2 非目标（本期明确不做）

- **不自研通用 Pregel/StateGraph 图引擎、不引入 eino/harness 依赖**（沿用 `PRD-34`/`PRD-37` 决策）。
- **不做多智能体专家路由（Supervisor/flowAgent 式动态路由）**：子智能体仍以「即工具」声明式挂载（`SubAgentMiddleware`），不做运行时 transfer 路由（沿用需求 05 §3.2 与 `PRD-34` 决策）。
- **不做语音级实时打断（VAD）**：仅做「文本轮」的中断与追加。
- **不做跨实例分布式运行态控制**：本期以单实例内存注册表定案，多实例演进见 §8 R-1。
- **不替换 MAF/MEAI、不改写 `PRD-37` 已定案的护栏链顺序与预算语义**。

---

## 2. 角色与场景

| 角色 | 场景 | 诉求 |
| --- | --- | --- |
| 业务用户（admin/biz/app） | 长回答答到一半发现方向错 / 想到要补充条件 | 一键停止、追加一句纠偏，上下文不断 |
| 业务用户 | 看到回答里的引用标记 | 明确哪些是「原文逐字可追溯」、哪些是模型自述 |
| 质量/运营 | 线上某次回答质量差、需复现与回归 | 把这次 run 一键变成回归用例，跨模型对比不劣化 |
| 管理员 | 大流量下判官拖慢主链 | 把判官外置独立扩容，或临时关闭判定 |
| 运维 | 编排图长运行卡住 | 人工叫停并释放资源 |
| 系统架构师 | 扩缩与灰度 | 判定头/审计/运行态控制可配置、可观测、不破坏分层 |

---

## 3. 功能需求（EARS）

### FR-1 对话运行态控制：停止 / 追加（P0）

| 编号 | 需求 |
| --- | --- |
| FR-1.1 | 系统应在每次对话运行开始时生成并下发稳定 `runId`（服务端 ID 生成器），经 SSE 首个 `event: run` 帧（`{runId, sessionId}`）告知客户端；运行结束（完成/停止/失败）时下发 `event: end`（`{runId, status}`）。`runId` 与 `AiTurnCallContext` 一一对应，供后续 stop/append/query 定位。 |
| FR-1.2 | 系统应提供 `POST /ai/chat/{runId}/stop`（`ai:chat:use` + 会话归属校验），入参 `{mode:"graceful"|"immediate"}`：`graceful` 时置 `RunControl.StopRequested=Graceful`，`AiRunGuardingChatClient` 在**下一个模型步前**移除工具、置 `ToolMode=Auto` 并追加收口指令（复用 `PRD-37` FR-1.1 收口语），基于已有上下文产出终答后正常收尾；`immediate` 时取消当前运行的 `CancellationTokenSource`，中断在途模型流，将已产生增量落库并置 `stopped`。返回 `R<AiChatRunControlAck>`。**注意**：用户主动 `immediate` 必须由运行态句柄标记为「主动停止」并走 `stopped` 收尾，禁止与「客户端断连触发的 `OperationCanceledException`」（静默结束）共用同一分支，否则 §1.1 的 `event: stopped` 验收无法区分。 |
| FR-1.3 | 系统应提供 `POST /ai/chat/{runId}/input`（`ai:chat:use` + 会话归属校验），入参 `{content}`（去空白非空、长度受限），将追加消息写入 `RunControl.PendingInputs`：若在下一个模型步请求前到达，`AiRunGuardingChatClient` 将其合并进该步请求消息副本（作为新的 user 消息），不新开 run、不重置账本编号与配额；若运行已进入终答/已结束，返回 `input_rejected`（含当前 status）。受 `MaxAppendInputs` 与「仅生成中可追加」约束。 |
| FR-1.4 | 系统应提供 `GET /ai/chat/runs/{runId}`（`ai:chat:use` + 归属校验），返回运行态快照 `{runId, status:running|stopping|stopped|completed|failed, appendedCount, startedAt, lastActivityAt}`，用于前端恢复控件状态与断线重连后同步。 |
| FR-1.5 | 系统应保证停止与追加的**幂等与并发安全**：`AiPushChatRunRegistry` 为进程内单例，按 `runId` 存句柄（状态 / 取消源 / `PendingInputs` 有界队列 / counters / timestamps）；重复 stop 返回当前状态不重复取消；对已结束 run 的 append/stop 返回 `run_not_active`；运行结束统一移除释放。 |
| FR-1.6 | 系统应保证停止「不重复落库、不重复扣配额」：`graceful` 走正常收尾（同 `PRD-37` 收口路径，仅一次落库/结算）；`immediate` 落库已产生增量并以 `stopped` 状态收尾，用量按已产生 token 结算，禁止二次结算；非正常失败与用户主动停止用不同状态区分（`failed` vs `stopped`）。 |
| FR-1.7 | 系统应支持编排运行叫停：`POST /ai/orchestration/runs/{runId}/cancel`（`ai:eval:manage`，`[OperLog]`）经 CQRS `CancelAiWorkflowRunCommand`（默认事务，登记 `CommandTransactionInventory` 的 Transactional 类）CAS 迁移 `Running/WaitingForUser → Cancelled`、释放租约；执行端在节点边界（复用 `PRD-37` 剩余墙钟/取消检查点）检测 `Cancelled` 停止推进并写 `run_cancelled` 事件。非活动状态返回当前 status 不报错。 |

### FR-2 回答期引用审计与可信度呈现（P1）

| 编号 | 需求 |
| --- | --- |
| FR-2.1 | 系统应在 `AiResponseFinalizer` 完成 `Snapshot → Mask → IAiCitationBinder` 绑定后，新增只读审计阶段 `IAiCitationAudit.AuditAsync`：对最终回答中每个 `[k]` 引用，取其所绑定的源 Chunk 文本，按归一化口径（折叠空白、统一全半角标点/大小写）判断该引用附近的支撑句是否在源文本中定位，命中记 `verified`，未命中记 `unverified`；**审计绝不重写 `[k]` 编号、不修改绑定集合、不删除 `citations[k-1]`**。 |
| FR-2.2 | 系统应支持审计模式 `Ai:Rag:CitationAudit:Mode∈{warn,strict}`：`warn`（默认）保留全部引用并对 `unverified` 打内部标记、下发可信度摘要；`strict` 将 `unverified` 引用在**下发前**降级为纯文本（去掉 `[k]` 标记且从 `citations` 移除），但保留审计计数。两种模式都不得伪造 `verified`。 |
| FR-2.3 | 系统应在 `event: citations` SSE 帧中追加 `audit` 摘要 `{total, verified, unverified, mode}`（`citations[k-1]` 结构不变，仅新增审计字段），并在落库的助手消息元数据中记录同口径审计结果，供前端渲染可信度角标与运营统计。 |
| FR-2.4 | 系统应新增指标（复用既有 `AI 对话/知识库 Meter`，不新增 Meter 名）：`ai.citation.audit`（tag：result=verified/unverified、mode）、`ai.citation.audit.coverage`（tag 维度不含正文，仅计数比率由聚合得出）；审计过程零额外模型调用（纯文本比对），不新增用例时延门禁风险（单测断言不触发额外 `IChatClient` 调用）。 |
| FR-2.5 | 系统应对「无证据引用」防伪：当 `unverified` 且 `strict` 降级时，前端不得展示该角标为可信；`warn` 模式下前端对 `unverified` 引用展示「来源待核」弱提示；日志/指标不携带引用正文（防泄漏）。 |

### FR-3 重放回归闭环：trace → 数据集 → 漂移告警（P1）

| 编号 | 需求 |
| --- | --- |
| FR-3.1 | 系统应提供 `POST /ai/orchestration/eval/sets/from-run`（`ai:eval:manage`，`[OperLog]`），入参 `{runId, label, expectation?}`，从 `runId` 的 `sys_ai_execution_event` 抽取该次运行的输入（用户问题/节点输入）与实际输出（终答正文、节点输出），生成 `AiEvalSet` + `AiEvalCase`（`SourceRunId=runId` 必填、`ExpectationJson` 默认以该 run 实际输出为基线期望），返回新 `evalSetId`。缺事件/运行非成功终态时拒绝并给明确错误码（仅 `completed`/`stopped` 可作数据源）。 |
| FR-3.2 | 系统应在 `AiEvalSetBuilder` 内新增「trace 装配器」纯函数组件（不注入外部端口、可单测）：`BuildCasesFromEvents(run, events)` 依据事件类型（`message/output/node_finished`）重建用例输入与期望，复用现有 `AiEvalJsonCodec`；不引入新表结构，`SourceRunId` 若既有 `SysAiEvalCase` 无列则经 CodeFirst 增列（空库重建，不兼容旧数据）。 |
| FR-3.3 | 系统应支持「基线对比」：每次 `AiEvalRun` 完成后，将各策略得分与该 `AiEvalSet` 的基线（首次 run 或指定基线 run 的分数）比对；跌破 `Ai:Eval:AutoRegression:DriftThreshold`（默认 0.1）的用例进入 `AiEvalReport` 的 `regressions` 列表并标红，触发一次结构化告警日志（`[LoggerMessage]`）。 |
| FR-3.4 | 系统应支持 `recorded` 策略「一致性校验」：以 `SourceRunId` 的事件 `replay` 载荷装配 `recorded` 回放（复用 `PRD-37` FR-4.5 `AiReplayPorts.WrapRecorded`），断言重放终答与源 run 终答一致（归一化后等于基线）；不一致即该用例 `failed` 并记录 diff 摘要；`recorded` 缺记录按 `REPLAY_RECORD_MISSING` 失败（沿用 `PRD-37` 错误码）。 |
| FR-3.5 | 系统应可配置自动回归：`Ai:Eval:AutoRegression:Enabled`（默认 `false`）开启后，对指定智能体的定时/触发运行（`Source=automation`）结束后可自动 `from-run` 生成用例并入默认回归集；关闭时只保留手工一键生成。本期不新增 Quartz 切片任务（受 `SchedulingConfigArchitectureTests` 约束），自动触发经既有评测入口在请求内完成。 |

### FR-4 判定头可插拔（P2）

| 编号 | 需求 |
| --- | --- |
| FR-4.1 | 系统应把相关性判定抽象为 `IDecisionHead` 端口，提供三实现：`LocalDecisionHead`（将现 `DecisionJudge` 语义迁移/适配，保留 `PRD-37` FR-2.5 的 intent/KeepTopN/side/批降级/熔断按模型键语义）、`RemoteDecisionHead`（HTTP 调用外置判定服务，出站必须经 `OutboundPolicyGuard`，请求/响应结构定义于 Contracts，失败按批降级保留）、`NullDecisionHead`（关闭判定，全量保留候选并标 `head=off`）。 |
| FR-4.2 | 系统应支持 `Ai:Rag:Judge:Head:Mode∈{local,remote,off}` 运行期选路：`remote` 需 `Endpoint`（绝对 http/https，启动期校验，缺失即拒绝该模式）、`TimeoutMs`、`ApiKeySecretRef`（密钥仅部署注入，不入库明文）；`off` 时判官零调用、零用量。选路在唯一装配点解析，业务代码不按模式分支。 |
| FR-4.3 | 系统应保证 `IDecisionJudge` 调用点不变：`LocalDecisionHead` 内部委托 `DecisionJudge`，`IDecisionJudge` 保留为内部契约，避免大面积改 `AiKnowledgeRetrievalPipeline.ApplyDecisionJudgeAsync` 等调用点；新增判官指标 tag `head=local|remote|off`，remote 失败单独计数。 |
| FR-4.4 | 系统应保证 remote 判定头的安全与合规：出站受 `OutboundPolicyGuard` 白名单/公网校验（`OutboundPolicyArchitectureTests`）；请求只发送问题意图与候选片段摘要（脱敏、限长），不发送完整会话与租户密钥；响应解析失败按「该批降级保留」处理。 |

### FR-5 贯穿：安全 / 可观测 / 契约 / 前端 / 门禁

| 编号 | 需求 |
| --- | --- |
| FR-5.1 | 所有新增端点必须：显式返回 `R<T>`（SSE 端点豁免）、动作级权限（stop/append/query 用 `ai:chat:use`；eval/cancel 用 `ai:eval:manage`）、写操作动作级 `[OperLog]`（`OperLogDeclarationArchitectureTests` 白名单按需登记）、落入 OpenAPI 既有分组（`ContractTests` 校验并集）。 |
| FR-5.2 | 运行态控制与追加不得绕过既有安全面：追加内容同样经 `SkipXss` 口径与掩码管线；stop/append 必须校验 `runId` 归属当前用户（会话隔离键 `AiSessionKeys` 同口径），越权与不存在同返回未找到，防 IDOR。 |
| FR-5.3 | 指标登记：新增指标名集中在 `TelemetryNames`（不得字面量构造 `Meter`/`ActivitySource`，`ObservabilityArchitectureTests`）；`AiPushChatRunRegistry` 暴露 `active/running/stopped/appended` 计数指标，维度不含正文。 |
| FR-5.4 | 配置治理：`Ai:Chat:RunControl`（`Enable`/`StopGraceSeconds`/`MaxAppendInputs`/`AppendWindowSeconds`/`MaxPendingInputBytes`）、`Ai:Rag:CitationAudit`（`Enabled`/`Mode`/`MinSnippetOverlap`）、`Ai:Eval:AutoRegression`（`Enabled`/`DriftThreshold`）、`Ai:Rag:Judge:Head`（`Mode`/`Endpoint`/`TimeoutMs`/`ApiKeySecretRef`）均新增 Options 子类 + 校验，落共享文件则同步 `config.manifest.json`（写 consumer 与 level）；违反 `ConfigManifestArchitectureTests`/`ConfigConsumptionArchitectureTests` 即红。 |
| FR-5.5 | 前端：admin/biz/app 补「停止生成」按钮（对接 stop，graceful 默认、长按 immediate）、「运行中追加输入」输入条（受 `append_accepted/rejected` 回执驱动）、引用可信度角标（`verified` 实心/`unverified` 弱化）、admin 评测页「从运行生成用例」与漂移报告；词条按 `pnpm check:i18n` 命名空间归属，不新增硬编码；移动端遵守禁用 PC 包与 Tailwind 原子类约束。 |
| FR-5.6 | 门禁：后端 `dotnet build MudAdmin.slnx` + `ArchTests`/`UnitTests`/模块测试/`Category=Component` 全绿；`contract-gate.ps1 -UpdateBaseline` 更新 OpenAPI 后 `./tools/contract-gate.ps1` 绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 绿（基线更新后 `check:api-drift` 方过）。 |

---

## 4. 系统设计

### 4.1 分层与落点

| 程序集/模块 | 变更 |
| --- | --- |
| `MudAdmin.Api.Contracts` | 新增 `IAiChatRunController`（stop/append/query + `Begin/Bind/Finish/IsOwner` 生命周期契约 + `AiChatRunControlAck`/`AiChatRunSnapshot`/`AiChatRunStatuses`/`AiChatRunErrorCodes` 常量）、`IAiCitationAudit`（`AuditAsync(answer, citations, mode, ct)` 输入输出 DTO）、`IDecisionHead`（判定头契约 + Remote 请求/响应）、`AiReplayPorts`/`AiEval` 相关 DTO 扩展；`AiChatRequest` 增可选 `ChatRunId`（仅一致性校验，服务端仍权威生成）；`AiEvalCase` 复用既有 `SourceRunId` 列 |
| `MudAdmin.Application` | `CancelAiWorkflowRunCommand`（模块侧实为 `AiOrchestration`，见下）；交互运行句柄随 `AiTurnPreparation.Run`/`AttemptScope` 下发，无需跨层抽象 |
| `MudAdmin.AI` | `AiPushChatRunRegistry`（单例，运行态注册）、`AiRunGuardingChatClient` 增加步前「stop/append」检查与收口/注入逻辑、`AiTurnEngine`/`AiTurnPushCoordinator` 接运行态登记与 `run`/`stop`/`input` 控制帧、`AiResponseFinalizer` 后接 `AiCitationAudit`（实现 `IAiCitationAudit`）、`LocalDecisionHead`/`RemoteDecisionHead`/`NullDecisionHead` 与选路、`AiEvalSetBuilder` 增 trace 装配器 + 基线对比组件 |
| `modules/AiOrchestration` | `CancelAiWorkflowRunCommand/Handler`（默认事务 + `CommandTransactionInventory` 登记，CAS 迁 `Cancelled`）、执行端节点边界检查 `Cancelled`、`run_cancelled` 事件类型、`AiEvalController`/`AiOrchestrationController` 新端点（`from-run`、`cancel`）、`AiEvalService` 接入 trace 装配与基线对比 |
| `MudAdmin.SharedKernel` | `AiOptions` 新子节（RunControl/CitationAudit/AutoRegression/Judge.Head）、`TelemetryNames` 新指标名、配置校验规则（`AiPlatformConfigRules`/`AiKnowledgeRetrievalConfigRules`，注意类有效行 ≤350 预算） |
| `hosts/MudAdmin.Api` | `AiChatController` 增 stop/append/query 端点与 `run` 控制帧；`AiChatStreamClient`/`IAiChatStreamClient` 暴露 `runId` 并与注册表联动（若实现位于宿主则同步） |
| 前端 `packages/{contracts,ai,core}` + 三端 | 契约类型、停止/追加控件、引用角标、评测 trace 生成与漂移报告 |

### 4.2 数据模型（CodeFirst 自动同步，无旧数据迁移）

| 表/字段 | 变更 | 说明 |
| --- | --- | --- |
| 对话运行态 | **不新增表**（进程内 `AiPushChatRunRegistry`） | 单实例内存注册，`runId→AiChatRunHandle`；运行结束即移除；不落库以避免热路径写放大。多实例演进见 §8 R-1 |
| `sys_ai_workflow_run.status` | 无结构变更，新增取值 `Cancelled`（复用既有状态列） | 停止经 CAS 迁移；写 `run_cancelled` 事件 |
| `sys_ai_eval_case` | **复用既有列** `source_run_id`（bigint，nullable，`SysAiEvalCase.cs:33` 已在库） | `from-run` 生成用例时写入，`recorded` 策略据此取事件载荷；本次不新增列 |
| `sys_ai_execution_event.event_type` | 新增 `run_cancelled`（对话侧运行态不落库，不新增对话事件；仅编排侧落） | 编排停止审计；时间线类型集合同步 |

### 4.3 端口与关键契约

```csharp
// MudAdmin.Api.Contracts（实际签名，与 AiChatRunContracts.cs / IAiCitationAudit.cs / IDecisionHead.cs 一致）
public interface IAiChatRunController
{
    Task<AiChatRunControlAck> StopAsync(long runId, string mode, CancellationToken ct = default);
    Task<AiChatRunControlAck> AppendAsync(long runId, string content, CancellationToken ct = default);
    Task<AiChatRunSnapshot?> GetAsync(long runId, CancellationToken ct = default);

    // 控制器在 SSE 入口登记并绑定异步流，收尾统一移除；归属校验由调用方（授权层）组合超管旁路
    Task<AiChatRunSnapshot?> BeginAsync(string? sessionId, CancellationToken ct = default);
    IDisposable? Bind(long runId);
    Task BindSessionAsync(long runId, string sessionId);
    Task FinishAsync(long runId, string status, CancellationToken ct = default);
    Task<bool> IsOwnerAsync(long runId, long userId, CancellationToken ct = default);
}

public interface IAiCitationAudit
{
    Task<AiCitationAuditResult> AuditAsync(string answer, IReadOnlyList<AiChatCitation> citations,
        string mode, CancellationToken ct = default);
}

public interface IDecisionHead
{
    Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request, CancellationToken ct = default);
}
```

- 停止模式不新建枚举：入参复用 `AiPushStopModes`（`graceful`/`immediate`）；状态镜像复用 `AiChatRunStatuses`，错误码复用 `AiChatRunErrorCodes`。
- `AiPushChatRunRegistry`（`MudAdmin.AI` 单例）实现 `IAiChatRunController`（业务侧组合）：以 `runId` 定位 `RunControl`，`StopAsync` 设置信号或取消 `Cts`，`AppendAsync` 入队 `PendingInputs`，`GetAsync` 投影快照。
- `AiRunGuardingChatClient` 在每次模型步前读取尝试作用域上的 `IAiTurnRunHandle`：`TryConsumeGracefulStop()` 命中时代理克隆 `ChatOptions` 去工具并追加收口指令；`TryDequeuePendingInput()` 非空时把队列内容合并进消息副本（每条独立 user 消息），清空队列；`immediate` 由引擎链接的句柄取消源触发 OCE 中断。
- `LocalDecisionHead` 适配 `IDecisionJudge`；装配点按 `Ai:Rag:Judge:Head:Mode` 选实现，调用点只依赖 `IDecisionHead`（`AiKnowledgeRetrievalPipeline` 注入处切换）。

### 4.4 核心流程

**停止（graceful）**：客户端 `POST /ai/chat/{runId}/stop {mode:graceful}` → 鉴权+归属校验 → `registry.Stop(graceful)` 置信号 → `AiRunGuardingChatClient` 下一步前读信号 → 克隆 `ChatOptions` 去工具+收口指令 → 模型产出终答 → `AiResponseFinalizer`（绑定+审计）→ 正常落库/结算 → SSE `event: stopped` + `event: end{status:stopped}` → `registry.TryRemove`。

**停止（immediate）**：`registry.Stop(immediate)` → `Cts.Cancel()` → 在途流 OCE → `AiTurnEngine` `catch(OperationCanceledException) when runControl.Immediate` → 已产生增量落库、`stopped`、按已产生 token 结算 → SSE `event: stopped`。

**追加**：`POST /ai/chat/{runId}/input {content}` → 校验运行中 + 次数/字节上限 → 入 `PendingInputs` → 下一步合并进请求消息 → SSE `event: input_accepted`；已终答/结束 → `input_rejected`。

**引用审计**：`AiResponseFinalizer` 绑定后 → `IAiCitationAudit.AuditAsync`（逐 `[k]` 取源文本，归一化定位）→ 产出 `audit{total,verified,unverified,mode}` → `warn` 原样下发 / `strict` 降级 unverified → `event: citations`（含 `audit`）+ 落库元数据 + 指标。

**trace→回归**：`POST .../sets/from-run {runId}` → 校验 run 终态 → `AiEvalSetBuilder.BuildCasesFromEvents(run, events)` → 落 `AiEvalSet/Case(SourceRunId)` → 触发 `AiEvalService.BatchRun` → 各策略执行 → `AiEvalReportComposer` 预算基线 diff → `regressions` + 告警。

**编排叫停**：`POST .../runs/{runId}/cancel` → `CancelAiWorkflowRunCommand`（CAS `Running/WaitingForUser→Cancelled`，释放租约）→ 执行端节点边界检测 `Cancelled` → 停止推进 → `run_cancelled` 事件 + 时间线。

### 4.5 配置清单（新/改，全部登记）

| 键 | 默认 | 校验 | 消费方 |
| --- | --- | --- | --- |
| `Ai:Chat:RunControl:Enabled` | `true` | bool | 对话运行态控制总闸 |
| `Ai:Chat:RunControl:StopGraceSeconds` | `5` | 1~60 | graceful 停止收口等待上限 |
| `Ai:Chat:RunControl:MaxAppendInputs` | `3` | 1~10 | 单轮追加次数上限 |
| `Ai:Chat:RunControl:AppendWindowSeconds` | `120` | 10~600 | 可追加时间窗 |
| `Ai:Chat:RunControl:MaxPendingInputBytes` | `8192` | 256~65536 | 单条追加内容上限 |
| `Ai:Rag:CitationAudit:Enabled` | `true` | bool | 引用审计总闸 |
| `Ai:Rag:CitationAudit:Mode` | `warn` | `warn`/`strict` | 未命中引用处置 |
| `Ai:Rag:CitationAudit:MinSnippetOverlap` | `0.6` | 0~1 | 支撑句定位阈值 |
| `Ai:Eval:AutoRegression:Enabled` | `false` | bool | 自动回归 |
| `Ai:Eval:AutoRegression:DriftThreshold` | `0.1` | 0~1 | 漂移告警阈值 |
| `Ai:Rag:Judge:Head:Mode` | `local` | `local`/`remote`/`off` | 判定头选路 |
| `Ai:Rag:Judge:Head:Endpoint` | 空 | 绝对 http/https，`remote` 时必填 | 外置判定头地址 |
| `Ai:Rag:Judge:Head:TimeoutMs` | `8000` | 500~60000 | remote 判定超时 |
| `Ai:Rag:Judge:Head:ApiKeySecretRef` | 空 | 部署密钥引用，不入明文 | remote 鉴权 |

---

## 5. 一步到位重构策略（项目未发布）

1. **无过渡双轨**：对话运行态控制仅新增端点与内存注册，不保留旧「仅断连取消」的隐式语义分支；引用审计统一走新增阶段，不保留「关闭审计」的旧代码路径（用配置 `Enabled` 控制行为而非删代码双轨）。
2. **`SourceRunId` 直接加列**：`sys_ai_eval_case` 空库重建，不迁移旧评测数据。
3. **判定头一次切换**：`IDecisionJudge` 保留内部契约，但对外调用点统一切到 `IDecisionHead`；`Diagnosis` 中 `DecisionJudge` 不再被外部直接注入（装配唯一来源）。
4. **运行态控制不落库**：明确单实例内存语义并在文档标注多实例演进约束，避免半分布式伪实现。
5. **同一重构窗口**：与 `PRD-37` 未完成工作包一并推进，护栏链落点复用其 `AiRunGuardingChatClient`，不重复建链。

---

## 6. 实施工作包与顺序

| 工作包 | 内容 | 依赖 |
| --- | --- | --- |
| W1 运行态基础（P0） | `AiChatRunRegistry`、`IAiChatRunController`、`runId` 下发与 `run/end` 控制帧、`AiRunGuardingChatClient` 步前 stop 收口、`AiChatController` stop/query 端点 | `PRD-37` 护栏链（已实施） |
| W2 追加输入（P0） | `PendingInputs` 队列、步前合并、`/input` 端点与 `input_accepted/rejected`、上限与幂等 | W1 |
| W3 引用审计（P1） | `IAiCitationAudit` 实现、`AiResponseFinalizer` 后接、`citations` 帧 audit 摘要、`warn/strict`、指标与前端角标 | `PRD-37` 绑定器 |
| W4 重放回归（P1） | trace 装配器、`from-run` 端点、`SourceRunId` 列、基线对比与漂移告警、`recorded` 一致性校验 | `PRD-37` recorded 回放 |
| W5 判定可插拔（P2） | `IDecisionHead` 三实现与选路、remote 出站合规、指标 tag | `PRD-37` 判官语义 |
| W6 编排叫停（P2） | `CancelAiWorkflowRunCommand`、执行端 `Cancelled` 检测、`run_cancelled` 事件、端点 | `PRD-34` 运行模型 |
| W7 收尾（贯穿） | 配置/manifest、指标登记、OpenAPI/黄金报文基线、前端三端、需求基线修订 | 全部 |

**推荐顺序**：W1 → W2 → W3 → W4 → W5 → W6 → W7，一次性整体交付，中间态不单独发布。

---

## 7. 测试与验收

### 7.1 自动化测试矩阵

- **运行态控制**：`AiChatRunRegistry` 单测（stop 幂等、append 上限、结束清理、越权拒绝）；`AiRunGuardingChatClient` 用脚本化 `IChatClient` 断言 graceful 下一步去工具+收口产出正文、immediate 触发 OCE 且增量不重复、append 合并进下一步消息且账本/配额不重置；`AiChatController` 端点契约测试（权限/归属/OpenAPI）。
- **引用审计**：给 Fake 绑定结果，断言 `verified/unverified` 判定正确、`strict` 降级移除标记且从 `citations` 移除、`warn` 原样保留、审计零 `IChatClient` 调用、指标计数正确；引用正文不出现在日志/指标。
- **重放回归**：`BuildCasesFromEvents` 纯函数用例（输入/期望重建、终态过滤）；`from-run` 端点幂等与错误码；`recorded` 一致性断言（同 run 输出一致率 100%）；漂移阈值触发 `regressions` 与告警日志（注入 `TimeProvider` fake）。
- **判定头**：三实现选路单测（`off` 零调用、`remote` 失败批降级保留、`local` 语义等同 `DecisionJudge`）；`RemoteDecisionHead` 出站被 `OutboundPolicyGuard` 拦截私网；启动期 `remote` 缺 endpoint 拒绝。
- **编排叫停**：CAS 迁移单测（活动→Cancelled 成功、非活动返回当前态、并发只一方成功）；执行端节点边界检测 `Cancelled` 停推进、写 `run_cancelled`、不重复落库。
- **架构门禁**：`OperLogDeclarationArchitectureTests`、`AuthorizationArchitectureTests`、`ObservabilityArchitectureTests`（指标名引用注册表）、`ConfigManifest/ConsumptionArchitectureTests`、`AiChatArchitectureTests`（`AiTurnEngine` 当前 9 参且不得超 10、MAF 类型边界）、`WorkflowStructureArchitectureTests`（不因新增类超预算）。

### 7.2 验收清单（DoD）

- [ ] 流式对话运行中可 stop（graceful/immediate）、可 append，控制帧与状态快照正确，SSE 与落库一致。
- [ ] 引用审计 `verified/unverified` 正确、`warn/strict` 行为符合、编号未被重写。
- [ ] `from-run` 生成用例、`recorded` 一致性 100%、漂移告警触发。
- [ ] 判定头 `local/remote/off` 选路生效、remote 出站合规、off 零调用。
- [ ] 编排运行可 cancel、CAS 幂等、执行端停止推进。
- [ ] 上述端点权限/OperLog/OpenAPI 分组齐备；`gate.ps1 -Profile Full` 与前端门禁全绿；`PRD-37` 机制零回归。

---

## 8. 风险与开放问题

| 编号 | 风险/问题 | 处置 |
| --- | --- | --- |
| R-1 | 运行态控制为进程内单实例，多实例部署下 stop/append 无法跨节点 | 本期明确定案单实例；多实例演进需以 Redis 发布 + 各节点订阅，届时另立方案（不半实现） |
| R-2 | MAF `FunctionInvokingChatClient` 内部循环步间钩子可用性依赖 `PRD-37` 护栏链落点 | 复用 `AiRunGuardingChatClient`（已在库）为唯一控制点，W0 先以脚本化客户端验证步间可插；若 MAF 版本行为变化，控制退化为「轮次边界停止」（graceful 仍可用，immediate 依赖 CTS） |
| R-3 | 引用审计「支撑句定位」可能误判（改写导致原文不连续） | 采用归一化子串 + 词项覆盖阈值双判据，默认 `warn` 不误删；阈值可配；先 `warn` 观测误报率再考虑 `strict` |
| R-4 | trace→回归「以实际输出为期望」可能固化坏答案 | 期望可用工单/人工校正（`expectation?` 可覆盖）；漂移告警仅提示不自动通过 |
| R-5 | remote 判定头引入出站与数据外发合规风险 | 强制 `OutboundPolicyGuard`、只发脱敏摘要、密钥部署注入、失败批降级；默认 `local` |
| R-6 | 追加输入若在模型流中到达，可能仅能在下一步生效 | 文档明确「下一步边界生效」语义（与 RAGFlow late-input 一致）；前端提示「将在下一步生效」 |
| R-7 | 新增端点触碰 OpenAPI 分组/权限/OperLog 门禁 | 全部动作级声明并更新基线，W7 统一过 `contract-gate.ps1` |

---

## 附录 A · RAGFlow 借鉴映射与出处（Apache-2.0）

| 本方案条目 | RAGFlow 参照（Go） | 移植/借鉴方式 |
| --- | --- | --- |
| FR-1.x 运行态控制 | `internal/harness/core/agent_loop.go`、`agent_loop_push.go`、`agent_loop_preempt.go`、`agent_loop_stop.go`（preemptController / stopController / lateItems / turn lifecycle） | 移植「运行中抢占、优雅/立即停止、迟到输入」语义；以自研 `AiChatRunRegistry` + `AiRunGuardingChatClient` 实现，不引 harness、不改 MAF 主链 |
| FR-2.x 引用审计 | `internal/agentic_rag/citations.go`（显式 provenance 逐字核对 + 机械 `[ID:N]`） | 借鉴「逐字可验证」审校思想；本仓在 `AiResponseFinalizer` 后做只读审计，不重写绑定器、不引 embedding 猜测 |
| FR-3.x trace→回归 | `internal/harness/replay/*`、`internal/harness/events/*`、`internal/harness/core/evals/*`（trace → 回归数据集、RunReplayEval） | 借鉴「生产 trace 转回归集 + 多策略比对 + 漂移」闭环；复用本仓 `AiEvalService`/`recorded` 回放 |
| FR-4.x 判定可插拔 | `internal/agentic_rag/decisionhead/{decisionhead,remote,local}.go`（local/remote 判定头） | 移植「判定头可外置」抽象为 `IDecisionHead` 三实现；remote 出站走本仓 `OutboundPolicyGuard` |

> 移植声明：以上均为**设计/语义级借鉴**，不直接复制 Go 源文件；如实现代码与 RAGFlow 受版权保护的表达近似，须在文件头标注 Apache-2.0 出处与本 PRD 条目编号。

---

## 附录 B · 代码证据索引（实现时逐项核对）

| 区域 | 关键文件（当前仓） |
| --- | --- |
| 对话入口/控制器 | `backend/hosts/MudAdmin.Api/Controllers/AI/AiChatController.cs:37,54,103,131-134`（无 stop/append，取消仅靠断连）；`AiSessionController.cs`、`AiAgentRunController.cs` |
| 对话状态机/护栏 | `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnEngine.cs`（9 参构造、上限 10、`IAiSubAgentInvoker`）、`AiTurnPlanner.cs`、`AiTurnPushCoordinator.cs`、`AiTurnStreamPump.cs`、`AiRunGuardingChatClient.cs`、`AiRetryingChatClient.cs`、`AiRunGuardOptions.cs` |
| 引用绑定/审计 | `backend/framework/MudAdmin.Api.Contracts/AI/IAiCitationBinder.cs:23`、`IAiSentenceCitationAnnotator.cs`、`IAiClaimFilter.cs`；`MudAdmin.AI/Chat/Turns/AiResponseFinalizer.cs` |
| 判定 | `backend/framework/MudAdmin.AI/Retrieval/DecisionJudge.cs:25-90`、`AiJudgeCircuitBreakerRegistry.cs`；`AiKnowledgeRetrievalPipeline.ApplyDecisionJudgeAsync`（调用点） |
| 编排运行/事件/评测 | `backend/modules/AiOrchestration/Core/Runtime/AiOrchestrationRunner.cs`、`AiWorkflowRunner.cs`；`Domain/SysAiWorkflowRun.cs`、`SysAiExecutionEvent.cs`、`SysAiEvalSet.cs`、`SysAiEvalCase.cs`、`SysAiEvalRun.cs`；`Runtime/Eval/AiEvalService.cs`、`AiEvalSetBuilder.cs`、`AiEvalReportComposer.cs`；`Api/Controllers/AiOrchestrationController.cs`、`AiEvalController.cs` |
| 契约/配置/门禁 | `Api.Contracts/AI/AiEvalContracts.cs:63,85`（`AiEvalStrategy(…ReplayMode…)`、`IAiEvalExecutionPort`）、`AiOrchestrationPorts.cs:287,299`（`CitationBinder`、`IAiOrchestrationRunner`）、`AiAgentContracts.cs:207`（`AiPublishedAgent`）、`AiAgentContracts`（`IAiSubAgentInvoker`）；`MudAdmin.SharedKernel/Options/AiOptions.cs`；`backend/config.manifest.json`；`backend/tests/MudAdmin.ArchTests/*`、`ContractTests/Baselines/*`；`docs/需求说明-05-AI.md`、`-06-AI知识库.md` |

---

*文档结束。本方案与 `PRD-37` 同一重构窗口实施；任何实现偏差须回写正文与附录 B，保持「代码事实优先于文档」的仓库约定。*