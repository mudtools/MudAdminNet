# PRD-37 · AI 智能体与知识库 RAGFlow 深度对齐方案（证据链 / 长程检索 / 编排运行时增强）

> 定位：承 `PRD-33`（Agentic 检索）、`PRD-34`（声明式编排 + 检查点 + 事件/回放/评测）、`PRD-35`（知识编译 + 导航检索 + 图谱本体 + 中间件/动态工具/Push）与《AI知识库-Bug修复与功能完善方案》之后，面向本轮 RAGFlow Go 源码深潜复核确认的**下一层差距**——原子事实（Claim）证据链、长程 Agentic 检索可靠性、检索证据治理算法、编译语义合并/缓存、编排节点重试/时间旅行/确定性回放、模型与工具运行时护栏。本方案所有设计以代码现状为基线，不重复既有已验收能力。

| 项 | 内容 |
| --- | --- |
| 文档版本 | v1.1（2026-12-28，四视角联合评审修订） |
| 角色 | 产品经理 + 系统架构师 + 高级程序员 + 质量保障（联合评审） |
| 状态 | 现行实施基线（评审已通过；按"一步到位重构"分工作包落地） |
| 适用代码 | `backend/modules/AIKnowledge/*`、`backend/modules/AiOrchestration/*`、`backend/framework/MudAdmin.AI/*`、`backend/framework/MudAdmin.Api.Contracts/*`、`backend/framework/MudAdmin.Application/*`、`backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs`、`backend/framework/MudAdmin.Hosting/Configuration/*`、`backend/config.manifest.json`、`backend/appsettings*.json`、前端 `frontend/packages/{contracts,ai,core}` 与三端相关视图 |
| 前置依据 | 2026-12-28《MudAdmin 与 RAGFlow Go 智能体/知识库全链路对比（代码级）》；`PRD-34` v1.3；`PRD-35` v1.1；`PRD-36`；《AI知识库-高阶能力对齐验收记录》；`docs/需求说明-05-AI.md`、`docs/需求说明-06-AI知识库.md` |
| 借鉴来源 | RAGFlow `internal/harness/*`、`internal/agentic_rag/*`、`internal/agent/*`、`internal/ingestion/component/knowledge_compiler/*`（Apache-2.0，移植登记见附录 A） |
| 约束前提 | **项目未发布**：不兼容历史数据、不保留过渡双轨、不维护旧配置键/旧工具入参；允许 CodeFirst 重建表结构、编译 digest 升版 `v3 → v4` 并要求全量重编、旧路径在同窗口删除 |

---

## 0. 审查结论与基线

### 0.1 承接关系（避免重复计功）

| 能力 | 归属 | 本文动作 |
| --- | --- | --- |
| Agentic 多步检索基础循环、`RetrievalToolSource` 五工具、`GraphToolSource` 三工具、Claim Filter（答案侧无证据句过滤）、稳定 `[ID:n]` 账本 | PRD-33 / PRD-35 / AI知识库 Phase 5（已验收，机制口径） | **复用**；修复预算被钳制、升级判官与证据去重、升级工具协议，不另建第二套账本/编号 |
| 声明式 DAG、16 类组件、检查点/HITL、延迟流式、事件溯源/replay diff/评测 | PRD-34（已实施 S1~S5） | **复用**；补节点级重试、运行时墙钟一致性、检查点 fork/状态覆写、recorded 回放 |
| 知识编译（Structure/PageIndex/Wiki/Entity/Relation/OntologyAssertion）、结构/图谱导航、编译设置端点 | PRD-35 FR-A/FR-B/FR-D（已验收，默认部分关闭） | **复用**；新增 Claim 编译、图谱语义合并、编译 LLM 缓存；digest 升 v4，不做旧产物兼容 |
| 可组合中间件、动态工具检索、Push 运行、模型/工具解析与授权 | PRD-35 FR-E/F/G | **复用**；升级工具检索评分、工具并发能力分级、模型步数/重试/合成护栏 |
| 分块、索引流水线、混合检索（WeightedSum/RRF/Knn）、父子提升、权限下推 | PRD-RAG-01 / AI知识库方案 | **不动**；只新增编译与检索工具层的证据服务 |
| **原子事实 Claim 编译与证据链** | **本文 FR-3** | 新增 |
| **长程 Agentic 预算/必调工具/意图判官/证据去重/看门狗** | **本文 FR-1、FR-2** | 新增/重构 |
| **编排节点重试、检查点 fork、recorded 回放** | **本文 FR-4** | 新增 |
| RAPTOR 摘要树、Hyperedge 超边展开、多引擎检索适配 | 本期不做 | 列入非目标，原因见 §1.2 |

### 0.2 本次审查确认的缺陷与差距（代码事实）

> 结论来自 2026-12-28 对当前仓库源码的逐文件取证；旧 PRD 中已落地项不再列为差距。

| 编号 | 类型/优先级 | 差距或缺陷（代码事实） | 证据 | 影响 |
| --- | --- | --- | --- | --- |
| G-01 | 配置缺陷 / P0 | Agentic 预算被错误钳制：`AiAgenticBudget.Create` 取 `min(档位轮次, Ai:Rag:AgenticMaxRounds=3, Ai:Tools:MaxCallsPerTurn=8)`，低/中/高档实际最高仅 3 轮；RAGFlow `agentic_rag` 默认 120 轮 | `MudAdmin.AI/Chat/Turns/AiAgenticBudget.cs:11-45`、`AiOptions.cs:639`、`AiOptions.cs:149` | 开启 Agentic 后 2~3 次检索即耗尽，多跳问题不可用，价值无法兑现 |
| G-02 | 能力缺口 / P0 | 模型工具循环无独立“模型步数”硬上限与强制收口；仅靠工具层拦截后期待模型自觉停止；PRD-35 验收记录亦自认此限制 | `AiModelTurnRunner.cs:33-90`（MAF `ChatClientAgent` 内部循环）、`AiTurnEngine.cs`、验收记录 §6 | 模型反复调用被拦截工具时可能空转或不收口，成本/时延不可控 |
| G-03 | 能力缺口 / P0 | 无模型级重试与部分输出守卫：仅在流式首帧前失败时直接走降级链；无瞬态错误分类、退避重试；无“部分输出后不重试”保护 | `AiTurnEngine.cs:562-584`、`AiModelFallbackResolver.cs`、`AiModelTurnRunner.cs:99-145` | 供应商 429/5xx/网络抖动直接失败或误降级，长程任务稳定性差 |
| G-04 | 能力缺口 / P0 | 轮次/工具预算耗尽且无正文时直接空回或失败，无确定性终答合成兜底；RAGFlow 用独立 `SynthModel` + 空闲/总超时合成并防止 failover 冷却污染 | `AiTurnEngine.cs` 收尾路径、`AiResponseFinalizer.cs`；RAGFlow `agentic_rag/agent.go:1808-1960` | 用户拿到空响应或叙述尾巴，答案质量不可控 |
| G-05 | 能力缺口 / P1 | 证据账本只按 `chunkId` 去重编号，重复命中仍可能重发正文；无 `(chunkId, textHash)` 级去重、无“已展示未精读”看门狗、无会话级不可用工具摘除 | `AiRetrievalLedger.cs:39-150`、`RetrievalToolSource.cs` | 多轮检索重复膨胀上下文；无效工具持续消耗轮次 |
| G-06 | 算法缺陷 / P1 | `DecisionJudge` 仅按整轮问题给全候选打分：无单次工具调用 `intent`、无 `KeepTopN` 头部豁免、无按侧（snippet/deep_read/claim）分类；**熔断状态是进程级静态变量，跨模型/租户共享**；单批失败整次降级 | `DecisionJudge.cs:36-140` | 误删高排名头部、跨租户互相熔断、多跳中间步骤被整轮问题误判为不相关 |
| G-07 | 契约缺陷 / P1 | `read_chunk` 仅支持单个 `documentId + chunkId`，不支持锚点数组 + 邻域窗口 + `raw`；且分段/文档主键用 `long` 传参，存在 JS 安全整数精度风险 | `RetrievalToolSource.cs:70-110`、`Tool.GetFunctionsAsync` 闭包签名；需求 06 引用口径要求 ID 对外字符串 | 无法“定位后窗口精读”，大 ID 精度丢失导致读错分段 |
| G-08 | 契约缺口 / P1 | 检索/导航工具无 `intent` 参数，模型无法向判官说明“本次调用要查什么”，判官只能复读总问题；`navigate_tree`（本仓真实工具名，原稿误写为 RAGFlow 的 `navigate_structure`，下文统一修正）不返回 Claim 行 | `RetrievalToolSource.cs`、`GraphToolSource.cs`、`KnowledgeStructureReader.cs`；RAGFlow `tool_*.go` 声明 `intent` | 推理中间步骤证据被过滤、导航产物只能用标题/摘要而无法直接引用事实 |
| G-09 | 能力缺口 / P1 | 知识编译只有结构树/页索引/Wiki 文档章节/实体关系/本体三元组，**无 Claim 原子事实行与逐字证据门**；导航/检索无法“先给结论 + 原文引文 + 分段引用” | `AiKnowledgeCompileExecutor.cs`、`AiKnowledgeCompileStore` 端口、`Domain/AiKnowledge*` 无 Claim 实体 | 长文档需整块精读，token 成本高；无法保证证据逐字可追溯 |
| G-10 | 算法缺口 / P1 | 图谱实体合并仅按归一化名称精确去重；无余弦/相似候选 + LLM 批裁决 + 别名回写关系端；无“合并不得丢数字/日期/单位”不变量 | `AiKnowledgeGraphExtractor.cs`、`Domain/AiKnowledgeEntity.cs`（按 `normalized_name+type` 唯一索引）；RAGFlow `structure/merge.go` | 同义异名实体无法合并、合并易丢信息 |
| G-11 | 成本缺陷 / P1 | Wiki/图谱/本体抽取无 prompt-keyed 编译缓存，文档重编全量重复调用 LLM；无增量节输入级复用 | `WikiSummarizer.cs:14-117`、`KnowledgeWikiSummarizer.cs`、`AiKnowledgeGraphExtractor.cs` | 重编成本与延迟随文档数量线性放大 |
| G-12 | 运行时缺口 / P1 | 编排节点无重试策略：`RunBranchAsync` 处理器执行一次失败即按 `failFast` 剪枝；无退避、无重试事件、无“仅幂等节点可重试”编译约束 | `AiWorkflowRunner.cs:491-611`；RAGFlow `graph/graph` `NodeOptions.RetryPolicy` | 偶发超时/模型抖动直接导致节点失败与整图失败，长图鲁棒性差 |
| G-13 | 运行时缺陷 / P1 | 整场墙钟预算只在就绪循环顶部检查，单节点仍用固定 `NodeTimeoutSeconds`，不会把“剩余墙钟”注入节点 CTS；并行分支可能超预算启动 | `AiWorkflowRunner.cs:272-309`、`:540-580`、`AiOrchestrationOptions.cs` | 墙钟预算不可硬收敛，长节点/并行批可明显越限 |
| G-14 | 能力缺口 / P1 | 检查点只支持 `GetLatest/List` 与“最新点续跑”；无按检查点 fork、无运行状态快照读取、无受控状态覆写；回放只有时间线/画布重建/diff，无执行重放（**本期已补齐**：`AiCheckpointForkService` 支持任意非挂起点 fork 并写 `node_forked` 审计；`recorded` 模式经 `AiReplayPorts.WrapRecorded` 确定性重放模型/工具端口） | `IAiWorkflowCheckpointStore.cs`、`AiReplayService.cs`、`AiReplayStateBuilder.cs`、`AiEvalExecutionAdapter.cs` | 无法从失败点分支调试、无法做确定性回归，评测每次真实调模型成本高且不可复现 |
| G-15 | 算法/安全 / P1 | `grep_chunks` 使用回溯 `Regex` + 1s 超时 + 256 长度上限，未限制 lookaround/backref/有界重复，复杂模式仍可能触发逐块超时与线程池压力；正则未统一大小写语义 | `AiKnowledgeGrepReader.cs:15-115`；RAGFlow `tool_grep_chunks.go` 使用受限正则并给出语法约束 | 恶意/低质量模式导致全库扫描中断与性能风险 |
| G-16 | 运行时缺口 / P1 | 工具并发无能力分级：`AiToolDescriptor` 无只读/写/执行/网络能力位；MAF/框架并发批次中写动作可能并发进入提案槽位 | `IAiToolCatalog.cs:12`、`AiToolDescriptors.cs`、`AiMiddlewareAIFunction.cs`、`AiToolProposalState` | 并发写工具可能覆盖提案或重复副作用 |
| G-17 | 算法缺口 / P2 | 动态工具检索仅名称/描述 `Contains` 子串匹配，无分词加权、无 `+required` / `select:` 语法 | `DynamicToolSearchMiddleware.cs:49-68`；RAGFlow `middlewares/dynamictool/toolsearch` | 大工具库检索结果差，元工具命中率低 |
| G-18 | 可观测缺口 / P2 | 编译 Claim/判官熔断隔离/Agent 步数与重试/合成兜底/节点重试均无独立指标与事件（recorded 回放已有 `ai.replay.recorded_call`、diff 已有 `ai.orchestration.replay.diff`） | `TelemetryNames.cs`、`AiOrchestrationMetrics.cs`、`AiChatMetrics.cs` | 无法定位“为什么没答/为什么慢/为什么多花钱” |

### 0.3 产品经理视角

- 用户可感知的核心问题是**长任务答不完、答不准、答得贵**：多跳问答 3 轮就停（G-01）；工具偶发抖动整轮失败（G-03/04）；上下文重复塞入同一证据（G-05）；导航到了章节却还要整块精读（G-09）；检索结果被误杀或跨租户互相熔断（G-06）。
- 价值的排序应是：**先把已有 Agentic/编排链路跑对（P0）→ 再把证据链补深（P1）→ 最后把调试/回归效率做高（P1/P2）**。不先做新范式，先修“已承诺能力不可用/不可靠”的缺陷，否则高阶能力只会放大成本。
- 以下默认姿态保持务实：
  - `Ai:Rag:AgenticRetrievalEnabled`（既有总闸）默认仍为 `false`（沿用“默认不放量”口径），但其内部预算/判官/工具必须修到开启即好用；
  - `Ai:Rag:Compile:Claims:Enabled` 默认 `true`（与 `WikiSummaryEnabled` 同为编译底座价值，按库可关；模型缺失/超限自动降级不阻断索引）；
  - `Ai:Rag:Agentic:CompiledProbeEnabled` 默认 `false`（额外一次合成+校验模型调用，需真实评测达标后再决定默认开启，沿用图谱收益闸门文化）；
  - `Ai:Rag:Compile:GraphMerge:Enabled` 默认 `true`（仅在 `GraphEnabled` 开启的库生效，批裁决失败降级保留双实体）。
- 发布验收必须给出**可复现的真实评测数字**（多跳命中/引用准确率/单题 token 成本），不以“机制就绪”替代收益。

### 0.4 系统架构师视角：一步到位重构决策

1. **不再引入第二套框架或图引擎**。RAGFlow `internal/harness` 在本仓库未接入生产（全仓外部引用为 0），生产已由 MAF（单节点/单 Agent）+ 自研轻量 DAG 构成；本期只借鉴其“模型包装链、节点重试、状态检查/分叉、事件回放”设计思想，不引入 `harness` 或 eino。
2. **模型护栏做在 MAF 围栏内部显式 FICC 内侧的 `IChatClient` 装饰层**（W0 Spike 已按 MAF 1.28 / MEAI 10.11.1 包契约定案）：`AiAgentFactory` 显式设置 `ChatClientAgentOptions.UseProvidedChatClientAsIs = true`（MAF 官方文档明确该模式用于自定义装饰栈，`AllowConcurrentInvocation` 等须直接配在自建 FICC 上），构造链为 `FunctionInvokingChatClient`（`AllowConcurrentInvocation=true`、`MaximumIterationsPerRequest` 设为高于步骤软上限的安全兜底值，如 `MaxModelSteps + 4` 避免框架先抛迭代异常）→ `AiRunGuardingChatClient`（步骤计数/超步去工具强制收口/必调首检索 ToolMode）→ `AiRetryingChatClient`（首增量前预取重试/瞬态分类/TimeProvider 退避）→ provider 裸 `IChatClient`。**顺序硬约束**：护栏装饰器必须在 FICC **内层**，否则 `agent.RunAsync` 一次用户请求只触发外层一次 `GetResponseAsync`，计到的只是 1 次外层调用而非每次模型步；重试器必须在护栏内层，保证瞬态重试不重复消耗模型步预算。修改 `Tools`/`ToolMode` 一律作用于 `ChatOptions.Clone()` 副本，避免污染 FICC 后续迭代或跨尝试共享的 `ChatOptions.Tools` 列表；MAF 类型仍只出现在 `AiModelTurnRunner.cs` / `AiAgentFactory.cs`（`AiChatArchitectureTests` G_AI_4）。
3. **Agentic 预算独立建模**：新增 `Ai:Rag:Agentic` 子配置节（只放预算表、必调首检索、同调用护栏与探测参数）与 `AiAgenticBudget` 五维结构（检索轮/模型步/工具调用/墙钟/检索字符），与 `Ai:Tools:MaxCallsPerTurn` 彻底解耦；**总开关复用既有 `Ai:Rag:AgenticRetrievalEnabled`**（评审发现原稿另设 `Ai:Rag:Agentic:Enabled` 与既有键语义重复，双键易漂移，故删除重复键）；删除旧 `Ai:Rag:AgenticMaxRounds` 键（同步清理 Options、`AiKnowledgeRetrievalConfigRules`、`config.manifest.json`、`appsettings.Shared.json`、AIKnowledge 运维快照 `AiKnowledgeOpsDtos`/`AiKnowledgeOpsQueryHandlers`、admin 运维快照卡片与 i18n、单测）。Agentic 工具调用预算在 `AiToolTurnBudget` 上以独立覆盖上限注入（不修改全局 `Tools.MaxCallsPerTurn` 单例 Options），`ToolGuardMiddleware` 继续读取 `scope.ToolBudget` 即天然生效。
4. **Claim 为编译旁挂产物，不进入原文召回主链**：新增 `ai_knowledge_claim` 只读派生表，由编译流水线在 `claims` 阶段生成。严格遵守分层：`AIKnowledge.Core` 不引用 `MudAdmin.AI`、不直接调 `IChatClient`——Claim 抽取经 Contracts 端口 `IAiKnowledgeClaimExtractor`（实现在 `MudAdmin.AI/Retrieval/KnowledgeClaimExtractor.cs`），图谱合并裁决经 Contracts 端口 `IAiKnowledgeGraphMergeJudge`（实现在 `MudAdmin.AI`），与既有 `IAiKnowledgeWikiSummarizer`/`IAiKnowledgeEntityRelationExtractor` 完全同构。在线读取经 Contracts 端口 `IAiKnowledgeClaimReader`（实现于 AIKnowledge 模块并注册）按**命中分段锚定**读取并注册到现有 `AiRetrievalLedger`（引用仍指向源 Chunk，`[k] ⇔ citations[k-1]`）。**不做 Claim 独立排名腿**。注意区分既有 `AiClaimFilter`（答案侧逐句过滤）与本期知识编译原子事实 Claim（实体/引文派生行），命名与表不得混用。
5. **编译 LLM 缓存独立表与消费点**：`ai_knowledge_compile_llm_cache` 按 `SHA256(kind|modelKey|promptVersion|inputHash)` 命中。缓存端口 `IAiKnowledgeCompileCache` 定义于 Contracts（`GetAsync`/`SetAsync`/`DeleteExpiredAsync`），FreeSql 实现放 AIKnowledge 模块 `Persistence/Compile`（避免 `GodClassArchitectureTests` 对 `Application.Ports` 下 `IAiKnowledge*` 端口的"实现必须在 Persistence 且不得注入其它端口"约束冲突，同时 `MudAdmin.AI` 可直接经 Contracts 注入）。**缓存消费点放在 `MudAdmin.AI` 侧模型端口实现内**（`KnowledgeWikiSummarizer`、Claim 抽取器、图谱关系抽取器、图谱合并裁决器）：只有这里同时握有实际解析后的 `modelKey`、真实 `promptVersion` 与完整 prompt 输入；模块侧编排器不重复查缓存。缓存命中不发起 LLM 调用、不写模型用量，只记命中指标；模型失败/解析失败/Note 降级结果不写缓存。缓存过期清理暴露 `DeleteExpiredAsync` 供运维/测试调用，本期不强行新增 Quartz 切片任务（切片白名单由 `SchedulingConfigArchitectureTests` 守护）。
6. **编译 digest 直接升 `v4`**：新增 Claim/合并/摘要缓存等输入项（只纳入影响产物的开关、模型键、prompt 版本、上限），项目未发布不做旧产物兼容；已有文档在启动/手动重编时全量重建，旧 Wiki/结构/图谱无数据迁移。
7. **编排运行时的“分叉”不是“原地改历史”**：检查点仍 append-only 只读；`fork` 创建新 `sys_ai_workflow_run`（带 `ForkedFromCheckpointId`、`ResumeFromRunId`）并以检查点画布 + 可选覆盖为种子继续执行，原运行事件/检查点不可变；受控状态覆写只允许在 fork 建新运行时发生并写事件审计。
8. **确定性回放的记录面最小化、脱敏化、可缺失降级**：模型/工具调用事件新增可回放的脱敏载荷（受 `Ai:Replay:PayloadMaxBytes` 截断）；`recorded` 模式缺记录即报 `REPLAY_RECORD_MISSING` 节点失败，不伪造、不隐式回落真实调用。
9. **在线合规与边界不变**：模块只依赖 Contracts；`AIKnowledge` 不引用 `MudAdmin.AI`；`MudAdmin.AI` 不引用任何业务模块；新出站/新配置/新指标/新权限全部按门禁登记；写动作仍走提案+确认，节点重试不得绕过。

### 0.5 与现有需求基线的修订清单（交付物）

| 文档/基线 | 需修订内容 |
| --- | --- |
| `docs/需求说明-05-AI.md` | 新增声明式编排/检查点 fork/回放/评测小节（05 基线已收录 PRD-34 编排与评测契约，含 FR-15.6/FR-15.7）；补模型步上限/重试/合成兜底规则、Agentic 五维预算口径；构造参数上限已统一为 `≤11`（现行 `AiChatArchitectureTests` 与文档一致），本项无待修正 |
| `docs/需求说明-06-AI知识库.md` | Claim 编译产物与证据门；`search_knowledge`/`grep_chunks`/`navigate_tree`/`graph_explore`/`read_chunk` 的 `intent`/锚点精读/Claim-first 输出（统一真实工具名 `navigate_tree`）；编译 digest v4 与全量重编；编译缓存开关；FR-15/FR-16/FR-18 同步 |
| `backend/config.manifest.json` + `backend/appsettings.Shared.json` | 删除 `Ai:Rag:AgenticMaxRounds`；登记新 `Ai:Model:Retry/Steps/Synthesis`、`Ai:Rag:Agentic`（不含重复的 Enabled）、`Ai:Rag:Compile:Claims/GraphMerge/Cache`、`Ai:Rag:Judge:KeepTopN/IntentRequired`、`Ai:Replay:PayloadMaxBytes`、若落共享文件则同步 `Ai:Tools:MaxParallelReadOnly`（注意 manifest 反向校验要求登记键必须真实存在于配置文件；不落配置文件的内部调优键不进 manifest 白名单段） |
| `backend/tests/MudAdmin.ContractTests/Baselines/` | OpenAPI / 黄金报文 / 权限基线实际位于此处（`docs/contracts/*.json` 仅 5 个跨端共享夹具，原稿混写已纠正）；本期不新增权限码（复用 `ai:eval:list/manage`、`ai:knowledge:query/edit`），OpenAPI 仅新增 fork/checkpoints 端点与 `ClaimsEnabled`/`replayMode` 等字段，由 `contract-gate.ps1 -UpdateBaseline` 生成并人工审查 diff |
| 根 `AGENTS.md` / `backend/AGENTS.md` | 顺带修正模块/工程计数漂移：实际 `MudAdmin.slnx` 46 个项目 = framework 17（含 `MudAdmin.Http.Outbound`）+ modules 15（5 模块 × 3，含 `AiOrchestration`）+ hosts 5 + tests 9（9 个测试工程） |
| `docs/PRD/AI知识库-高阶能力对齐验收记录.md` | 标注“工具名/预算口径/默认姿态以本方案 v1.1 为准”的勘误指向 |
| 前端 `@mud/contracts`、`frontend/admin` | `@mud/ai` 实际无 eval API（只有 `agent-picker`），评测 API 在 `frontend/admin/src/api/ai/eval/index.ts`；类型改 `@mud/contracts`（`eval.ts`/`knowledge-graph.ts`），admin 侧改编译图谱设置面板、评测批跑弹窗/报告抽屉、回放面板（检查点列表与 fork 入口）与 `pages/ai/eval.json`、`pages/ai/knowledge.json` 中英文词条；运维快照删除 `agenticMaxRounds`；不新增移动端重功能 |

### 0.6 多维联合评审结论与代码事实勘误（v1.1，2026-12-28）

#### A. 产品经理视角：问题真实性、必要性与业务逻辑

- **总体裁决：通过实施，优先级排序合理（先修 P0 运行时失真，再补证据链与编译成本，最后做调试回放）。** G-01（Agentic 轮次被 `min(档位, 3, 8)` 钳制在 3 轮）代码属实且直接使已交付的 Agentic 功能失效；G-02（模型步数无业务硬上限，FICC 默认 `MaximumIterationsPerRequest=40` 超限时抛异常而非收口）、G-03（模型步无瞬态重试）、G-04（预算耗尽空正文无合成兜底）均为真实用户可感知缺陷。
- **业务逻辑修正 1（避免配置双开关）**：总闸沿用 `Ai:Rag:AgenticRetrievalEnabled`，删除原稿拟新增的 `Ai:Rag:Agentic:Enabled`。`CompiledProbeEnabled`（FR-2.7）保持默认 `false`：额外合成+校验两次 LLM 调用收益未经验证前不得默认放量。
- **业务逻辑修正 2（Claim 默认值与成本）**：`Claims` 全局默认 `true` 可接受，但必须满足两个保护：单库 `ClaimsEnabled=false` 立即可关并触发重编；证据门 `soft` 下未定位 quote 的 Claim 清空引文仅留陈述且前端/工具不伪造原文引号（`quote_status=unverified` 时工具渲染不得输出 `quote` 字段冒充逐字原文）。
- **业务逻辑修正 3（fork 的业务安全边界）**：从含 `PendingSuspend` 的挂起检查点 fork 会绕过原审批/确认上下文重跑节点（尤其写节点），**编译/运行期直接拒绝 fork 含 `PendingSuspend` 的检查点**，提示用户选择最近一个非挂起节点完成检查点；fork 固定以新 `runId/runKey`、`Source=automation` 离线执行，不写用户聊天会话；覆盖 `variables`/`nodeOutputs` 仅允许改值，不得伪造未完成集合（覆盖键必须属于已完成集合或全局变量，否则校验拒绝）。
- **非目标确认合理**：RAPTOR、Claim 独立向量/关键词排名腿、超边展开与多引擎适配本期不做，避免跨索引/向量/引用三链路的低收益高风险扩张。

#### B. 系统架构师视角：前后端闭环与现有架构兼容

- **工程基线勘误**：当前解决方案 46 个项目、5 个业务模块（含 `AiOrchestration`）、9 个测试工程（含 `MudAdmin.Modules.AiOrchestration.Tests`）；`backend/AGENTS.md` 与根 `AGENTS.md` 写的“4 模块/41 项目/8 测试工程”已过时，本次同窗口修正。
- **护栏链落点（W0 Spike 结论定案，非待决风险）**：MAF 1.28 默认 `ChatClientAgent` 在 `UseProvidedChatClientAsIs=false` 时自行包 FICC 且默认迭代上限 40。改采 `UseProvidedChatClientAsIs=true` + 自建 `FunctionInvokingChatClient`（置于 `AiAgentFactory.Create` 内，符合 G_AI_4 MAF 类型白名单），内层依次 `AiRunGuardingChatClient` → `AiRetryingChatClient` → 裸客户端。`ChatToolMode.RequireSpecific("search_knowledge")` 为 MEAI 1.x/10.x/11.x 实际 API（原文“MEF 版本”为笔误，已改框架/MEAI）。Agentic 的 `MaxModelSteps`（档位模型步预算）同时覆盖非 Agentic 的 `Ai:Model:Steps:MaxStepsPerTurn`；步骤计数在 FICC 内层按每次模型请求递增。
- **`AiTurnEngine` 构造与收口约束**：`AiTurnEngine` 现为 11 参构造且 `AiChatArchitectureTests` G_AI_1 上限即 11（无默认值、无可空引用），**禁止再加构造参数**；新设置（合成兜底、并发门参数）经 `AiTurnToolsetBuilder`（已注入 Options 或增补 `IOptionsMonitor<AiOptions>` 仍在其构造预算内，且注意 G_AI_1 对 `AiTurnToolsetBuilder` 同样校验 11 参上限，当前 9 参有余量）写入 `AiTurnAttemptScope` 下发。合成兜底调用既有 `IAiModelTurnRunner.InvokeAsync(model, tools:[], instructions, messages, parameters, ct)` 重载，不新建第二套 MAF 围栏；非流式与流式的“空正文/无可见增量且非取消/非鉴权失败”判定抽取为共享收口判定方法（放在 `AiTurnEngine` partial 或内部纯函数类，避免 `Turns` 目录新 DI 类踩构造扫描）。
- **账本与引用闭环**：账本现有 `Snapshot()` → `AiResponseFinalizer`（仅 agentic 模式传 `retrieval`）→ `IAiCitationBinder.BindAsync` 把 `[ID:n]` 重写为 `[k]` 并输出 `citations[k-1]`。账本去重改造**不得改动 `IdNumber` 首分配顺序与 `Snapshot` 排序**；`seen=true` 只影响工具发给模型的正文载荷，账本条目仍保留完整内容供最终引用预览。Claim 区块的 `[ID:n]` 一律绑定源 Chunk 入账，禁止为 Claim 单独发号。
- **编排 fork 闭环**：`AiOrchestrationRunner.ExecuteAsync` 已支持 `seedCanvas` 跳过已完成节点，但克隆后**只覆盖了 `Query/UserId/UserName/Attachments/ErrorCode`，未重置 `canvas.RunId/RunKey`**（fork 时必须显式改写新 `RunId/RunKey`）。`SysAiWorkflowRun` 无 `UserId`/`WallClock` 列，用户身份在画布 `UserId` 内：fork 归属校验按原画布 `UserId`（或管理员）+ `ai:eval:manage` 权限，新运行沿用原 `AgentId/AgentVersionId/WorkflowDslHash/SchemaVersion/CompilerVersion` 三元组校验。`IAiWorkflowCheckpointStore.ListByRunAsync` 已存在（返回实体，游标升序），检查点列表端点直接投影摘要字段即可，不返回 `StateJson`。新列 `forked_from_checkpoint_id` 映射加入 `AiOrchestrationEntityMappings` 与 `AiWorkflowRunStore` 可写/插入列；既有 `ResumeFromRunId` 列目前闲置，fork 写入原 `runId` 作为溯源。
- **回放载荷与端口 bug 顺带修复**：① `AiReplayPorts` 位于 `Api.Contracts/Ai/AiReplayPorts.cs`（不是模块内文件），原实现 `Wrap` 重组 `AiNodePorts` 时漏传 `CitationBinder`——本期已改为 `WrapLive/WrapRecorded` 显式透传并保留非空断言，无需再修；② `AiEventRecordingPorts` 只埋非流式 Model/Agent 调用，流式 `OpenStreamAsync`/`RunStreamAsync` 未埋点（LLM/Agent 节点默认可能走延迟流式）——recorded 回放要生效，流式端口也必须记录/回放或录制仅基于 `InvokeAsync` 可记录路径（本方案让流式路径同样经包装器累积全文并记录 `model_call` replay 载荷）；③ `AiEvalController.BatchRun` 构造 `AiEvalStrategy` 时漏传 `CitationFocused`——同窗口补齐透传；④ **失败路径录制与回放收敛（本期定案）**：非流式模型/智能体失败与工具异常均写入带 `failed`/`errorCode` 的 replay 载荷并原样抛出，失败同样占用 `callIndex`；流式端口受迭代器语义（带 catch 的 try 内不能 `yield return`）限制，只在成功收束后产记录、失败不占序号，由回放按缺失收敛；`recorded` 命中失败录制时按源错误码抛 `AiReplayRecordedFailureException` 并由调度器收敛为节点失败；`Retrieval` 与 `Mask`/`CitationBinder`/`Quota` 同属非外部副作用端口，按 FR-15.6 契约透传。回放索引消费顺序严格按调用次序递增，保证确定性。
- **模型步上限与墙钟在 `RunBranchAsync` 的兼容性**：节点重试包在 `handler.ExecuteAsync` 外层，每次尝试独立 CTS 取 `min(NodeTimeoutSeconds, remainingWallClock)`（而非每次重试重置整场预算）；外部 `ct` 取消不重试。`UsedNodes` 只在 `AiCanvasState.SetOutput` 递增（成功 `MergeBranch` 后一次），重试中间失败不得提前写 `SetOutput` 或写检查点——核对现有代码成功路径本就只在全部尝试成功后 `MergeBranch`/`SetOutput`，天然满足，测试锁定即可。宏子图 `BudgetExceeded`/`BudgetCode` 目前只查节点数/token，同步补墙钟检查传入 `startedAt`。
- **新规则类与 GodClass 门禁**：`ConfigConsistencyValidator.Rules` 若新增规则类必须 `sealed`、登记进 `Rules` 数组、在 `GodClassArchitectureTests.ConfigCheckBudgets` 登记 ≤350 有效行，且同步 `ConfigConsistencyValidatorTests` 规则顺序快照测试。本方案优先扩展现有 `AiKnowledgeRetrievalConfigRules`（272 行，预算 350，需控制在 350 内或拆方法保持类有效行 ≤350）与 `AiPlatformConfigRules`，避免新增规则类。`KnowledgePersistenceDir` 下类型有效行默认预算 450；`Application.Ports` 下新增 `IAiKnowledge*` 接口若放该命名空间会被强制检查“Persistence 实现 ≥1、构造依赖 ≤6、不得注入其它端口”——本期新外部端口（ClaimReader/CompileCache/Compile 抽取/合并裁决）统一放 `MudAdmin.Api.Contracts.AI` 规避误伤并保持模块边界。

#### C. 高级程序员视角：重复与冗余代码排查

1. **判官不得双重打分**：当前唯一生产判官调用点是 `AiKnowledgeRetrievalPipeline.ApplyDecisionJudgeAsync`（`RetrievalToolSource` 未直接调判官，而是调 `IKnowledgeRetriever.RetrieveAsync` 进管线）。若按原稿在工具侧再判一次会造成双倍判官 LLM 成本。修正：`AiKnowledgeRetrievalRequest` 增加可选 `JudgeIntent`（及 `JudgeSide`/`JudgeKeepTopN` 透传或直接由管线配置 KeepTopN），工具把 `intent` 传进 `RetrieveAsync`，仍由管线单点调用判官并按 `intent` 打分、按 `KeepTopN` 豁免头部；`Side` 枚举（`Snippet`/`DeepRead`/`Claim`）进入 `AiDecisionJudgeRequest` 供 prompt 与指标标签使用，管线侧传 `Snippet`，工具 Claim/精读侧如有直接过滤场景再传对应 `Side`。
2. **复用账本既有看门狗而非重写**：`AiRetrievalLedger` 已有 `_readChunkIds`/`UnreadFileNames`/`TryConsumeUnreadHint`/`TryConsumeStallHint`/`CompleteSearchCall`/`IsWallClockExceeded`——G-05 原稿“无未精读看门狗”不准确。真实缺陷是：① `TryConsumeUnreadHint` 当前只要有 **1 条**未读就提示（过于敏感，改为未读分段数 ≥3 才提示）；② `TryBeginSameCall` 语义为“最多放行 `maxSameCall-1` 次”（`MaxSameCall=2` 实际只放行 1 次），与 FR-2.4②“默认最多执行 2 次”差一，本期统一改为放行 `Math.Max(1, maxSameCall)` 次并同步测试；③ `Register`/`RegisterRead` 只返回 `Entry`，工具侧无从区分“同 chunk 同文本已发过”与“新正文/新窗口”，每次都会把 snippet 再发一遍。改为返回 `AiLedgerRegistration(Entry, IsNewContent)`（或 `TryRegister` 输出参数），内部维护 `HashSet<string>` 记录 `chunkId:sha256(text)前16位` 已发送文本摘要，同一 Chunk 编号不变、不同文本窗口允许再发正文，同文本只回 `{n, seen:true, fileName, heading, 简短指针}`。
3. **判官熔断不可改为实例字段**：`DecisionJudge` 是 `AddScoped` 注册，若把静态熔断字段简单改成实例字段，每次检索新 scope 熔断即失效。采用进程内 `AiJudgeCircuitBreakerRegistry`（`AddSingleton`）持有有界并发字典（上限 64 键，超出按最近最久未命中/最早写入淘汰），键为解析后的 `model.ModelKey`（模型配置唯一键，天然跨模型隔离；无需原稿 `BreakerKeyByModel` 恒 true 的伪配置开关）。批量打分各批独立成败：失败批全部保留并计 `degradedBatches`，仅当全部批次失败才计一次熔断失败并整体降级；部分批成功打开？否——部分成功说明服务可用，**重置**该键连续失败计数或保持不增（定为：至少一批成功即不触发熔断打开，连续失败阈值按整轮全败累计）。
4. **工具能力枚举与 `WritesData` 去冗余**：`AiToolDescriptor` 已有 `WritesData`。新增 `AiToolCapability { ReadOnly, WritesFiles, ExecutesCode, Network }` 时，`Capability` 构造参数默认 `null` 并按 `WritesData ? WritesFiles : ReadOnly` 推导（显式声明优先），避免把既有只读工具因默认值全变 `WritesFiles` 而串行化；`WritesData` 字段保留兼容既有调用点但新代码由 Capability 单一事实源推导赋值。并发门（只读 `SemaphoreSlim(MaxParallelReadOnly)` + 非只读单飞 `SemaphoreSlim(1,1)`）放在 `AiMiddlewarePipeline.BuildToolInvoker` 最内层包装 `invocation.Function.InvokeAsync` 处（所有工具调用必经此点），不要在每个工具源里各写一份锁。
5. **正则实现收敛**：`AiKnowledgeGrepReader.CreateRegexMatcher` 改为 `new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, MatchTimeout)`，预检显式拒绝 `\1` 反向引用等引擎不支持的构造并捕获 `ArgumentException`/`NotSupportedException` 返回 `regex_unsupported`/`regex_blocked` 语义（在 `AiKnowledgeGrepResult` 或工具层映射错误码，`Status` 仍为 `blocked` 以兼容工具信封）。注意 `NonBacktracking` 引擎自身即线性时间且不支持 lookaround/backref/部分有界嵌套构造；工具描述明确语法子集。类行数保持 ≤450（当前 156 行）。
6. **删除路径清单对齐真实符号**：旧 `read_chunk` 单 ID 委托（同时扩展 `IAiKnowledgeDocumentReader` 支持锚点窗口查询 `ReadChunksWindowAsync` 并删除/替换旧单段 `ReadChunkAsync` 或保留内部复用但对外工具签名一步到位替换——本方案选择**在 `IAiKnowledgeDocumentReader` 新增窗口方法 `ReadChunksWindowAsync` 并删除旧 `ReadChunkAsync` 单段方法**，全仓调用点同步改）、`FreezeTools`（`AiEvalStrategy` 第三参改为 `string ReplayMode = "live"`，位置参数/命名参数调用点全改，`AiEvalDtos`/`eval.ts`/i18n `freezeTools` 同步替换为 `replayMode`）、`AiReplayPorts` 的 `offlineTools` 参数与 `FrozenToolSkipContent` 占位符常量删除（不得残留假工具结果语义）。
7. **ID 精度与解析**：工具输出 JSON 中 `documentId/chunkId/knowledgeId` 一律写字符串（手工 `ToString(CultureInfo.InvariantCulture)` 或匿名对象里直接放字符串），`anchorChunkIds` 参数用 `string[]` 接收后 `long.TryParse(NumberStyles.Integer, CultureInfo.InvariantCulture)` 校验正整数（空数组/超 20 个/含非法或溢出 ID 返回参数错误信封）；`knowledgeId`/`documentId` 可空参数改 `string?`。

#### D. 质量保障视角：可落地测试与验收可行性

- **原稿验收风险**：① §7.1 提出 E2E 必须“8 轮检索”与“recorded 回放真实端口 0 调用”——需要真实可运行的脚本化 `IChatClient` 注入（`IAiChatClientProvider` 替换）或节点端口 fake，离线 `Category=Component` 与 `Category=E2E` 分层要明确（E2E 依赖环境必须 `Skip.If`，不得 `if (!ready) return;`）；② “真实评测数字（答案质量增益 ≥0.1 等）”依赖外部真实模型密钥，本机仓库不得内置密钥，**机制门禁与收益门禁分离**：代码交付与 CI 门禁跑离线可重复单测/Component/E2E（脚本化模型客户端），真实模型收益评测脚本扩展与评测集样例交付但不在无密钥环境伪造数字（报告如实标注未跑外部模型收益或给出可复现运行命令）。
- **测试矩阵补强（必须落地的可执行断言）**：
  - 装饰链：用自定义脚本化 `IChatClient` 断言 ① 超步时传给底层 `options.Tools` 为空且 `ToolMode != RequireSpecific`、模型最终输出正文而非异常；② `RequireSpecific("search_knowledge")` 仅在当前轮次最后一条 user 消息后没有 `search_knowledge` 的 `FunctionCallContent.CallId` 与 `FunctionResultContent.CallId` 配对时出现；③ 非流式 429/500 首试失败重试成功、400/401 不重试；④ 流式预取首增量前 5xx 重试成功、吐出首个文本/推理增量后再抛错绝不重试且增量不重复；⑤ 取消令牌触发 OCE 原样传播不重试。退避测试注入 `TimeProvider` fake 或设 `BaseDelayMs=0` 避免真实 sleep 拖慢套件。
  - 合成兜底：引擎测试复用 `AiTurnEngineTests` 的 `FakeRunner`/`FakePlanner`/`FakeSink` 模式，断言仅当无可见正文、非用户取消、非鉴权错误时调用一次无工具合成并正常走 `Finalizer`/落库/配额结算；已输出部分帧后失败不合成。
  - 账本/判官：同 chunk 同文本二次命中 `IsNewContent=false` 且工具 JSON `seen=true` 不含正文、`Snapshot` 仅 1 条；不同窗口文本 `IsNewContent=true` 且 `IdNumber` 不变；同调用默认第 1/2 次放行第 3 次拦截；未读 <3 不提示、≥3 提示一次。判官测熔断按模型键隔离（A 模型熔断不影响 B 模型）、>64 键淘汰、部分批失败仅该批保留且 `degradedBatches>0`、不打开熔断、`KeepTopN=3` 前 3 个不送进模型 prompt 且必保留。注意 `DecisionJudge` 单测须 `Substitute`/`Fake` 新注入的单例熔断注册表每用例新建防串测。
  - Claim 与缓存：证据门归一化（全角/半角标点、大小写、连续空白折叠及区间映射回原文偏移）单测覆盖；`soft` 清空 quote 保留 statement、`hard` 丢弃并计数；`ClaimReader` 越权/未绑定库/非 Ready 文档/停用库/旧代 Chunk 一律空集（SQLite `TestSqliteDatabase` 契约测试）；缓存按 `kind|modelKey|promptVersion|inputHash` 命中、过期 miss、失败不写缓存（SQLite 测试 + 计数 fake 抽取器断言调用次数为 1）。
  - 编排：编译期 `Tool`/`Code`/`allowWriteTools=true` Agent 带 `retryPolicy` 报 `NODE_PARAM_*` 或专门 issue code；`paramSchema` 嵌套对象已支持，但 **`AiNodeParamSchema` 未实现 `minItems`/`maxItems` 关键字**（注册表多处写了无效 `maxItems`）——`retryPolicy.retryOn` 长度与元素白名单必须在编译器语义校验补验，不能以为 `maxItems` 已生效。运行测试覆盖重试 2 次成功只写 1 次检查点、`UsedNodes` 只 +1、`node_retry` 事件与指标、外部取消不重试、剩余墙钟耗尽以 `WALL_CLOCK_EXCEEDED`/`NeedsAttention` 收敛且不启动新节点。
  - fork/回放：fork 拒绝三元组不匹配/挂起检查点/覆盖未完成节点或新增节点；成功 fork 创建新 `runId`、继承 `ForkedFromCheckpointId`/`ResumeFromRunId`、seed 画布 `RunId/RunKey` 为新值且已完成节点不重跑、原运行事件数不变。recorded 回放断言 `inner` 模型/工具 spy 0 调用、结果一致，缺记录或 `truncated=true` 以 `REPLAY_RECORD_MISSING` 失败；`live` 正常调用。`AiReplayPorts` 包装后 `CitationBinder` 非空透传断言。所有新写控制器动作带权限与 `[OperLog]`，通过 `OperLogDeclarationArchitectureTests` 与 `OpenApiContractTests`。
- **门禁执行口径**：后端以 `dotnet build MudAdmin.slnx` + `ArchTests`/`UnitTests`/模块测试/离线 `IntegrationTests(Category=Component)` 全绿为交付底线；`contract-gate.ps1 -UpdateBaseline` 更新 OpenAPI 基线后跑 `./tools/contract-gate.ps1`；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿（基线更新后 `check:api-drift` 才能过）。

---

## 1. 目标与非目标

### 1.1 目标（可验证口径）

| 目标 | 验收口径 |
| --- | --- |
| 长程 Agentic 可用 | `Ai:Rag:AgenticRetrievalEnabled=true` 且智能体 `retrievalMode=agentic` 时，medium 档允许 8 次检索、20 次模型步、60 次工具调用、120s 墙钟、64k 检索字符；high 档 16/40/120/300s/160k；启动校验拒绝越界配置 |
| 模型循环可控 | 任意单轮模型调用数不超过生效 `MaxStepsPerTurn`；到达上限必须剥离工具并强制模型给出最终答案；超限/空答触发合成兜底或明确失败，不返回空正文 |
| 重试不重复输出 | 首帧前瞬态失败按策略重试；已输出任意可见正文/推理增量后绝不重试；401/400/取消不重试；重试与降级顺序固定为同模型重试→降级链→合成兜底 |
| 证据链可追溯 | 编译产出 Claim 行，Quote 必须通过“归一化逐字原句定位”证据门；`read_chunk`/`search_knowledge`/`navigate_tree` 返回的 Claim 均可经 `[ID:n]` 绑定回源 Chunk；无证据 Claim 按 soft/hard 门处理并有计数（`quote_status=unverified` 不输出 quote） |
| 判官稳定 | 判官请求携带 `intent` 与侧别；默认保留头部 Top3 豁免；熔断按模型键隔离、并发安全、LRU/上限约束；单批失败仅该批降级保留 |
| 编排更鲁棒 | LLM/Agent/Retrieval 节点可配置重试（1~5 次、退避、可重试错误码），只有全部尝试失败才记节点失败；检查点仅成功写；`Tool`/`Code` 与写权限 Agent 编译期禁止重试 |
| 可调试可回归 | 检查点可按运行列出并按任意检查点 fork 新运行（可选变量/节点输出覆盖）；`recorded` 回放不触达真实模型/工具端口，缺记录节点失败；`live` 与 `recorded` 策略在同一评测报告可比 |
| 质量不倒退 | 既有 9 个测试工程、ArchTests/ContractTests 全绿；新增定向单测/集成/E2E 用例覆盖 §7；`gate.ps1 -Profile Full` 与前端门禁全绿；关键路径指标齐全 |

### 1.2 非目标（本期明确不做）

- **RAPTOR 摘要树**：需要新增“摘要行进入 3 种向量存储（BuiltIn/PgVector/Qdrant）并回源引用”的检索行模型，跨越索引/向量/引用三链路，风险与工作量不匹配本期 P0/P1；列为 PRD-38 候选（先在 FR-3 保留摘要产物扩展位）。
- **Claim 文本检索腿（第二排名腿）**：本期 Claim 只按命中 Chunk 锚定提供；文本腿需 Claim 行专属关键词/向量索引与评测；待 Claim 锚定收益验证后另立。
- **Hyperedge/超边展开、多检索后端适配（ES/OpenSearch 等）**：保持现有 BuiltIn/PgVector/Qdrant 架构。
- **不替换 MAF、不自研通用 Pregel 图引擎、不引入 eino/harness 依赖**。
- **不实现“编辑历史检查点后原地续跑”**：只做 fork 新运行。

---

## 2. 角色与场景

| 角色 | 场景 | 诉求 |
| --- | --- | --- |
| 智能体配置者 | 编辑/发布智能体，配置编排图节点重试、检索模式与深度 | 发布前知道能力边界，不配置不可用组合 |
| 知识库管理员 | 索引/重编后看到 Claim 产物与健康计数，按库关闭高成本能力 | 编译费用可控、失败可见、可单独重编 |
| 对话用户 | 多跳问答、复杂文档问答、运行中纠偏/停止 | 不空答、不重复读、引用可点、可控成本 |
| 评测/回放负责方 | 从失败运行分叉调试、构建回归集、对比模型策略 | 不真实调模型也能快速回归，差异可定位 |
| 运维/安全 | 排查慢/贵/错的轮次、审查回放载荷 | 有指标、有事件、载荷脱敏有上限、越权不可读 |

---

## 3. 功能需求（EARS）

### FR-1 模型/工具循环运行时护栏（P0）

| 编号 | 需求 |
| --- | --- |
| FR-1.1 | 系统应在 `AiAgentFactory` 内为每次尝试构造 `UseProvidedChatClientAsIs=true` 的 `ChatClientAgent`，其客户端栈为 `FunctionInvokingChatClient(MaximumIterationsPerRequest = 生效MaxModelSteps + 4, AllowConcurrentInvocation = true)` → `AiRunGuardingChatClient` → `AiRetryingChatClient` → 裸 `IChatClient`。`AiRunGuardingChatClient` 统计本尝试模型调用步数；达到生效 `MaxModelSteps` 后，下一次调用必须在 `ChatOptions.Clone()` 副本上移除 `Tools`（置空列表）、置 `ToolMode = ChatToolMode.Auto`（防止与必调首检索冲突）并追加一次系统级收口指令（“已达步骤上限，必须基于已有信息给出最终答案，不得再调用工具”），记录 `ai.agent.model_step_limit` 指标，不得直接抛异常。合成兜底等显式无工具调用传 `tools=[]` 时不启用步骤守卫干扰。 |
| FR-1.2 | 系统应保证模型步骤上限与工具调用预算相互独立：模型步数按 FICC 内层每次“模型请求次数”计数（同一步内的瞬态重试不额外计步）；工具调用次数仍由 `AiToolTurnBudget`/`AiAutoRunBudget` 计数；两者任一耗尽即触发收口，不互相无限放大。`Ai:Model:Steps:MaxStepsPerTurn` 默认 20（1~200），Agentic 档位可覆盖（见 FR-2.1）；`MaximumIterationsPerRequest` 仅作框架异常兜底（`MaxModelSteps + 4`），保证软收口始终先于硬异常触发。 |
| FR-1.3 | 系统应实现模型瞬态错误重试：默认额外重试 2 次（总尝试 3 次），指数退避（BaseDelayMs=400、MaxDelayMs=4000、±20% 抖动，统一用 `TimeProvider` 延迟），仅对可重试错误（网络连接重置/超时、HTTP 408/429/5xx、框架 transient 异常）重试；400/401/403/404、配置/解析错误、调用方取消不重试。 |
| FR-1.4 | 系统应保证“部分输出后绝不重试”：非流式调用可整次重试；流式调用仅在尚未向下游产出任何可见增量前重试（装饰层预取首个有效增量再判定），一旦已产出文本/推理增量，后续错误原样上抛交由收口逻辑处理，禁止重复输出。降级链顺序为：同模型重试耗尽 → 现有 `AiModelFallbackResolver` 降级重试（同样遵循首帧前重试/部分输出不重试）→ 终答合成兜底。 |
| FR-1.5 | 系统应提供终答合成兜底：当本轮在正常收口路径（步骤耗尽、工具预算耗尽、轮次耗尽、模型返回空正文）没有任何可见正文且不是用户主动停止/取消时，使用独立合成调用（无工具、受限输出、超时 30s、可由 `Ai:Model:Synthesis:ModelKey` 指定或取本轮模型/降级模型）基于“用户问题 + 本轮知识上下文/已收集证据摘要（脱敏、限长）”生成最终答案；合成正文经既有流式掩码与引用绑定后一次性下发并落轮次记录；合成失败时返回可读错误文案并记指标，不得静默空回。用户主动停止/取消、鉴权失败、无凭证错误不触发合成。 |
| FR-1.6 | 系统应保证 `AiTurnEngine` 非流式与流式两条路径共享同一“步数耗尽/重试/合成/落库/配额结算”收口逻辑（抽取内部协调器/共享阶段方法，禁止两处各写一份导致口径漂移）。 |
| FR-1.7 | 系统应为工具调用声明并发能力 `AiToolCapability ∈ {ReadOnly, WritesFiles, ExecutesCode, Network}`，在 `AiToolDescriptor` 声明（未显式传值时按既有 `WritesData` 推导：`false → ReadOnly`、`true → WritesFiles`，显式声明优先；`WritesData` 由 Capability 同步计算保持单一事实源），在 `AiToolDescriptors` 与各 `IAiToolSource` 显式补齐 `ExecutesCode`（沙箱代码执行）/`Network`（web_search/web_fetch 等出站工具）/`ReadOnly` 分类；并发门（只读 `SemaphoreSlim(MaxParallelReadOnly)` 上限 `Ai:Tools:MaxParallelReadOnly` 默认 4；写/执行/网络类共用单飞 `SemaphoreSlim(1,1)` 按到达顺序串行）统一挂在 `AiMiddlewarePipeline.BuildToolInvoker` 最内层（随 `AiTurnAttemptScope` 生命周期，FICC `AllowConcurrentInvocation=true` 触发并发时生效）；写动作在单飞门内继续受既有 `AiToolProposalState.TryClaim` CAS 保护，不得并发覆盖提案。 |
| FR-1.8 | 系统应升级 `search_tools` 动态检索：支持关键词分词（名称/描述/toolKey 加权）、`+required` 必含词、`select:name1,name2` 精确选择、TopK 上限 20；仍只在“模型能力 ∩ 快照声明 ∩ 用户授权 ∩ 预算”授权候选集内检索/挂载，检索结果脱敏且不暴露未授权工具存在性。 |

### FR-2 Agentic 检索预算、工具协议与证据治理（P0/P1）

| 编号 | 需求 |
| --- | --- |
| FR-2.1 | 系统应新增独立配置节 `Ai:Rag:Agentic`（删除旧 `Ai:Rag:AgenticMaxRounds` 键与 `AiAgenticBudget` 旧取 min 逻辑；**总开关复用 `Ai:Rag:AgenticRetrievalEnabled`，不新增 `Agentic:Enabled`**）：深度档位预算表配置 `DepthBudgets:{Low,Medium,High}` 各含五维 `MaxRounds/MaxModelSteps/MaxToolCalls/WallClockSeconds/MaxRetrievedChars`：`Low=(4, 10, 30, 60, 32_000)`、`Medium=(8, 20, 60, 120, 64_000)`、`High=(16, 40, 120, 300, 160_000)`；全局硬上限 `MaxRounds=16`、`MaxModelSteps=40`、`MaxToolCalls=120`、`MaxWallClockSeconds=300`、`MaxRetrievedChars=160_000`（启动期 `AiKnowledgeRetrievalConfigRules` 交叉校验，深度预算须 ≤ 对应硬上限；运行时生效值取档位与全局上限的较小者并告警，**不再与 `Ai:Tools:MaxCallsPerTurn` 取 min**）。Agentic 模式下 `AiToolTurnBudget` 以生效 `MaxToolCalls` 覆盖上限构造（`AiTurnToolsetBuilder` 按 `RetrievalMode` 判断），`ToolGuardMiddleware` 继续走 `scope.ToolBudget` 无需改判定；`AiTurnToolsetBuilder` 同步把生效 `MaxModelSteps` 写入 `AttemptScope` 供 `AiAgentFactory` 读取。`RetrievalToolSource`/`GraphToolSource` Placeholders 描述改用档位默认 `MaxRounds`（不再读 `AgenticMaxRounds`），运维快照 `AgenticMaxRounds` 字段移除。 |
| FR-2.2 | 系统应在 Agentic 模式启用“必调首检索”（`Ai:Rag:Agentic:ForcedFirstRetrieval` 默认 `true`）：当本轮 `RetrievalMode=agentic`、生效预算含检索轮、`search_knowledge` 工具在当前 `ChatOptions.Tools` 中（已按授权过滤）时，在**最后一条 user 消息之后**尚未出现 `search_knowledge` 的“已完成 tool_result”（按 `FunctionCallContent.Name=="search_knowledge"` 收集 `CallId` 集合，与 `FunctionResultContent.CallId` 配对判断，防止历史轮结果误判）前，`AiRunGuardingChatClient` 在克隆的 `ChatOptions` 上设 `ToolMode = ChatToolMode.RequireSpecific("search_knowledge")`；已完成后立即恢复自动选择（下轮克隆副本默认 `ToolMode=null` 或原值）；达 `MaxModelSteps` 软上限时优先执行 FR-1.1 超步去工具收口，绝不无限循环。 |
| FR-2.3 | 系统应升级检索/导航工具契约（一步到位，不兼容旧签名）：① 工具入参新增 `intent`（`search_knowledge`/`grep_chunks` 在 `Ai:Rag:Judge:IntentRequired=true` 时必填，关闭时或其余工具 `navigate_tree`/`graph_explore`/`traverse_ontology`/`read_chunk` 可选，缺省回退当前问题/实体词），长度 1~300（去空白后非空且 ≤300，超长或纯空白返回参数错误信封）；`grep_chunks` 的 `intent` 仅用于判官/账本护栏说明（grep 为精确定位不判官，但若 `IntentRequired` 开启仍校验非空——统一在 `search_knowledge` 与 `grep_chunks` 校验，其余工具可选）；② 所有 ID 类入参（`documentId`/`chunkId`/`knowledgeId`/`anchorChunkIds`）以字符串接收并 `long.TryParse` 正整数校验，输出 ID 一律字符串化（满足 JS 安全整数约束）；③ `read_chunk` 改为 `{documentId, anchorChunkIds:[1..20], numberNeighbors:0..20, raw?:bool, intent?}`，经 `IAiKnowledgeDocumentReader.ReadChunksWindowAsync` 按各锚点 `ChunkNo ± numberNeighbors` 窗口合并去重、按 `ChunkNo` 升序阅读顺序返回，`raw=false`（默认）对有 `quote_status=exact` 等 Claim 的锚点优先返回 Claim 区块（statement + exact quote + `[ID:n]` ref），无 Claim 回退原文（邻域分段在 Claim-first 且无自身 Claim 时可只返回截断摘要），`raw=true` 返回窗口原文全文；锚点读取成功统一 `MarkRead`，仍强制绑定集合 + ReadBit + 库 Enabled + 文档 Ready + Chunk 可见校验（越权/不可见返回与不存在一致的未找到信封或 forbidden 降级信封且不泄露）；④ 返回结构统一含 `seen` 标记（见 FR-2.4）。 |
| FR-2.4 | 系统应升级证据账本 `AiRetrievalLedger`：① 以 `chunkId:SHA256(实际下发正文)前16位` 记录已下发文本哈希（`Register`/`RegisterRead` 返回含 `Entry` 与 `IsNewContent` 的结果），同片段相同文本再次命中只返回 `{n, seen:true, fileName, heading, pointer}` 不重发正文，不同窗口文本视为新内容（`seen=false`）可再发且 `[ID:n]` 编号不变；② 同调用护栏（`toolKey+归一化参数` 键含 `intent`）修正 `TryBeginSameCall` 差一语义为**最多放行 `maxSameCall` 次**（默认 2 次即第 1/2 次放行、第 3 次返回提示信封且不执行下游检索/不计新增命中）；③ 连续 2 次检索调用无任何新增命中触发一次“检索停滞”提示（复用 `TryConsumeStallHint`）；④ 首次出现“未精读分段数 ≥3”（`TryConsumeUnreadHint` 增加 `minUnread` 参数默认 3，消除当前 1 条即提示的过敏）下发一次“建议精读”提示；⑤ 新增 `ServedCount` 统计供指标与评测使用。 |
| FR-2.5 | 系统应升级候选判官（`IDecisionJudge`/`DecisionJudge`）：① `AiDecisionJudgeRequest` 新增 `Intent`（默认问题）、`Side`（枚举/常量 `Snippet`/`DeepRead`/`Claim`）、`ToolName`、`KeepTopN`（0=全判），`AiDecisionJudgeOutcome` 增加 `DegradedBatches` 计数（默认 0 可选参数不破坏既有构造调用）；② prompt 明确按本次检索 `Intent` 与侧别判定候选是否足以服务该目的（非总问题）；③ 结果集前 `KeepTopN`（默认 3，配置 `Ai:Rag:Judge:KeepTopN` 0..50，0 表示全判）候选不送判直接保留且不占批次索引（`KeptChunkIds` 含头部豁免项 + 达标项）；④ 熔断状态按 `model.ModelKey` 隔离于新单例 `AiJudgeCircuitBreakerRegistry`（有界字典上限 64 键、淘汰最久未更新键，线程安全），删除进程级静态全局熔断字段；⑤ 批量打分按批独立：某批调用/解析失败只将该批候选全部保留并累加 `DegradedBatches`，**全部批次失败**才返回整体 `Degraded=true` 并累加该模型键熔断失败，至少一批成功则保持/恢复正常（不打开熔断）；⑥ 判官仍受超时、并发、用量 `Scene=retrieval` 归因约束（补齐真实 token 统计如可得）；⑦ 传递链路不双判：`AiKnowledgeRetrievalRequest` 增可选 `JudgeIntent`，`search_knowledge` 传 `intent` 进 `RetrieveAsync`，仍只由 `AiKnowledgeRetrievalPipeline.ApplyDecisionJudgeAsync` 单点调判官（`Intent = request.JudgeIntent ?? question`、`Side = Snippet`、`KeepTopN = 配置值`）；移除原稿无意义的 `BreakerKeyByModel` 恒 true 配置键。 |
| FR-2.6 | 系统应在工具结果中呈现 Claim：`search_knowledge` 在命中 Chunk（经绑定/可见性裁决后，先完成入账分配稳定 `IdNumber`）有 Claim 时，在信封顶部渲染 `claims` 区块（每条含 `statement`、`quote`（仅 `quote_status=exact` 时非空）、`ref`=`[ID:n]`（源 Chunk 的 `IdNumber`）），再渲染命中摘要（已 `seen` 的不重复正文）；无 Claim 时保持现状。`navigate_tree` 在解析到目标文档/节点分段范围后追加匹配 Claim 行（按查询/path 词项与 statement/quote 的词项覆盖度选取 Top N，默认 8，带 `ref=[ID:n]`，源 Chunk 未入账的通过 `RegisterRead` 或轻量元数据入账分配编号，不另建编号器），无命中保持结构大纲。 |
| FR-2.7 | 系统应实现可选“编译证据先行探测”（`Ai:Rag:Agentic:CompiledProbeEnabled` 默认 `false`）：开启且本轮 `RetrievalMode=agentic` 且绑定库非空时，在进入 ReAct 前执行一次独立探测（独立超时）：以用户问题调用一次 `IKnowledgeRetriever.RetrieveAsync`（`Scene=retrieval` 归因）→ 按命中 Chunk 经 `IAiKnowledgeClaimReader` 取 Claim，数量 ≥`ProbeMinClaims`（默认 3）才继续 → 用临时局部编号（1..K，不入正式账本）拼 prompt 调合成模型（无工具）作答并做可回链校验（答案非空且每个非寒暄关键句含至少一个有效临时 `[ID:n]` 引用且该 ref 存在对应 Claim/Chunk）→ **校验通过**才把这些源 Chunk 按临时顺序 1..K 正式 `Register` 进本轮 `AiRetrievalLedger`（保持临时编号与正式 `IdNumber` 完全一致），复用正常终答收口（`Finalizer` 绑定 `[k]`、掩码、落库）结束本轮；**未命中/超时/校验失败**一律不写正式账本、不占对话配额预扣（探测前移至配额预扣之前或独立不预扣路径，避免预扣后不落账失败），直接回落正常 Agentic 循环；探测与校验按 `AiUsageScenes.Retrieval` 记录用量。 |

### FR-3 知识编译扩展：Claim / 语义合并 / 编译缓存（P1）

| 编号 | 需求 |
| --- | --- |
| FR-3.1 | 系统应新增 Claim 编译阶段（`AiKnowledgeCompileState.StageClaims = "claims"`）：按可见非空分段每批 4 个 Chunk 调用 Claim 抽取模型（默认聊天模型；`Scene=Compile` 用量归因），要求返回原子事实 `{statement, quote, chunkId}`；每 Chunk 最多 12 条、每文档 `MaxClaimsPerDoc`（默认 300）；statement ≤512、quote ≤512 字符，超限截断/丢弃；模型不可用/调用失败/解析失败按“该阶段降级跳过并记警告”处理，不阻断索引/其他编译产物。 |
| FR-3.2 | 系统应对每条 Claim 执行**逐字证据门**：将 `quote` 与来源 Chunk 原文按归一化口径（折叠空白、统一全半角标点/大小写、保留字符映射）定位；能定位则记录 `quote_start/quote_end`；不能定位按 `EvidenceGate`：`soft`（默认）保留 Claim 但清空 quote 与区间，`hard` 丢弃 Claim；抽取时跨 Chunk 归属错误（quote 不在声明 Chunk 内）同样按门处理并计数；拒绝的 Claim 数量进入编译诊断计数与指标。 |
| FR-3.3 | 系统应新增 Claim 只读派生存储：表 `ai_knowledge_claim`（见 §4.2），随文档编译在既有 `AiKnowledgeCompileStore.CompleteAsync` 内一并先删后插并随状态行 `Version` CAS 更新落库（如实沿用 `CompleteAsync` 现有“删产物 + 插产物 + CAS 状态更新”语义，不虚称显式事务、不在 Store 注入 `IUnitOfWork`；`PurgeAsync` 同步清除该表，文档删除走既有 Purge 链路）；`IAiKnowledgeCompileStore.CompleteAsync` 增加 `IReadOnlyList<AiKnowledgeClaim>`（或不可变 Claim 记录）参数并同步全部调用点与测试；`AiKnowledgeCompileArtifactCounts` 增加 `Claims` 计数（契约兼容默认值 0）。 |
| FR-3.4 | 系统应提供 Contracts 只读端口 `IAiKnowledgeClaimReader`（实现位于 AIKnowledge 模块并注册，建议实现放 `Persistence` 或 `Application.Retrieval/Navigation` 并显式 `AddScoped`；类有效行 ≤450）：`ListByChunksAsync(KnowledgeClaimQuery query, ct)` 校验 `ChunkIds` 非空且 ≤100（超出返回参数异常或截断前 100，本方案截断前 100）、`KnowledgeIds` 非空且全部在绑定集合内；逐库执行库 `Enabled` + `ReadBit`（用 `accessGuard.CanAccessAsync` 或 `GetVisibilityPredicateAsync` 避免单库抛异常中断其它可见库——**任一不可见库直接过滤不返回**，越权与不存在同返回空集）+ 文档 `Ready` + Chunk `IsVisible`（当前代）；同时校验 `query.DocumentIds`（若给）与 `query.KnowledgeIds` 交集过滤；输出 `ClaimId/ChunkId/DocumentId/KnowledgeId/Statement/Quote/QuoteStart/QuoteEnd/QuoteStatus/ChunkNo/FileName`，按 `ChunkNo, ClaimId` 稳定排序、单次最多返回 `Math.Clamp(query.Limit,1,100)`（默认 60，上限 100 条）；`MudAdmin.AI` 工具源只通过该端口读取，禁止直查表。 |
| FR-3.5 | 系统应在编译设置中增加库级 `ClaimsEnabled`（`AiKnowledgeBase` 可空 `bool? ClaimsEnabled` + `ChangeClaimsEnabled` 方法，`IAiKnowledgeSettings` 同步声明，`ApplyCompileSettings` 写入；表 `ai_knowledge` 加列 `claims_enabled` nullable，`AiKnowledgeEntityMappings` Position 35，`AiKnowledgeStore.UpdateAsync` 可写列加入 `ClaimsEnabled`）：`AiKnowledgeCompileSettingsVo` 增 `bool ClaimsEnabled`（有效值）与可选 `bool? ClaimsOverride`（或仅有效值 + 可空请求字段，`PUT` BO `AiKnowledgeCompileSettingsBo` 增 `bool? ClaimsEnabled` 并支持三态：null 恢复跟随全局/true/false 强制），设置查询 Handler 取 `kb.ClaimsEnabled ?? rag.Compile.Claims.Enabled`；`PUT` 变更触发整库强制重编（复用 `compiler.RecompileAsync(knowledgeId, null, force: true, ct)`）；`AiKnowledgeBasicCommands` 通用更新继续拒绝夹带 `ClaimsEnabled`（与 `GraphEnabled`/`OntologyEnabled` 同样报错）；新建库 `ApplyCompileSettings` 允许；前端编译图谱面板加开关与文案。 |
| FR-3.6 | 系统应实现图谱实体语义合并（仅在 `GraphEnabled` 的库/文档内、且 `GraphMerge:Enabled=true`）：模块侧 `AiKnowledgeGraphExtractor` 在批次抽取汇总后、`MergeEntities`/`BindRelations` 之前执行。候选粗筛因中文实体多为 2~4 字短串、纯字符二元组 Jaccard 在 2 字词上退化为 0/1，改为**字符一元+bigram 混合 Dice/Jaccard 或归一化编辑/子串相似度**（实现 `GraphEntityMergeCandidateScorer` 纯函数：名称与别名参与，取最高分 ≥ `CandidateThreshold` 且排除已精确同名同类型对）。对候选对调用新 Contracts 端口 `IAiKnowledgeGraphMergeJudge`（实现在 `MudAdmin.AI`，输出 `{"pairs":[{"index":0,"duplicated":true,"merged":"保留名"}]}`，prompt 版本 `graph-merge-prompt-v1`）；批打包按模型上下文预算估算字符数 × `BatchWindowUsage=0.2` 拆分（设每批最少 1 对、最大 50 对防过小/过大）。合并落点贴合现有“抽取期实体无 DB Id、关系按 NormalizedName 解析、落库时 `ResolveRelationsAsync` 按 `(NormalizedName, Type)` 回查主键”的机制：构造 `normalizedKey → 保留实体 NormalizedName` 重定向映射，合并别名入 `AliasesJson`（含被合并名与原有别名并集），描述采用**保真并集拼接**（保留描述 + 被合并描述中未出现的片段/数字子句，受 `MaxDescriptionLength=1024` 截断且绝不丢失数字/日期/单位 token——若拼接超限，优先保留含不同数字/日期的子句，测试验证合并不变量），再调 `BindRelations` 重定向关系端（relation 源/目标改为保留实体键，自环丢弃、类型归一与去重沿用现有逻辑）。LLM 调用失败/解析失败/无模型时降级为既有按 `(NormalizedName, Type)` 精确去重并保留异名双实体；候选对数、合并对数、降级标记进入编译诊断计数/日志，不新增跨文档物理写。 |
| FR-3.7 | 系统应新增编译 LLM 缓存：表 `ai_knowledge_compile_llm_cache`，键 `SHA256(kind|modelKey|promptVersion|inputHash)`（小写 hex 64 字符），`IAiKnowledgeCompileCache` 定义于 Contracts（`GetAsync(cacheKey, ct)` 返回未过期 `ResponseJson`、内部同时校验 `expires_at > utcNow`；`SetAsync(entry, ct)` upsert/插入冲突转更新；`DeleteExpiredAsync(nowUtc, batchSize, ct)` 物理删除过期行返回删除数），FreeSql 实现 `AiKnowledgeCompileCacheStore` 放 `Persistence/Compile` 并在 `AiKnowledgeModule` 注册。消费点在 `MudAdmin.AI` 侧四处：`KnowledgeWikiSummarizer`、`KnowledgeClaimExtractor`、`KnowledgeGraphEntityRelationExtractor`、`AiKnowledgeGraphMergeJudge`——统一注入一个小型缓存辅助器（封装开关读取、`SHA256` 键计算、命中反序列化、成功且非降级才写入、TTL 读取，避免四份重复代码）；命中直接返回缓存解析结果（不调用 LLM、不重复写模型用量、记缓存命中指标），`kind`/`modelKey`/`promptVersion` 任一变化必 miss；模型失败/解析失败/超时取消不写缓存；`PromptVersion` 常量集中定义于 Contracts（如 `AiKnowledgeCompilePromptVersions.WikiV1="wiki-prompt-v1"` 等，图谱/本体既有 prompt 首次赋版本号 `graph-extract-prompt-v1` 与 `ontology-prompt-v1`——本体抽取不在 FR-3.7 四类缓存范围内则仅图谱四类）。 |
| FR-3.8 | 系统应让 Claim 抽取/图谱抽取/图谱合并 prompt 具备显式版本号常量并纳入 `AiKnowledgeCompileDigest`；编译 digest 常量升级 `CurrentVersion = 4`，扩展 `Compute` 入参（或传结构化参数对象替代 11 个位置参数以提升可读性）纳入 Claims 开关/模型键/`MaxClaimsPerDoc`/`PerChunk`/`BatchSize`/`EvidenceGate`/`MaxQuoteChars`、GraphMerge 开关/阈值/窗口、各 prompt 版本与既有参数；**不保留旧 digest 兼容与旧产物双读**，文档重编时无条件重建本代全部编译产物（`CompleteAsync` 删表清单同步包含 Claim 表）。 |
| FR-3.9 | 系统应让 `read_chunk`/`search_knowledge`/`navigate_tree` 的 Claim 输出遵循“不可信内容边界”与脱敏（statement/quote 均经 `IAiContentMasker` 或既有掩码辅助 `RetrievalToolSupport.MaskAsync` 处理，与 snippet 同口径），并受 `ReductionMiddleware`/工具字符预算约束（渲染后的总结果字符仍由工具信封/中间件既有削减逻辑收敛）；Claim 只作为工具证据下发并经账本引用绑定，不得绕过内容掩码或引用绑定直接拼入终答。 |

### FR-4 编排运行时增强（P1）

| 编号 | 需求 |
| --- | --- |
| FR-4.1 | 系统应为 `LLM`/`Agent`（`allowWriteTools=false`）/`Retrieval` 节点提供可选 `retryPolicy` 参数（组件 `paramSchema` 新增嵌套对象 `{"type":"object","additionalProperties":false,"required":["maxAttempts"],"properties":{"maxAttempts":{"type":"integer","minimum":1,"maximum":5},"initialDelayMs":{"type":"integer","minimum":0,"maximum":5000},"backoffFactor":{"type":"number","minimum":1,"maximum":4},"retryOn":{"type":"array","items":{"type":"string","enum":["NODE_TIMEOUT","NODE_FAILED"]}}}}`；因 `AiNodeParamSchema` 不支持 `minItems`/`maxItems`，编译器额外语义校验 `retryPolicy` 出现在非白名单节点或 `Agent(allowWriteTools=true)` 时给出明确编译 issue code `NODE_RETRY_NOT_ALLOWED`，且 `retryOn` 若给出必须非空、元素在白名单内、长度 ≤2）。`RetryPolicy` 默认 `maxAttempts=1`（即不重试，与现状一致），只有 `maxAttempts>1` 且声明了 `retryPolicy` 才开启重试；未声明 `retryPolicy` 的节点行为完全不变。调度器在 `RunBranchAsync` 环绕 `handler.ExecuteAsync`（不含宏/挂起恢复 `ResumePayload` 重放的 Confirm 路径：`Agent` 节点 `resumePayload` 非空时不重试，避免提案确认重复）执行尝试循环：每次尝试新建独立超时 CTS（取 `min(NodeTimeoutSeconds, remainingWallClock)`），仅对 outcome 的错误码命中 `retryOn` 重试；每次重试经 `observer`/事件 sink 写 `node_retry` 事件（含 `nodeId, attempt, errorCode, delayMs`）与新指标 `ai.workflow.node_retry`，退避用 `Task.Delay(TimeSpan, _clock, ct)` 且受外部 `ct` 取消与整场剩余墙钟约束（remaining ≤0 立即以 `WALL_CLOCK_EXCEEDED` 终止重试收敛 `NeedsAttention`）；外部 `ct` 请求取消（OCE 且 `ct.IsCancellationRequested`）绝不重试原样上抛；只有最终成功才走原成功分支写检查点/节点输出（`MergeBranch`/`SetOutput` 仅在循环外执行一次，`UsedNodes` 不重复累计），最终失败返回最后一次失败的 outcome 由既有 `failFast`/`ApplyFailureAsync` 收敛（保证失败也只记一次 `AddFailedNode`/`NodeFailedAsync`，不被重试重复记录）。 |
| FR-4.2 | 系统应让运行墙钟预算硬生效：每次启动节点/并行批前计算 `remaining = budgetWallClockSeconds - elapsed`（>0 时），节点 CTS 超时取 `min(NodeTimeoutSeconds, remaining)`；remaining ≤0 时不启动节点并直接以 `WALL_CLOCK_EXCEEDED` 收敛 `NeedsAttention`；并行批启动后仍有剩余预算约束在途节点。节点超时与整场预算错误码区分并上报既有 `FaultedAsync`。 |
| FR-4.3 | 系统应提供检查点查看与分叉能力（路由前缀沿用 `AiEvalController` 的 `ai/orchestration/eval`）：① `GET /ai/orchestration/eval/replay/checkpoints?runId=`（权限 `ai:eval:list`，动作级 `[OperLog]` 查询）校验当前用户可访问该运行（管理员或运行画布/会话归属人，复用现有 `CanAccess` 同口径）后返回 `IReadOnlyList<AiCheckpointSummaryVo>`（`checkpointId`/`runId`/`nodeId`/`cursor`/`createTime`/`usedNodes`/`status` 摘要，**绝不返回 `StateJson` 或完整画布正文**）；② `POST /ai/orchestration/eval/replay/fork`（权限 `ai:eval:manage`，`[OperLog]` BusinessType.Insert 显式 Action/Target）入参 `{runId, checkpointId, variables?:{name:json}, nodeOutputs?:{nodeId:{content?:string}}, runKey?}`，校验：原运行存在且当前用户为管理员或原画布 `UserId` 一致；检查点属于该 `runId`；检查点三元组（`DslHash/WorkflowSchemaVersion/CompilerVersion`）与当前编译结果一致且节点存在；检查点画布 `PendingSuspend == null`（挂起检查点拒绝 fork 并返回明确错误码）；覆盖 `variables` 的键必须为 DSL 已声明全局变量（或原画布已存在变量键），`nodeOutputs` 的键必须在检查点画布 `CompletedNodes` 或 `Outputs` 内且节点在当前编译图存在（禁止借覆盖新增已完成节点）。通过后在模块服务创建**新运行**（新雪花 `Id` 与新 `RunKey`（显式给 `runKey` 时校验唯一性冲突否则自动生成），`ForkedFromCheckpointId=checkpointId`、`ResumeFromRunId=原runId`、`Source=automation`、`SessionId=null`（避免离线分叉写入聊天会话）、`Status` 经 `CreateAsync` + `TryStartAsync` 正常迁移，继承原 `AgentId/AgentVersionId/BudgetNodes/BudgetTokens` 与编译三元组）；同步写审计事件（在新运行事件流或 `error` 之外的专用 `node_forked`/`forked` 事件，见 FR-4.7），异步/同步执行采用与现有离线入口一致的同步 `ExecuteAsync`（fork 端点默认同步返回最终结果或运行句柄——为控制请求超时，采用后台 `Task.Run` 推进并立即返回 `{newRunId, newRunKey}`（注意捕获 DI scope：后台任务开独立 `IServiceScopeFactory` scope 执行，禁止在请求 scope 释放后继续用其 DbContext），或者提供非托管同步执行端点；本方案采用**控制器内解析 fork 用例服务开独立 scope 后台执行并立即返回新运行标识**，事件时间线接口可轮询进度，原运行事件与检查点完全不可变）。 |
| FR-4.4 | 系统应扩展执行事件的可回放载荷：对 `model_call`（LLM/Agent 单次模型调用）与 `tool_result`（工具调用结果/错误）在**经 `ports.Mask.MaskAsync` 内容掩码端口脱敏后**写入事件载荷 `replay` 字段：模型 `replay = {callIndex, modelKey, requestDigest, responseContent, responseDigest, truncated}`，工具 `replay = {callIndex, toolName, argumentsDigest, content, contentDigest, errorCode?, truncated}`（`sha256` 十六进制摘要，`requestDigest` 对模型请求消息摘要/文本计算，不额外落完整 prompt 以控体积与敏感面；`responseContent`/`content` 为掩码后正文，按 UTF-8 字节数截断至 `Ai:Replay:PayloadMaxBytes`（默认 65536），超限置 `truncated=true`）；`AiEventRecordingModelInvoker`/`AgentRunner` 的非流式与流式路径均生成 `model_call`（流式累积全文后一次性记录 replay 载荷，流式增量原样转发不重复发模型帧），`AiEventRecordingToolInvoker` 成功与异常路径均生成 `tool_result`；`callIndex` 按 `(runId, nodeId, kind)` 或全局递增单调序号记录（回放索引按 `(nodeId, eventKind, 节点内序号)` 顺序匹配，模型与工具分开计数互不干扰）。事件表仍 append-only，仅经现有 `ai:eval:list` 时间线端点读取（载荷已脱敏）；`truncated=true` 的记录不支持精确回放。 |
| FR-4.5 | 系统应提供确定性回放执行：`AiReplayPorts`（Contracts 静态包装器）保留 `live` 包装与模型键覆盖，新增 `recorded` 模式工厂（输入 `inner: AiNodePorts` 与由源运行事件解析出的记录索引，返回包装后的 `AiNodePorts`）：`Model`/`Agent`/`Tool`（含 `ConfirmAsync`）端口在 `recorded` 下只查内存索引返回记录正文（写动作一律返回记录结果，绝不调用 `inner` 任何真实端口——`inner` 的 Model/Agent/Tool 端口直接不注入或传入抛异常哨兵以确保 0 触达，同时保留 `Mask`/`CitationBinder`/`Quota`（回放不重复扣真实配额，`Quota` 用透传安全实现或沿用当前调用方策略但测试断言模型/工具 0 调用）等非外部副作用端口并**修复既有漏传 `CitationBinder` 的问题**）；命中 `truncated=true` 或索引缺失时抛 Contracts 层 `AiReplayRecordMissingException`（`ErrorCodeValue = "REPLAY_RECORD_MISSING"`，因 Contracts 不引用模块 `AiWorkflowExecutionException`），由编排运行器/适配器捕获映射为 `AiOrchestrationRunCodes` 的 `REPLAY_RECORD_MISSING` 错误码，由调度器按节点失败收敛，禁止静默回落 live。删除旧 `offlineTools` 参数、`FreezeTools` 冻结工具表构建逻辑与 `FrozenToolSkipContent` 占位常量。 |
| FR-4.6 | 系统应升级评测策略：`AiEvalStrategy` 改为 `(string Label, string ModelKey, string ReplayMode = "live", bool CitationFocused = false)`，定义 `AiEvalReplayModes { Live="live", Recorded="recorded" }` 常量与归一化校验（非法 `ReplayMode` 在 `BatchRun` 入口拒绝返回参数错误，不静默按 live 执行）；`AiEvalDtos.AiEvalStrategyRequest` 改 `{label, modelKey, replayMode="live", citationFocused}` 并修复控制器漏传 `CitationFocused`；前端 `eval.ts`、批跑弹窗 `freezeTools` 勾选框改为 `replayMode` 下拉（`live` 真实模型 / `recorded` 录制回放）、报告策略标签展示执行模式；`AiEvalStrategyReport`/`AiEvalCaseScore` 增可选 `ReplayMode`（或 `StrategyLabel` 已含 label，补 `ReplayMode` 字段更清晰）供报告区分维度；`recorded` 策略要求评测用例 `SourceRunId` 有效（缺 `SourceRunId` 时该用例结果直接失败且错误码 `REPLAY_RECORD_MISSING`），用 `input.SourceRunId` 的事件载荷装配 `AiReplayPorts.WrapRecorded` 后调 `runner.TryDispatchAsync`（或 `ExecuteAsync` 同步主链），`live` 策略走真实模型执行；`AiEvalService` 仍走 `IAiEvalExecutionPort` 不变。 |
| FR-4.7 | 系统应把上述新行为纳入事件类型与时间线/回放 diff：`AiExecutionEventTypes` 增 `node_retry`、`node_forked`（回放缺失统一用既有 `error` 事件 + `code="REPLAY_RECORD_MISSING"` 载荷，或增 `replay_missing`——本方案选统一常量 `node_retry`、`node_forked` 两个新事件类型并写入 `AiWorkflowRunRecorder` 支持与时间线类型集合）；`node_retry` 由重试循环经事件写入端口（`AiWorkflowRunner` 通过新内部 observer 方法或 `IAiRunObserver` 默认接口方法/扩展 sink——为避免改 `IAiRunObserver` 接口破坏全部 fake 实现，优先在 `IAiRunObserver` 增带默认空实现的 `NodeRetryAsync` 方法并由 `AiWorkflowRunRecorder` 覆写写 `node_retry` 事件，NSubstitute/测试 fake 无需被迫实现）发出；`node_forked` 在 fork 创建的新运行开始时写入首条事件。`DiffAsync` 在现有节点 `content`/`nextNodeId` 对比之外，增加可选对比项（`AiReplayNodeDiff` 增可选字段 `ToolSequenceDiff`/`ErrorCodeLeft`/`ErrorCodeRight` 或新 DTO 列表字段带默认值，保持 OpenAPI 只做新增属性不破坏既有字段语义），对比双方 `tool_invoke`/`tool_result` 工具名序列与 `error` 错误码。 |

### FR-5 安全、可观测、契约与前端（贯穿）

| 编号 | 需求 |
| --- | --- |
| FR-5.1 | 系统应将 `grep_chunks` 的正则实现改为线性时间安全模式：`new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, MatchTimeout)`；模式预检与编译捕获 `ArgumentException`/`NotSupportedException` 统一转换为可读 `blocked` 结果，并给 `AiKnowledgeGrepResult` 增可选 `ErrorCode` 字段（正常为 null，正则编译/不支持为 `regex_unsupported`，超时或运行期拦截为 `regex_blocked`），`RetrievalToolSource.GrepChunksAsync` 把 `ErrorCode` 映射为工具错误信封码（非正则失败 `regex_unsupported` 提示改写法，`regex_blocked` 提示缩小模式）并保留 `blocked` 兼容状态；保留 `MaxRegexLength=256`、`MaxScanChunks=3000`、命中上限 50；工具描述明确“子串/简单 `|` 交替/字符类/简单量词可用（统一忽略大小写），禁止环视/反向引用/原子组，不支持时按提示改写后重试”。 |
| FR-5.2 | 系统应新增指标（复用既有 Meter：AI 对话/工具指标在 `PlatformMeter`（`MudAdmin`），知识库/判官指标在 `AiKnowledgeMeter`，无需新增 Meter 名但须核对 `ObservabilityArchitectureTests` 对 `MeterName` 常量引用与仪器命名的约束；指标 tag 维度闭合、无 prompt/chunk 正文等高基数值）：`ai.agent.model_step_limit`（tag: model）、`ai.agent.llm_retry`（tag: model, outcome=success/exhausted/non_retryable）、`ai.agent.finalize_synth`（tag: result=success/failed）、`ai.rag.claims.compile`（tag: mode=compiled/skipped/failed）与拒证计数（tag: gate=soft/hard 或 reason）、`ai.rag.claims.served`（tag: tool, result=claimed/seen）、`ai.rag.judge` 既有指标增补 batchDegraded 计数与 side tag、`ai.rag.compile_cache`（tag: kind, result=hit/miss/write）、`ai.workflow.node_retry`（tag: nodeType/outcome）、`ai.replay.recorded_call`（tag: kind=model/tool/agent, result=hit/miss/truncated）。指标统一收敛在既有 `AiChatMetrics`/`AiToolMetrics`/`AiKnowledgeMetrics`/`AiOrchestrationMetrics` 静态类或各域 metrics 类内按现有 `Meter`/`Counter` 创建模式扩展，不另造未订阅 Meter。用量口径明确并测试一致：Claim 抽取/图谱合并按 `Scene=compile`/`graph` 落 `sys_ai_usage`（与既有 Wiki/图谱一致）；合成兜底基于本轮模型消耗随对话轮次结算落对话用量（非独立免费通道，模型键取实际合成模型）；探测与校验按 `Scene=retrieval` 独立记用量、不预扣对话配额（FR-2.7）。 |
| FR-5.3 | 系统应更新配置治理：落 `appsettings.Shared.json` 的新配置节/键同步登记 `config.manifest.json` 对应文件 `Ai` 段 `keys`（未写入配置文件的纯默认值 Options 键不登记，避免 `ConfigManifestArchitectureTests` 反向校验“登记键必须真实存在”失败）；新增 Options 子类挂 `AiOptions.Model`（`AiModelRuntimeOptions`：含 `Retry`/`Steps`/`Synthesis` 子节，命名避开模型资产目录混淆）与 `AiRagOptions.Agentic`（`AiRagAgenticOptions`）、`AiRagCompileOptions.Claims/GraphMerge/Cache`、`AiRagJudgeOptions.KeepTopN/IntentRequired`、`AiToolRuntimeOptions.MaxParallelReadOnly`、模块侧 `AiReplayOptions.PayloadMaxBytes`（或按绑定归属——`Ai:Replay` 由模块 `AiReplayOptions` 绑定则 `PayloadMaxBytes` 也放该类并在模块注册 `ValidateOnStart`，`Ai:Model` 由宿主 `AiOptions` 绑定并提供 `GetValidationError()` 校验）。配置自检校验：Agentic 五维预算交叉校验、`KeepTopN` 0..50、`IntentRequired`、Compile Claims/GraphMerge/Cache 范围与 `EvidenceGate` 枚举、`MaxParallelReadOnly` 1..16 进 `AiKnowledgeRetrievalConfigRules`（保持类有效行 ≤350，超出则拆纯静态校验辅助类但规则类自身精简）；`Model` Retry/Steps/Synthesis 范围校验放 `AiPlatformConfigRules`（同样核对其 `ConfigCheckBudgets` 行预算 ≤350，不足则新增精简规则类并同步 `ConfigCheckBudgets`、`ConfigConsistencyValidator.Rules` 与顺序快照测试）；`AiReplay:PayloadMaxBytes` 1024..1048576 校验进 `AiReplayOptions.GetValidationError()` 及一致性规则（若需）；删除旧键 `AgenticMaxRounds` 及其规则；`appsettings.Shared.json` 同步写入需登记的新键并删除 `"AgenticMaxRounds": 3`。 |
| FR-5.4 | 系统应同步契约与前端最小面：`@mud/contracts` 的 `AiEvalStrategy`（请求 DTO 用 `replayMode`）/`AiEvalReport`/`AiEvalStrategyReport`、检查点摘要与 fork 请求/结果类型、编译设置 `ClaimsEnabled` 字段；视图与 API 层（均在 `frontend/admin`）：①知识库编译设置面板 `compile-graph-panel.vue` 增加 Claim 开关（与图谱/本体开关同 dirty/save 流），编译健康表若展示产物计数补 Claim 列或诊断计数；②运维快照 `documents/data.ts` 与 `model.d.ts` 移除 `agenticMaxRounds`；③评测批跑弹窗 `eval-batch-run-modal.vue` 将 `freezeTools` 改为 `replayMode` 选择、`eval-report-drawer.vue` 展示模式、回放面板 `replay-panel.vue` 增加检查点查询列表与“从此检查点分叉”操作（带确认 Modal，说明覆盖项可选 JSON 输入、原运行不变、审计留痕）与 `admin/src/api/ai/eval/index.ts` 两个 API 函数（端点路径静态可追踪以过 `check:api-drift`）；④补充 `zh-CN`/`en-US` 的 `pages/ai/eval.json`、`pages/ai/knowledge.json` 词条（不得含未声明命名空间 key）；不新增移动端重功能，对话/工具阶段文案不新增状态机（`read_chunk` 展示名与阶段文案保持既有映射不变）。 |
| FR-5.5 | 系统应在同一重构窗口删除旧路径（禁止双写/双读）：删除 `AiRagOptions.AgenticMaxRounds` 及 `AiAgenticBudget` 旧取 min 实现、运维快照 `agenticMaxRounds` 字段与前端引用；删除 `DecisionJudge` 静态熔断字段与仅问题级 prompt；删除旧 `read_chunk` 单 ID 委托签名与 `IAiKnowledgeDocumentReader.ReadChunkAsync` 单段方法（调用点统一迁到窗口方法）、`FreezeTools`/`offlineTools`/`FrozenToolSkipContent` 冻结工具注入路径与前端 `freezeTools` 字段/i18n；删除旧 `DynamicToolSearchState.Search` 纯子串匹配实现（改为分词打分实现本体，不留旧方法空壳）；删除旧正则 `RegexOptions.None` 回溯构造；删除编译 digest v3 旧值与旧产物兼容判断（digest 只按 v4 计算与比对）；删除未使用的旧配置键与 `BreakerKeyByModel` 伪开关。 |
| FR-5.6 | 系统应保证越权与数据面不变式：Claim/Compiler 缓存/事件 `replay` 载荷仅经既有权限与归属校验读取；编译缓存键不泄露跨租户内容（input hash 由输入内容决定，查询结果不返回缓存正文给无权用户）；fork 新运行继承原快照绑定与用户归属，执行时仍按当次用户权限与绑定集合重校验；所有新日志用 `[LoggerMessage]`、日期用 `TimeProvider`、序列化用 `JsonDefaults.*`，遵守仓库 ArchTests。 |

---

## 4. 系统设计

### 4.1 分层与落点

| 程序集/模块 | 变更 |
| --- | --- |
| `MudAdmin.Api.Contracts` | 新增 `IAiKnowledgeClaimReader` 及 DTO（`AiKnowledgeRetrievalContracts` 或新文件）、`AiKnowledgeClaimContracts`；扩展 `AiKnowledgeCompileSettingsVo/Bo`、`AiEvalStrategy`、`AiEvalReport`、回放检查点/fork 请求响应、`AiNodePorts`（如新增）；`AiWorkflowRunSummary` 增 `ForkedFromCheckpointId`；工具名/错误码常量补齐 |
| `MudAdmin.Application` | `AiToolDescriptor` 增 `AiToolCapability`；`IAiKnowledgeClaimReader` 作为可选依赖类型（若契约放 Contracts 则由 Contracts 引用）；`AiUsageScenes` 如缺 `Compile`/`Graph` 补齐（已有口径以代码为准） |
| `MudAdmin.AI` | `AiRunGuardingChatClient`（步骤/必调工具/重试）、`AiAgentFactory`/`AiModelTurnRunner` 接入；`AiTurnEngine` 收口重构与合成；`AiRetrievalLedger` 升级；`RetrievalToolSource`/`GraphToolSource` 契约升级与 Claim 呈现；`DecisionJudge` 重构；`KnowledgeStructureReader`（模块侧）不改，工具源消费；`AiKnowledgeClaimExtractor`（实现 Claim 抽取端口）、`KnowledgeGraphEntityRelationExtractor` 合并裁决增强；`AiEvalExecutionAdapter` 回放模式；`AiReplayPorts` 扩展；动态工具检索评分；事件/工具能力/并发门 |
| `modules/AIKnowledge` | 新实体 `AiKnowledgeClaim` + 映射 + 编译存储读写；`AiKnowledgeCompileExecutor` 新 `claims` 阶段与 digest v4；`AiKnowledgeCompileCacheStore`（模块持久化）与端口；Claim 读取器实现；`AiKnowledgeBase.ClaimsEnabled` 字段与设置；`AiKnowledgeGraphExtractor` 合并编排；`AiKnowledgeGrepReader` 安全正则；`AiKnowledgeModule` 注册 ClaimReader；`AiKnowledgeRetrievalConfigRules` 相关校验（宿主）；控制器/设置契约 |
| `modules/AiOrchestration` | `AiWorkflowCompiler`（retryPolicy 校验、节点白名单）、`AiWorkflowRunner`（重试、剩余墙钟、fork 种子、事件）、`IAiWorkflowCheckpointStore`（已有 List 够用，无需新增查询端口，fork 复用）；`AiOrchestrationRunner`（fork 入口、新运行创建、复用执行主链）；`AiReplayService`/`AiReplayStateBuilder` 扩展；`AiEventRecordingPorts` 扩展记录脱敏载荷；`AiEvalService`/`AiEvalExecutionPort` 策略适配；`AiEvalController` 增检查点/fork 端点；新事件类型/指标 |
| `MudAdmin.SharedKernel` | `AiOptions` 新节/字段；`AiKnowledgeRetrievalConfigRules`（Hosting 项目实际路径）；指标名 `TelemetryNames`；配置 manifest |
| 前端 packages / 三端 | `@mud/contracts` 类型、`@mud/ai` 调用适配、admin 编译设置与评测回放页最小 UI、i18n 词条 |

### 4.2 数据模型（CodeFirst 自动同步，无旧数据迁移）

| 表/字段 | 变更 | 说明与索引 |
| --- | --- | --- |
| `ai_knowledge_claim`（新） | `AuditableEntity` | 字段：`id` PK、`knowledge_id`、`document_id`、`chunk_id`、`chunk_no`?（可由 chunk 回表，不冗余则省略）、`statement` varchar(512)、`evidence_quote` varchar(512) nullable、`quote_start` int nullable、`quote_end` int nullable、`quote_status` varchar(16)（`exact`/`unverified`）、审计列；索引 `idx_ai_knowledge_claim_chunk(knowledge_id,document_id,chunk_id)`、`idx_ai_knowledge_claim_doc(document_id)`、`idx_ai_knowledge_claim_knowledge(knowledge_id)`；映射加入 `AiKnowledgeCompileEntityMappings`，`CompleteAsync/PurgeAsync` 同代替换 |
| `ai_knowledge_compile_llm_cache`（新） | `EntityBase`（实体类自行声明 `public long Id { get; set; }`） | `id`、`cache_key` char(64) unique、`kind` varchar(32)（wiki/claim/graph_extract/graph_merge）、`model_key` varchar(100)、`prompt_version` varchar(32)、`response_json` longtext（映射 -1）、`input_tokens`、`output_tokens`、`expires_at`、`create_time`；索引 `uk_compile_llm_cache_key`（唯一）、`idx_compile_llm_cache_expires`；映射加入 `AiKnowledgeCompileEntityMappings`（DomainEvents 忽略方式与现有实体一致）；模块持久化 `AiKnowledgeCompileCacheStore` 实现 Contracts 的 `IAiKnowledgeCompileCache`（`GetAsync`/`SetAsync`/`DeleteExpiredAsync`） |
| `ai_knowledge`（原稿误写表名 `ai_knowledge_base`，已纠正） | 加列 `claims_enabled` nullable bool（Position 35） | 库级覆盖全局 Claim 开关，进 `AiKnowledgeBase`、`AiKnowledgeEntityMappings`、`AiKnowledgeStore.UpdateAsync` 可写列清单、`IAiKnowledgeSettings`、`AiKnowledgeCompileSettingsVo`/`Bo`、编译设置 Query/Command Handler 与 `AiKnowledgeBasicCommands` 通用更新夹带拒绝；无旧数据迁移 |
| `sys_ai_workflow_run` | 加列 `forked_from_checkpoint_id` nullable bigint；复用既有闲置列 `ResumeFromRunId` 写原运行 ID（不加 `origin_run_id` 冗余列） | 分叉溯源；`Source` fork 固定 `automation`；映射 `AiOrchestrationEntityMappings` 同步加列；不对既有行兼容（新库直接建列） |
| `sys_ai_workflow_checkpoint` | 无结构变更 | 继续 append-only；fork 只读原检查点 `StateJson` |
| `sys_ai_execution_event` | 无结构变更（payload JSON 扩展） | `event_type` 增 `node_retry`、`node_forked`（回放缺失沿用 `error` 事件且 `code=REPLAY_RECORD_MISSING`）；`model_call`/`tool_result` payload 增 `replay` 对象；`AiExecutionEventTypes` 与前端时间线类型映射同步 |
| `sys_ai_usage` | 无结构变更 | `AiUsageScenes` 已核实存在 `Chat/Index/Retrieval/ClaimReview/Memory/Compile/Graph` 全部常量，无需新增 Scene |

### 4.3 端口与关键契约

**新增端口（Contracts）：**

```csharp
public interface IAiKnowledgeClaimReader
{
    Task<IReadOnlyList<KnowledgeClaimItem>> ListByChunksAsync(KnowledgeClaimQuery query, CancellationToken ct = default);
}

public sealed record KnowledgeClaimQuery(
    long UserId,
    IReadOnlyList<long> KnowledgeIds,          // 智能体绑定集合；空集合一律拒绝
    IReadOnlyList<long>? DocumentIds,          // 可选范围
    IReadOnlyList<long> ChunkIds,              // 1..100 锚点分段
    int Limit = 60);

public sealed record KnowledgeClaimItem(
    long ClaimId, long ChunkId, long DocumentId, long KnowledgeId,
    string Statement, string? Quote, int? QuoteStart, int? QuoteEnd,
    string QuoteStatus, int ChunkNo, string FileName);
```

- 可见性校验与 `IKnowledgeStructureReader`/`IKnowledgeGraphReader` 同口径：库 Enabled + 绑定集合包含 + `ReadBit` + 文档 Ready + Chunk 当前代且可见；越权/不存在统一返回空项或 `forbidden` 由调用方降级，不泄露存在性。
- **事件 `replay` 载荷形状（示例）**：`model_call` payload.replay = `{callIndex, modelKey, requestDigest, responseContent, responseDigest, truncated, failed, errorCode}`（后两者仅失败调用出现）；`tool_result` payload.replay = `{callIndex, toolName, argumentsDigest, content, contentDigest, truncated, errorCode}`。读取端仅通过既有时间线端点（权限 `ai:eval:list`）返回，输出内容已脱敏。
- **编排 fork 契约**：`AiReplayForkRequest(long RunId, long CheckpointId, IReadOnlyDictionary<string,JsonElement>? Variables = null, IReadOnlyDictionary<string,AiReplayNodeOutputOverride>? NodeOutputs = null, string? RunKey = null)`；校验锚定快照归属/状态与三元组，返回 `AiReplayForkResult(long NewRunId, string NewRunKey)`；执行由新运行主链推进（可立即 `TryDispatch` 或排队按 Source 语义，产品口径：fork 默认离线 `Source=automation` 不写会话）。

### 4.4 核心流程

**A. 模型调用护栏链（单次对话尝试内）**

```
AiTurnEngine（准备/预算/配额/收口/落库）
  └─ AiModelTurnRunner（每次尝试新建 ChatClientAgent）
       └─ AiAgentFactory 构造 ChatClientAgent（UseProvidedChatClientAsIs=true）与显式 IChatClient 链：
            FunctionInvokingChatClient（AllowConcurrentInvocation=true，MaximumIterationsPerRequest=MaxModelSteps+4 仅作框架兜底）
              └─ AiRunGuardingChatClient（内层每次模型请求计步/超步去工具收口/必调首检索 ToolMode，均改 Clone 副本）
                   └─ AiRetryingChatClient（首可见增量前瞬态重试/指数退避/取消判定，重试不重复计步）
                        └─ provider 裸 IChatClient
```

- 流式：`AiRetryingChatClient` 从内层流预取首个内层流更新（`await enumerator.MoveNextAsync()`）；预取前失败→按瞬态错误分类用 `Task.Delay(delay, timeProvider, ct)` 退避重试；预取成功→把首增量重新并入后续枚举流交给下游（FICC），此后内层任何错误不重试直接上抛。一旦向下游 `yield` 过任何更新即不再重试，宁可保守不可重发。
- 合成兜底由 `AiTurnEngine` 收口阶段调用 `AiModelTurnRunner.InvokeAsync`（无工具、低预算、独立超时 `Ai:Model:Synthesis:TimeoutSeconds`），通过同一 `sink` 下发（`OnTextDeltaAsync`），随后走既有 `AfterAgent`/引用绑定/掩码/落库/配额；若本轮已交付部分帧且随后失败，则不合成，保留部分内容并按既有错误帧协议结束。

**B. Agentic 循环（预算与验证）**

1. 准备阶段按 `AiAgenticDepth` 解析 `AiAgenticBudget`（五维），绑定 `AiTurnAttemptScope.Retrieval`。
2. 首调前 `AiRunGuardingChatClient` 检查必调工具完成状态，未完成强制 `search_knowledge`。
3. 工具调用洋葱：`ToolGuard`（预算/超时/信封）→ `Approval` → `Reduction` → `ToolInvoke` 消化并发能力门；`search_knowledge` 内部执行检索管线 → 判官（intent/keepTopN/side）→ 引用绑定 → **ClaimReader 按命中 chunk 附 Claim 区块** → 写入账本（`(chunkId, textHash)` 去重）→ 输出含 `[ID:n]` 与 `seen` 指针。
4. `read_chunk` 锚点窗口读取，默认 Claim-first（无 Claim 回退原文），`raw=true` 返回原文；`navigate_tree` 附加匹配 Claim 行。
5. 看门狗在每轮工具结果后更新：同调用/停滞/已展示未精读提示；预算耗尽时返回 `blocked` 信封并依赖 `AiRunGuardingChatClient` 在超步时强制收口；无正文由合成兜底兜底。
6. `CompiledProbeEnabled=true` 时，在进入循环前执行一次“检索→取 Claim→合成→校验”；无论成败都不得提前占用账本编号，失败则丢弃草稿并进入正常循环。

**C. Claim 编译与命中流程**

```
索引完成 → 编译阶段 tree → page_index → wiki → claims → graph → ontology
  claims: 每批 4 可见非空 chunk → [LLM缓存 hit? 复用 : ClaimExtractor 调用]
          → 逐字证据门（soft/hard）→ 归属校验/限额 → 随 CompleteAsync 先删后插 + 状态行 Version CAS 写入
检索/精读: 命中 chunk（可见性/绑定/代次校验后）→ ClaimReader.ListByChunksAsync
          → 渲染 claim 区块（statement + quote + ref=[ID:n]）→ 入账本（源 Chunk 编号）
```

**D. 检查点 fork 与 recorded 回放**

```
query checkpoints(runId) → 选择 checkpointId → fork(runId, checkpointId, overrides)
  → 校验三元组 → 新 run（ForkedFromCheckpointId, ResumeFromRunId, 新 runKey, Source=automation）
  → AiCanvasState.Restore + 改写新 RunId/RunKey/Source=automation + 应用受控覆盖 → 新运行写 node_forked 首事件 → 后台独立 scope 调度器跳过已完成节点继续执行
recorded 回放：
  eval strategy ReplayMode=recorded + SourceRunId → 按事件对象构建 ReplayIndex(nodeId/callIndex)
  → AiReplayPorts 命中记录则返回（不调用真实模型/工具）；缺失/截断 → node 失败 REPLAY_RECORD_MISSING
```

### 4.5 配置清单（新/改/删，全部登记 `config.manifest.json`）

| 键 | 默认 | 取值与校验 | 说明 |
| --- | --- | --- | --- |
| `Ai:Model:Retry:Enabled` | `true` | bool | 关闭时退回原首帧降级行为 |
| `Ai:Model:Retry:MaxAttempts` | `2` | 1..5（额外重试次数） | 总尝试 = 1+值 |
| `Ai:Model:Retry:BaseDelayMs` / `MaxDelayMs` | `400` / `4000` | 0..60000 / ≥Base | 指数退避 + 抖动 |
| `Ai:Model:Steps:MaxStepsPerTurn` | `20` | 1..200 | 非 Agentic 生效；Agentic 取档位 |
| `Ai:Model:Synthesis:Enabled` | `true` | bool | 终答合成兜底 |
| `Ai:Model:Synthesis:ModelKey` | `null` | 空取本轮模型 | 独立合成模型可配 |
| `Ai:Model:Synthesis:TimeoutSeconds` | `30` | 5..120 | 合成独立超时 |
| `Ai:Model:Synthesis:MaxOutputTokens` | `2048` | 256..8192 | 合成输出上限 |
| `Ai:Tools:MaxParallelReadOnly` | `4` | 1..16 | 只读工具并发上限；写/执行/网络串行 |
| 沿用 `Ai:Rag:AgenticRetrievalEnabled` | `false` | bool | 既有总闸，删除重复新键 `Ai:Rag:Agentic:Enabled` |
| `Ai:Rag:Agentic:DepthBudgets` | Low/Medium/High 见 FR-2.1 | 五维各自区间 + ≤全局硬上限 | 替换旧 `AgenticMaxRounds` |
| `Ai:Rag:Agentic:ForcedFirstRetrieval` | `true` | bool | FR-2.2 |
| `Ai:Rag:Agentic:MaxSameCall` / `StallThreshold` | `2` / `2` | 1..10 | 复用账本护栏默认值可配 |
| `Ai:Rag:Agentic:CompiledProbeEnabled` | `false` | bool | FR-2.7（需评测达标再开） |
| `Ai:Rag:Agentic:ProbeMinClaims` | `3` | 1..50 | 探测门槛 |
| `Ai:Rag:Judge:KeepTopN` | `3` | 0..50 | 0 表示全判；FR-2.5 |
| `Ai:Rag:Judge:IntentRequired` | `true` | bool | 工具层校验；关时回退问题文本 |
| `Ai:Rag:Compile:Claims:Enabled` | `true` | bool | 全局 Claim 开关，库级可覆盖 |
| `Ai:Rag:Compile:Claims:MaxClaimsPerDoc` / `PerChunk` / `BatchSize` | `300` / `12` / `4` | 1..2000 / 1..32 / 1..16 | 组合护栏 |
| `Ai:Rag:Compile:Claims:EvidenceGate` | `"soft"` | soft/hard | 逐字证据门 |
| `Ai:Rag:Compile:Claims:MaxQuoteChars` | `512` | 64..1024 | 引文上限 |
| `Ai:Rag:Compile:GraphMerge:Enabled` | `true` | bool | 仅图书开启图谱生效 |
| `Ai:Rag:Compile:GraphMerge:CandidateThreshold` | `0.65` | 0..1 | 候选粗筛阈值（一元+bigram 混合相似度，适配短中文实体名） |
| `Ai:Rag:Compile:GraphMerge:BatchWindowUsage` | `0.2` | 0.05..0.5 | 批量裁决窗口系数 |
| `Ai:Rag:Compile:Cache:Enabled` / `TtlDays` | `true` / `30` | bool / 1..365 | 编译 LLM 缓存 |
| `Ai:Replay:PayloadMaxBytes` | `65536` | 1024..1048576 | 事件回放载荷上限 |
| 删除：`Ai:Rag:AgenticMaxRounds`；`Ai:Tools:MaxCallsPerTurn` 语义调整 | — | — | 旧键从 manifest/校验/共享配置/前端移除；`MaxCallsPerTurn` 仅保留为 config 模式工具预算 |

> 说明：上表选项类位置落 `AiOptions.cs`（新增 `AiOptions.Model` → `AiModelRuntimeOptions`，下含 `AiModelRetryOptions`/`AiModelStepOptions`/`AiModelSynthesisOptions`；`AiRagOptions.Agentic` → `AiRagAgenticOptions` 含 `DepthBudgets`（`Low/Medium/High` 三个 `AiAgenticDepthBudgetOptions` 对象，各含 `MaxRounds/MaxModelSteps/MaxToolCalls/WallClockSeconds/MaxRetrievedChars` 与 `MaxRounds/MaxModelSteps/MaxToolCalls/MaxWallClockSeconds/MaxRetrievedChars` 全局硬上限字段直接挂 `AiRagAgenticOptions`）；`AiRagCompileOptions` 下加 `Claims/GraphMerge/Cache`）以及模块 `AiReplayOptions`（加 `PayloadMaxBytes`）。凡写进 `appsettings.Shared.json` 的键必须在 `config.manifest.json` 同文件条目的 `keys` 中列出，否则 `ConfigManifestArchitectureTests` 报错；反之上表仅为说明默认值来源的纯内部默认项可不写配置文件。

---

## 5. 一步到位重构策略（项目未发布）

1. **数据层**：CodeFirst 自动建/改表；`ai_knowledge_claim`、`ai_knowledge_compile_llm_cache` 直接新增，`ai_knowledge.claims_enabled`、`sys_ai_workflow_run.forked_from_checkpoint_id` 直接加列；不写数据迁移脚本、不保留旧表/旧 digest 状态分支。既有演示/测试数据由 Seeding/测试夹具重建。
2. **编译产物**：`AiKnowledgeCompileDigest.CurrentVersion = 4`；部署后所有文档编译状态视为过期，下一次编译（或运维触发整库重编）全量重建；不读 v3 产物（`LoadTree/Pages/Wiki/Claims` 统一按当前版本状态读取，未编译返回空/`not_compiled`）。
3. **配置**：删除旧键与旧 Options 属性；`config.manifest.json`、`appsettings.Shared.json`、`ConfigConsistencyValidator` 规则、前端设置展示同 PR 更新；无别名、无回退读旧键。
4. **代码旧路径**：在同窗口删除（见 FR-5.5），禁止新旧并行；接口签名变更直接改所有调用点与契约基线（OpenAPI/黄金报文/权限基线位于 `backend/tests/MudAdmin.ContractTests/Baselines/`，由 `contract-gate.ps1 -UpdateBaseline` 生成后人工审查 diff）。
5. **种子/模板**：内置模板如需带 `retryPolicy`/Agentic 默认值，由 `InstallSeedData`/`AiAgentTemplateSeeds` 按新 schema 重声明；不处理旧模板行。
6. **发布门禁**：`./tools/gate.ps1 -Profile Full`、`./tools/contract-gate.ps1`、`pnpm lint && pnpm typecheck && pnpm test:unit`，修改构建/依赖边界后追加 `pnpm gate`。

---

## 6. 实施工作包与顺序

> 单重构窗口内执行；W1~W4 为 P0/P1 必需，W5 为收尾与收益验证。各包均带对应单测与契约更新。

| 包 | 内容 | 主要落点文件 | 依赖 |
| --- | --- | --- | --- |
| **W0（Spike 结论已出，落地为常驻单测）** | 已定案 `UseProvidedChatClientAsIs=true` + 显式 FICC 外包 `AiRunGuardingChatClient`（内层）+ `AiRetryingChatClient`（最内层）；以常驻单元测试验证 MEAI 10.11.1/11.0.1 下流式与非流式步数收口、`RequireSpecific` 强制检索、预取首帧重试不重复输出 | `MudAdmin.AI/Chat/Turns/AiAgentFactory.cs`、`AiModelTurnRunner.cs`、`MudAdmin.UnitTests/Ai/Chat/*Guard*Tests.cs` | 无（结论见 §0.4.2/§0.6） |
| **W1（P0 运行时护栏）** | FR-1.1~1.6：模型步数装饰/强制收口/重试/部分输出守卫/合成兜底/收口统一；FR-5.1 grep 安全正则；FR-1.8 动态工具检索评分 | `AiAgentFactory.cs`、`AiModelTurnRunner.cs`、`AiTurnEngine.cs`、`AiResponseFinalizer.cs`、`AiKnowledgeGrepReader.cs`、`DynamicToolSearchMiddleware.cs`、`AiOptions.cs`、配置/校验/指标 | W0 |
| **W2（P0 Agentic + 证据治理）** | FR-2.1~2.6 + FR-1.7 工具并发能力：预算解耦、必调工具、工具契约升级（intent/字符串 ID/锚点窗口/claim-first）、账本去重与看门狗、判官重构与熔断隔离、Claim 呈现；`AiRetrievalToolSource`/`GraphToolSource`/`AiKnowledgeStructureReader` 侧配套 | `AiAgenticBudget.cs`、`AiRetrievalLedger.cs`、`DecisionJudge.cs`、`RetrievalToolSource.cs`、`GraphToolSource.cs`、`AiToolDescriptors.cs`/`AiToolCatalog.cs`、`AiTurnToolsetBuilder.cs`、`AiMiddlewarePipeline.cs`、`AiKnowledgeGrepReader.cs`、`IAiToolCatalog.cs`、`AiKnowledgeRetrievalConfigRules.cs` | W1（装饰器接入） |
| **W3（P1 Claim/编译/缓存）** | FR-3.1~3.9：Claim 实体/映射/存储/端口/抽取器/证据门；工具消费；图谱语义合并；编译 LLM 缓存；digest v4、库级开关、编译设置/前端、`AiKnowledgeCompileExecutor` 与 `CompleteAsync` | `Domain/AiKnowledgeClaim.cs`、`Persistence/Compile/*`、`Application/Compile/*`、`Application/Ports/IAiKnowledgeCompileStore.cs`、`IKnowledgeClaimReader.cs`（Contracts）、`MudAdmin.AI/Retrieval/KnowledgeClaimExtractor.cs`、`KnowledgeGraphEntityRelationExtractor.cs`、`AiKnowledgeCompileContracts.cs`、前端编译设置页 | W2（Claim 工具呈现约定） |
| **W4（P1 编排运行时）** | FR-4.1~4.7：节点重试与编译校验；剩余墙钟；检查点 fork API/服务；事件 replay 载荷（脱敏）与 `AiReplayPorts`；`AiEvalStrategy` ReplayMode 与 adapter；检查点/fork/评测前端最小面 | `modules/AiOrchestration/Core/Compile/AiWorkflowCompiler.cs`、`Components/AiNodeComponentRegistry.cs`、`Runtime/AiWorkflowRunner.cs`、`Runtime/AiOrchestrationRunner.cs`、`Runtime/AiEventRecordingPorts.cs`、`Runtime/AiReplayService.cs`、`Runtime/AiEvalService.cs`、`Runtime/AiEvalModels.cs`、`MudAdmin.AI/Orchestration/AiEvalExecutionAdapter.cs`、`AiReplayPorts.cs`、`Api/Controllers/AiEvalController.cs`、Contracts、前端 | W1/W3（事件载荷可与 W3 并行） |
| **W5（收尾与质量）** | FR-2.7 编译证据探测开关与评测；FR-5.2~5.6 指标/契约/前端/文档/需求基线修订；评测集扩充与基线固化；删除清单复核；全量门禁 | 全仓相关、`docs/需求说明-*`、`docs/contracts/*`、`AiKnowledge/高阶能力验收记录`、`tools/`评测脚本 | W1~W4 |

---

## 7. 测试与验收

### 7.1 自动化测试矩阵

| 层 | 必覆盖用例 |
| --- | --- |
| Unit（`UnitTests` / `AiKnowledge` / `AiOrchestration` 各模块测试） | ① 模型步数：未超限不改参数、超限剥离工具并注入收口语、强制必调工具在本轮完成后释放；② 重试：首帧前 5xx 重试成功、首帧前 4xx 不重试、已产出首帧后异常不重试、退避/取消语义；③ 合成：步骤耗尽无正文触发合成、用户取消不合成、合成失败返回可读错误、用量/配额/掩码/引用一致；④ 预算：档位与全局硬上限交叉校验、与 `MaxCallsPerTurn` 解耦、五维耗尽边界；⑤ 账本：同 chunk 同文本只发指针、不同窗口重发、同调用拦截、停滞/未读提示；⑥ 判官：intent 生效、keepTopN 豁免、侧别/批失败仅该批降级、熔断按模型键隔离且并发竞争安全、超时降级；⑦ 工具契约：intent 校验、字符串 ID 解析/超长/非法、anchor 窗口合并与上限、claim-first/raw 切换、越权/绑定外拒绝；⑧ Claim：逐字定位（空白/全半角/大小写归一化、失败 soft/hard、跨块归属拒绝）、编译降级、digest v4 变化项、缓存命中/过期/版本失效；⑨ 图谱合并：候选阈值、批窗口切分、别名回写关系、合并不变量、LLM 失败降级；⑩ 编排：节点重试成功/失败/不允许节点编译拒绝/检查点只在成功后写/事件与指标/不重复计 UsedNodes、剩余墙钟超时、fork 覆盖校验与三元组拒绝、事件载荷脱敏/截断/recorded 缺记录失败；⑪ grep：ReDoS 模式在毫秒级 blocked、环视/反向引用可读错误、大小写与超时；⑫ 工具并发能力：只读并发不超过上限、写动作串行进入提案槽位；⑬ 动态工具检索：分词/`+`/`select:` 与授权隔离 |
| Integration / Component（离线） | Claim 编译→存储→ClaimReader 可见性/绑定/代次过滤；判官与检索管线联动；编排节点重试与并行/宏/挂起组合；fork 后新运行事件与检查点隔离；记录载荷经掩码端口后存入/读取 |
| E2E（`Category=E2E`，SQLite + Redis，脚本化模型客户端） | ① 多跳知识问答：固定脚本模型按 intent 执行 8 轮检索/精读、Claim 命中引用回源、预算耗尽触发合成或正确收敛；② Agentic 首调强制检索与判官 keepTopN；③ 编排 fork：从含变量/节点输出覆盖的检查点分叉并成功续跑、原运行不变；④ recorded 回放：真实端口断言 0 调用且结果与录制一致、缺失记录按失败收敛；⑤ 评测 `ReplayMode` 两种策略报告可比；⑥ 编译开关变化触发整库重编且 Claim 产物计数/健康视图正确；⑦ 工具并发写动作单飞 |
| 评测/收益门禁 | 现有 `tools/recall-eval.ps1` 扩为多跳集（新增 Claim 覆盖、引用准确率、单题 token/时延）；Claim 锚定与合成兜底对比基线；`CompiledProbeEnabled` 仅在真实模型评测达到阈值（建议：答案质量增益 ≥0.1、图谱/Claim 侧引用准确率 ≥0.7、单题输入 token 降幅 ≥20%）后由产品决定默认开启；机制测试不替代收益数字，报告落 `docs/PRD/` 留档 |
| 架构/契约门禁 | `InfrastructureBoundaryTests`/`DependencyTests`、`TransactionArchitectureTests`、`DateTimeArchitectureTests`、`JsonSerializationArchitectureTests`、`IdentifierNamingArchitectureTests`、`CommentHygieneArchitectureTests`、`ConfigManifestArchitectureTests`、`OperLogDeclarationArchitectureTests`、`AuthorizationArchitectureTests`、`contract-gate.ps1`、前端 `pnpm check:*` |

### 7.2 验收清单（DoD）

- [ ] §3 全部 FR 有实现与测试证据；§0.5 需求基线/配置/契约/验收记录已同步差异。
- [ ] G-01~G-18 逐项关闭（或明确列为非目标/待评审）；无新增已知缺陷。
- [ ] 旧路径删除复核：代码搜索不到旧 `AgenticMaxRounds` 取 min、旧 `FreezeTools`、旧 `read_chunk` 单 ID 签名、静态 `DecisionJudge` 熔断、回溯正则；配置清单不含孤儿键。
- [ ] 全量门禁绿：`./tools/gate.ps1 -Profile Full`、`./tools/contract-gate.ps1`、前端 `pnpm lint && pnpm typecheck && pnpm test:unit`；改动产物/边界后 `pnpm gate`。
- [ ] 新指标在 Prometheus/日志可见，新增配置键有校验失败拒绝启动的测试。
- [ ] 不出现越权读取 Claim/缓存/回放载荷；fork 继承归属且权限重校验。

---

## 8. 风险与开放问题

| 风险/问题 | 影响 | 应对 |
| --- | --- | --- |
| MAF 1.28 显式 FICC + 内层装饰器对流式 `ChatOptions` 修改的兼容（已通过包契约确认并在 W0 单测兜底验证） | 步数/必调工具未按预期生效 | `AiRunGuardingChatClient` 放 FICC 内层每次模型请求拦截、修改 `Clone()` 副本、FICC `MaximumIterationsPerRequest` 设为 `MaxModelSteps+4` 保证软收口先触发；单测失败时回退为 `AiModelTurnRunner` 外层循环驱动（接口不变） |
| Claim 抽取增加编译 LLM 成本 | 大规模文档首次索引变慢/费用升 | 批 4、限额、库级开关、编译缓存、降级不阻断、`Scene=compile` 用量可见；以指标评估后再决定默认开启范围（默认 true 但允许单库关） |
| 图谱 LLM 合并误合并 | 知识失真 | 仅高阈值候选送判、批窗保守、合并不变量、失败保双实体、结果计数可审计；先在图谱默认关闭的库上验证 |
| recorded 回放载荷含敏感内容/体积膨胀 | 隐私与存储 | 复用内容掩码端口后落库、单载荷字节上限、仅评测权限可见、后续清理/保留策略可配；`truncated` 明确不可精确回放 |
| `NonBacktracking` 正则语法子集变窄 | 既有用户正则不兼容 | 项目未发布无兼容负担；工具描述/错误信封给出可改写示例（`|`/`. *`/字符类），测试覆盖常见模式 |
| 工具并发门与提案槽位死锁/次序 | 写动作卡死或覆盖 | 单飞互斥 + 提案槽位 CAS + 并发测试（读写混合、异常释放、超时取消） |
| 配置破坏性重构遗漏同步 | 启动被 manifest/一致性校验拒绝或前端漂移 | W1 起同 PR 更新 manifest/Shared/前端/需求基线，CI 门禁兜底 |
| 开放问题：`Ai:Rag:AgenticRetrievalEnabled` 默认是否在 W5 真实模型评测达标后打开 | 产品放量节奏 | 本期保持 false 并交付评测口径与脚本扩展；由产品依据收益数据决策，另立变更记录 |

---

## 附录 A · RAGFlow 借鉴映射与出处（Apache-2.0）

| 本方案条目 | RAGFlow 参照（Go） | 移植/借鉴方式 |
| --- | --- | --- |
| FR-1.1/1.3/1.4 | `internal/harness/core/retry.go`、`failover.go`、`model_chain.go`（包装链顺序、部分输出不重试）；`internal/agentic_rag/agent.go:199-260`（重试守卫） | 转写语义为 C# `DelegatingChatClient` + `TimeProvider` 退避；不照搬 Go 泛型/AsyncIterator |
| FR-1.5 | `internal/agentic_rag/agent.go:1808-1960`（finalizeAnswer、独立 SynthModel、空闲/总超时） | 移植“预算耗尽后确定性合成 + 独立模型/超时”语义；不用其 Evidence 字符串拼接，改用本仓引用/掩码 |
| FR-2.2 | `internal/agentic_rag/retrieval_model.go:30-125`（真实 tool/result 配对强制工具） | 语义移植，落地于 `ChatOptions.ToolMode`/收口语 |
| FR-2.4 | `internal/agentic_rag/evidence_registry.go:27-100`（id+text hash 已展示去重）；`locate_watch.go`/`served_unread_watch`（看门狗） | 在 `AiRetrievalLedger` 增量实现，不新建第二套编号器 |
| FR-2.5 | `internal/agentic_rag/decision_filter.go:88-120,140-200`、`decision_judge.go`、`decision_failover.go` | 移植 intent、keepTopN=3、按侧分类、批失败语义；保留本仓熔断并修复为按模型键隔离 |
| FR-2.6/FR-3.4/FR-3.9 | `internal/agentic_rag/compiled_evidence.go`、`tool_list_chunks.go`、`tool_navigate_structure.go`（claim-first/线索与 `[ID:n]`） | 移植“命中 chunk 锚定 Claim 优先返回”；不做 Claim 文本腿（非目标） |
| FR-3.1/3.2/3.7 | `internal/ingestion/component/knowledge_compiler/tree/claims.go`（claim 批 4、逐字证据门 soft/hard、`LocateEvidence`）；`common/llmcache.go` | 移植证据定位归一化与门模式；缓存按本仓 FreeSql 表实现，prompt 版本入键 |
| FR-3.3/3.4/3.5 | `tree/claims.go` 的 Claim 行形态与可见性/阶段过滤 | 关系表 + Contracts 只读端口，不改写 ES/文档模型 |
| FR-3.6 | `internal/ingestion/component/knowledge_compiler/structure/merge.go:41-120,792-960`（余弦候选 + LLM 批裁决 + 别名回写 + 合并不变量 + `maxWindowUsage=0.2`） | 移植合并协议与批窗拆分；候选相似度用字符 n-gram/词项 Jaccard 替代 embedding（不增 embedding 调用），合并不变量保留原文保真要求 |
| FR-3.8 | `internal/ingestion/component/knowledge_compiler/common/types.go` 的 Variant/digest 口径；`wiki/wiki.go` MAP 批状态 | 只借 digest/prompt 版本化思想；不做 RAPTOR/hypergraph |
| FR-4.1/4.2 | `internal/harness/graph/graph` 节点 `RetryPolicy`、`graph/pregel/retry.go`、`graph/graph/state_inspector.go`（时间旅行/状态更新） | 仅借鉴语义（节点级重试、剩余墙钟约束、受控状态更新只经 fork），调度器仍用自研 DAG |
| FR-4.3/4.4/4.5 | `internal/harness/replay/{replay,fork,diff,injector}.go`（ModelOverride/ToolOverride/Fork/Diff）、`events/recorder.go` | 以事件载荷 + 新运行 fork 实现；记录经本仓掩码，缺记录失败不静默 live |
| FR-5.1 | `internal/agentic_rag/tool_grep_chunks.go`（受限正则/工具描述约束） | 本仓改用 .NET `RegexOptions.NonBacktracking`（原生线性时间）+ 模式预检；工具描述对齐可改写指引 |
| FR-1.7/1.8 | `internal/harness/core/contracts.go` `ToolCapability`；`middlewares/dynamictool/toolsearch/toolsearch.go` | 移植能力分级与 `+required`/`select:` 检索语法，接入现有工具洋葱与授权 |

> 移植声明：以上均为**设计/语义级借鉴**，不直接复制 Go 源文件；如后续实现代码与 RAGFlow 受版权保护的表达近似，须在文件头标注 Apache-2.0 出处与本 PRD 条目编号，满足再分发要求。

---

## 附录 B · 代码证据索引（实现时逐项核对）

| 区域 | 关键文件 |
| --- | --- |
| 运行时/模型/工具 | `backend/framework/MudAdmin.AI/Chat/Turns/AiTurnEngine.cs`、`AiModelTurnRunner.cs`、`AiAgentFactory.cs`、`AiTurnPlanner.cs`、`AiTurnToolsetBuilder.cs`、`AiAgenticBudget.cs`、`AiRetrievalLedger.cs`；`Middleware/*`（`AiMiddlewarePipeline.cs`、`ToolGuardMiddleware.cs`、`ReductionMiddleware.cs`、`DynamicToolSearchMiddleware.cs`）；`Tools/AiToolCatalog.cs`、`AiToolDescriptors.cs`、`Tools/Sources/RetrievalToolSource.cs`、`GraphToolSource.cs`；`Retrieval/DecisionJudge.cs`、`AiClaimFilter.cs` |
| 契约/配置 | `backend/framework/MudAdmin.Api.Contracts/Ai/AiAgentContracts.cs`、`AiOrchestrationContracts.cs`、`AiOrchestrationPorts.cs`、`AiEvalContracts.cs`、`IKnowledgeStructureReader.cs`、`AiKnowledgeRetrievalContracts.cs`；`MudAdmin.SharedKernel/Options/AiOptions.cs`；`backend/config.manifest.json`；`MudAdmin.Hosting/Configuration/Consistency/Rules/AiKnowledgeRetrievalConfigRules.cs` |
| 知识库模块 | `backend/modules/AIKnowledge/Core/Domain/AiKnowledge*.cs`；`Application/Compile/AiKnowledgeCompileExecutor.cs`、`AiKnowledgeCompileDigest.cs`、`StructureTreeBuilder.cs`、`WikiSummarizer.cs`、`AiKnowledgeGraphExtractor.cs`；`Persistence/Compile/AiKnowledgeCompileStore.cs`、`AiKnowledgeCompileEntityMappings.cs`；`Application/Retrieval/Navigation/AiKnowledgeGrepReader.cs`、`KnowledgeStructureReader.cs`、`KnowledgeGraphReader.cs`；`Application/Ports/IAiKnowledgeCompileStore.cs` |
| 编排模块 | `backend/modules/AiOrchestration/Core/Compile/AiWorkflowCompiler.cs`、`AiCompiledWorkflow.cs`；`Runtime/AiWorkflowRunner.cs`、`AiWorkflowRunner.Macros.cs`、`AiOrchestrationRunner.cs`、`AiEventRecordingPorts.cs`、`AiReplayService.cs`、`AiReplayStateBuilder.cs`、`AiReplayContracts.cs`、`AiEvalService.cs`、`AiEvalModels.cs`；`Domain/SysAiWorkflowRun.cs`、`SysAiWorkflowCheckpoint.cs`、`SysAiExecutionEvent.cs`；`Application/Ports/IAiWorkflowRunStore.cs`、`IAiWorkflowCheckpointStore.cs`；`Api/Controllers/AiOrchestrationController.cs`、`AiEvalController.cs`；`MudAdmin.AI/Orchestration/AiEvalExecutionAdapter.cs` |
| 前端/门禁 | `frontend/AGENTS.md`、`frontend/packages/contracts`、`frontend/packages/ai`、`frontend/admin` 知识库编译设置/评测回放页；`backend/tools/gate.ps1`、`contract-gate.ps1` |
| 规范/门禁 | `AGENTS.md`、`backend/AGENTS.md`、`backend/tests/MudAdmin.ArchTests/*`、`docs/需求说明-05-AI.md`、`docs/需求说明-06-AI知识库.md` |

---

*文档结束。评审通过后按 §6 工作包顺序实施；任何实现偏差须回写本节与正文，保持“代码事实优先于文档”的仓库约定。*
