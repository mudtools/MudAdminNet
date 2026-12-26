# PRD-35 · AI 智能体与 RAG 高阶能力增强方案

> 定位：承 `PRD-33`（Agentic 检索）、`PRD-34`（声明式编排 + 检查点 + 事件溯源/回放/评测）、`RAG能力完善方案（PRD-RAG-01）` 之后的**下一阶段综合增强**，聚焦前述方案明确"暂缓 / 另行规划 / 未覆盖"的**范式级空白**——知识编译与导航式检索、知识图谱/本体、可组合 Agent 中间件、动态工具检索、Push 式运行。本文档为需求与设计基线，实施以代码与本仓库门禁为准。

| 项 | 内容 |
| --- | --- |
| 文档版本 | v1.1 |
| 状态 | 现行（项目未发布，按"一步到位重构"口径设计，不保留老数据兼容与过渡双轨；v1.1 已并入四视角评审结论与基线勘误，见 §0.6） |
| 适用代码 | `backend/framework/MudAdmin.AI`、`backend/modules/AIKnowledge`、`backend/modules/AiOrchestration`、`backend/framework/MudAdmin.Api.Contracts`、`frontend/packages/{contracts,ai,core}`、三端视图 |
| 参照实现 | RAGFlow `internal/agentic_rag/*`（navigate/graph/ontology/decision/compiled_knowledge）、`internal/harness/core/middlewares/*`、`tool_registry.go`、`agent_loop.go`（Apache-2.0，移植算法见附录 C） |
| 不在本文 | 声明式 DAG 编排与检查点（PRD-34 已覆盖）、Agentic 多步检索基础循环与 LoopGuard（PRD-33 已覆盖）、混合检索/分块/索引流水线（RAG-01 已覆盖） |

---

## 0. 结论与边界

### 0.1 承接关系与本文增量（避免重复计功）

| 能力 | 归属 | 本文动作 |
| --- | --- | --- |
| Agentic 多步检索基础循环、`RetrievalToolSource` 四工具、LoopGuard、看门狗、引用一致性、深度档位 | PRD-33（已实施验收） | **复用**，在其上叠加"导航/图谱"工具与"证据治理" |
| 声明式 DAG 编排、节点组件、检查点/HITL、代码沙箱/Web/SQL、内置模板、事件溯源 + 回放 + 回归评测、延迟流式 | PRD-34（已实施 S1~S4） | **复用**，编排节点可直接挂载本文新增检索工具与中间件 |
| 解析格式扩展、分块内核、索引流水线与流水线 v2、检索召回增强（粗排池/三融合）、引用问答、配置可观测 | PRD-RAG-01（已规划/部分实施，需求 06 已反映） | **复用**；本文的"知识编译"作为**独立编译产物通道**，不改动既有召回主管线 |
| **知识编译（Tree / PageIndex / Wiki）+ 导航式检索** | **本文 FR-A / FR-B** | 新增 |
| **知识图谱 / 本体（Entity/Relation/Ontology）** | **本文 FR-D** | 新增（正式立项，替代 RAG-01 附录 C 的 GraphRAG 暂缓令） |
| **检索决策与证据治理（decision judge / evidence registry / claim filter 增强）** | **本文 FR-C** | 新增（`AiClaimFilter` 已有句级过滤，本文补判官与无证据断言提示） |
| **可组合 Agent 中间件（Middleware 洋葱 + ToolContributor）** | **本文 FR-E** | 新增（架构重构） |
| **动态工具检索（toolsearch）** | **本文 FR-F** | 新增 |
| **Push 式 Agent 运行（preempt/stop/turn 生命周期）** | **本文 FR-G** | 新增 |

> 说明：PRD-33 §14 曾把"PRD-35 = 事件溯源+Replay+评测""PRD-36 = 知识编译+导航检索"列为后续路线图。事件溯源已被 PRD-34 FR-F 实际吸收，故本文沿用 **PRD-35** 编号承接"知识编译+导航检索+可组合智能体"，并将原 PRD-36 内容并入本文 FR-A/FR-B/FR-D，不再单列。

### 0.2 审查差距清单（本文只列尚未落地的）

| 编号 | 差距 | 影响 | 现状证据 |
| --- | --- | --- | --- |
| GAP-A | 无**知识编译**：段落切完即入库，无文档结构树、页面索引、章节摘要、实体关系等"结构化编译产物" | 复杂长文档只能靠"块间相似度"召回，多跳/结构化问题召回差；无跨块全局理解 | `modules/AIKnowledge/Core/Domain` 仅有 `AiKnowledgeChunk/Document/...`，无结构/图谱实体 |
| GAP-B | 检索工具仅有 `search_knowledge/read_chunk/list_documents/get_document_outline` 四类，缺**结构导航、图谱遍历、全局正则检索、元数据精检索** | 模型无法"按目录下钻""沿实体关系扩展" | `Tools/Sources/RetrievalToolSource.cs` 注册四工具 |
| GAP-C | 检索决策仅靠阈值+重排，缺**候选相关性判官（LLM-as-judge）与证据登记治理** | 噪声片段进上下文、"检索到但未用/未读"无治理 | `AiClaimFilter.cs` 已有句级概率过滤与阈值回落，但无候选判官、无生成后"无证据断言"提示 |
| GAP-D | 无**知识图谱/本体层**（实体、关系、断言） | 无法支撑 GraphRAG、结构化问答、跨文档关联 | RAG-01 附录 C：GraphRAG 暂缓；无相关表 |
| GAP-E | 横切治理（超时/重试/降级/审批/限流/结果削减/摘要/`AiRetrievalLedger` 同调用护栏）散落在 `GuardedAIFunction`、各 `ToolSource`、`AiTurnPlanner`/`AiHistoryAssembler` 分支内，**非可组合中间件** | 新增横切能力需改多处、易漂移；无法按 Agent 组合中间件 | `Tools/GuardedAIFunction.cs` 内联预算；`Chat/Turns/AiTurnPlanner.cs` 分支编排（全仓无 `IAiTurnMiddleware`） |
| GAP-F | 工具挂载为**静态裁剪**（`MaxToolsPerTurn`），无大工具库按需检索 | 工具集膨胀后要么裁剪丢能力、要么撑爆上下文 | `Tools/AiToolCatalog.cs` 静态预算裁剪 |
| GAP-G | 纯**请求-响应**流式，运行中无法插入用户纠偏（preempt）或分级停止 | 长任务/自动任务发现方向偏了只能整体中断重来 | `Chat/Turns/AiTurnEngine.cs` 单次尝试流式 |

### 0.3 四视角评审结论（摘要）

| 视角 | 结论 |
| --- | --- |
| 产品经理 | GAP 全部属实且互为链路：编译（GAP-A/D）是"更聪明的召回"的地基，导航工具（GAP-B）是其使用面，证据治理（GAP-C）是"答得准"的护栏；中间件（GAP-E）与动态工具（GAP-F）解耦可独立交付、不与 RAG 价值耦合，应拆窗口。建议按 P1（编译+导航+治理）→ P2（图谱/本体 + 中间件 + 动态工具）→ P3（Push 运行）分三期，但**架构一次定型**，不出现过渡双轨。 |
| 系统架构师 | 编译产物是**旁挂只读通道**，不侵入既有召回主管线（`AiKnowledgeRecallOrchestrator`）；导航工具走既有 `IAiToolSource` 插件体系，天然继承授权/护栏/预算；中间件重构必须"先立后破"——新管道承载旧逻辑，旧内联逻辑在同窗口删除，禁止长期双写；Push 运行需新增运行态与会话通道，评估对 SSE 契约与多实例的冲击。 |
| 高级程序员（查重） | ①`AiClaimFilter`、`AiRetrievalLedger`（稳定编号）、`GuardedAIFunction`、`AiContextSummarizer`、`AiToolTurnBudget` 均已存在，本文**只增强不复建**，禁止出现第二套编号/预算/掩码；②`get_document_outline` 工具升级为 `navigate_tree`，不新增平行工具；③中间件的"结果削减/摘要/护栏"必须把现有实现搬迁为中间件，不允许新旧并存；④编译首次落库的 embedding 复用既有 `IEmbeddingClient` 与缓存，不新建向量客户端。 |
| 质量保障 | 编译与导航链路必须可离线自动化（SQLite 内存库 + Fake 编译/检索端口 + 固定语料）；图谱召回的收益由 `AiEvalService` 评测链量化（多跳问题占比、引用准确率增益，见 R3），阈值达标才推荐开启；中间件重构以"行为等价"回归（同输入同输出的工具序列与 citations 快照一致）作为合并前置；Push 运行以"挂起-纠偏-恢复单飞"集成用例验收。 |

### 0.4 与 RAGFlow 借鉴对照

| 本文能力 | RAGFlow 参照 | 借鉴点 | 本项目不照搬之处 |
| --- | --- | --- | --- |
| FR-A 知识编译 | `agentic_rag/compiled_knowledge.go`、`compiled_serve.go`、`ontology_run.go`（编译产物预计算与按需服务） | "索引期把结构/摘要/关系编译成可寻址产物，检索期低成本导航"的理念 | 不引入其 dataframe/存算形态；产物落关系库 + 复用既有向量存储，按本项目 digest 语义 |
| FR-B 导航工具 | `agentic_rag/tool_navigate_tree.go`、`tool_navigate_structure.go`、`tool_graph_explore.go`、`tool_grep_chunks.go`、`tool_search_metadata.go`、`nav_tool_enablement.go` | 工具化导航、"按数据集可用性裁剪工具""导航不到才降级" | 工具键、授权、预算接入本项目 `IAiToolSource`/`GuardedAIFunction`，不进 `/mcp` |
| FR-C 证据治理 | `agentic_rag/decision_judge.go`、`decision_breaker.go`、`evidence_registry.go`、`citations.go` | LLM 判官对候选打分/过滤、熔断降级、证据稳定登记与引用一致 | 熔断复用既有降级/熔断口径；判官结果不外泄原文 |
| FR-D 图谱/本体 | `agentic_rag/ontology_service.go`、`tool_traverse_ontology.go`、`tool_search_ontology.go`、`kg_service.go` | 实体/关系/断言 + 本体遍历 + 图探索工具 | 不建重型图数据库；2 跳邻接表落关系库，超限走关键词兜底 |
| FR-E 中间件 | `harness/core/middlewares/*`（subagent/summarization/reduction/skill/plantask/telemetry）、`contracts.go` 5 钩子、`tool_contributor.go` | 洋葱钩子 + 中间件贡献工具（ToolContributor）自动装配 | 不引入其 AsyncIterator/泛型 Agent；钩子适配本项目 `AiTurnAttemptScope` |
| FR-F 动态工具检索 | `middlewares/dynamictool/toolsearch` | 大工具库"元工具检索后再挂载" | 仅当工具数超阈值启用，权限/授权语义不变 |
| FR-G Push 运行 | `harness/core/agent_loop.go`（preempt/stopController/turn 生命周期） | 运行中可 preempt 纠偏、分级停止 | 复用本项目 SSE 通道与运行态表，不引入其 bridgeStore/checkpoint 语义 |

### 0.5 关键架构决策与"一步到位"口径

1. **能力端口一律落 `MudAdmin.Api.Contracts`**，实现落 `MudAdmin.AI` / AIKnowledge 适配器 / `Persistence.FreeSql`，模块（`AIKnowledge`、`AiOrchestration`）只依赖 Contracts，禁止引用 `MudAdmin.AI` 或 `MudAdmin.Application`（`InfrastructureBoundaryTests`）。
2. **知识编译为旁挂只读通道**：编译产物独立成表，检索期作为"导航/图谱通道"与既有混合召回**并列**，不改 `AiKnowledgeRecallOrchestrator` 的向量/关键词主流程；两条通道的引用绑定统一走既有 `AiCitationBinder`（单一编号事实）。
3. **中间件先立后破**：新建 `IAiTurnMiddleware` 管道承载横切逻辑，同窗口把 `GuardedAIFunction`/`AiContextSummarizer`/结果削减/审批/预算 的现有实现迁为中间件并从旧路径删除，禁止新旧并存。
4. **图谱/本体按库灰度默认关闭**：`Ai:Rag:Compile:GraphEnabled`、`Ai:Rag:Compile:OntologyEnabled` 默认 `false`，按知识库开启；架构与实现一次到位，运行期按库开关，不做双轨代码。
5. **GraphRAG 暂缓令废止**：RAG-01 附录 C 的暂缓由本文 FR-D 正式立项替代；收益门槛（见 FR-D.7）仍保留为"入库主干前必须量化达标"的独立闸门，而非代码双轨。
6. **MAF 围栏不变**：`ChatClientAgent`/`AgentSession` 仍只在 `MudAdmin.AI` 的适配器内；中间件、导航工具只消费归一化事件与端口。
7. **配置集中**：所有新旋钮进 `AiRagOptions`/新 `AiCompileOptions`/`AiMiddlewareOptions` 并登记 `backend/config.manifest.json`；出站一律经 `OutboundPolicyGuard`（禁止新建出站策略节）。

### 0.6 四视角评审结论与基线勘误（v1.1 并入）

**问题真实性核验（对照当前代码逐项取证）**：§0.2 的 GAP-A ~ GAP-G 全部属实——`AIKnowledge/Core/Domain` 仅有 `AiKnowledgeChunk/Document/VectorTarget/...`，无任何结构树/页索引/Wiki/实体/关系/断言/编译状态实体；`RetrievalToolSource` 仅注册 `search_knowledge/read_chunk/list_documents/get_document_outline` 四工具；`AiClaimFilter` 已实现句级概率过滤与阈值回落，但确无候选判官与"无证据断言提示"；全仓无 `IAiTurnMiddleware`/`IToolContributor`，横切逻辑内联在 `GuardedAIFunction`/`AiToolCatalog`/`AiHistoryAssembler`；工具裁剪为 `MaxToolsPerTurn`（默认 20）静态截断；`AiTurnEngine` 为单次尝试流式，无 preempt/turn 生命周期。评审同时修正了下列与代码不符的表述：

| 编号 | 原文表述 | 代码事实 | 修订结论 |
| --- | --- | --- | --- |
| R1 | "现有 `outline` 工具升级为 `navigate_tree`" | 实际工具名为 `get_document_outline`（委托入参仅 `documentId`），非 `outline` | 全文改为 `get_document_outline` → `navigate_tree` 一步到位改名并扩展 `{knowledgeId?, documentId?, path?, depth<=3}`；同步改 `AiToolCatalog` 常量、`AiToolDescriptors`、契约基线与前端引用 |
| R2 | "`LoopGuard`（`TryBeginSameCall`）" | 无 `LoopGuard` 类型；重复调用防护由 `AiRetrievalLedger.TryBeginSameCall(callKey, max)` 实现 | 术语统一为"`AiRetrievalLedger` 同调用护栏"；迁移中间件时复用该实现，不新建第二套去重 |
| R3 | FR-D.7 / 验收 5、9 引用 `tools/RagEval` | `backend/tools/RagEval` 不存在；现有评测链为 `modules/AiOrchestration/Core/Runtime/AiEvalService`（含 LLM-as-judge 解析、阈值校验、评测集/用例/运行存储与回放 diff） | 收益量化载体改为"复用 `AiEvalService` 评测链新增图谱收益用例（多跳占比、引用准确率、答案质量）"，不新建 RagEval 工具；FR-D.7 的闸门语义不变 |
| R4 | 中间件端口落 `MudAdmin.Api.Contracts` | `AiTurnAttemptScope` 是 `MudAdmin.AI` 的 `internal sealed` 类，Contracts 无法承载其签名 | 中间件体系（`IAiTurnMiddleware`/`IToolContributor`/管道/预置实现）整体落 `MudAdmin.AI`（适配器内部），Contracts 只保留跨模块消费的最小端口：`IAiKnowledgeCompiler`、`IKnowledgeStructureReader`、`IKnowledgeGraphReader`、`IDecisionJudge`、`IAiPushTurnController`；`AiOrchestration` 的 Agent 节点经既有 `IAiChatClient`/编排端口无感复用，边界测试不受影响 |
| R5 | FR-H.2 `Scene ∈ compile/retrieval/graph` | `AiUsageScenes` 现值仅 `chat/index/retrieval/claim_review/memory`，无 `compile`/`graph` | 实施时扩展枚举（新增 `Compile="compile"`、`Graph="graph"`），并按字典/契约对账门禁同步 |
| R6 | §8 `sys_ai_push_turn`"或扩展运行态表，二选一由 S 阶段裁决" | 运行态现仅有 `sys_ai_agent_run`（Pending/Running/.../Interrupted=lease_lost + 租约字段） | S5 裁决为**独立表 `sys_ai_push_turn`**：自动运行任务与交互会话 turn 语义不同，复用会污染 `sys_ai_agent_run` 状态机；租约机制（CAS 领取/续租/过期回收）复用既有实现模式 |

**产品经理视角**：GAP 互为链路成立（编译是召回地基、导航是使用面、证据治理是准确性护栏）；P1（编译+导航+治理）→ P2（图谱+中间件+动态工具）→ P3（Push）分期合理，且中间件（S4）无前置、可与 S3 并行窗口交付；维持"架构一次定型、分期仅作独立回滚点"。补充分期口径：S1/S2 为同一价值闭环（编译→可见→可用），必须连续交付；S3 收益未达闸门则整库保持关闭、代码保留。

**系统架构师视角**：编译产物旁挂只读通道成立（`AiKnowledgeRecallOrchestrator` 不动，编译读取经新 `IKnowledgeStructureReader` 端口）；导航工具走 `IAiToolSource` 插件体系天然继承授权/预算/脱敏；中间件"先立后破"补充约束——`GuardedAIFunction`/`AiToolCatalog` 的**授权过滤与同调用护栏必须在重构后保持调用序等价**（授权过滤先于数量预算），行为等价回归以"同一会话两次执行的工具序列+引用序列快照一致"为准入；Push 运行沿用 SSE phase 帧（`preempt_applied`/`stopped`）与 `Authorization` 头约定，不新增长连接协议。

**高级程序员视角（查重结论）**：`AiRetrievalLedger`（稳定编号、同片段复用）、`AiToolTurnBudget`/`GuardedAIFunction`（预算/超时/截断）、`AiContextSummarizer`、`AiClaimFilter`、`IAiCitationBinder` 均已存在且为单一实现，本文只增强不复建；`get_document_outline` → `navigate_tree` 为升级而非平行新增；编译 embedding 复用 `IEmbeddingClient` 与既有向量存储抽象（不新建客户端）；Wiki 摘要复用既有模型目录与配额归因，仅 Scene 扩展。禁止出现的第二套实现：编号分配、轮级预算、结果掩码、摘要触发、出站白名单。

**质量保障视角（可落地测试方案细化）**：编译与导航链路具备离线自动化条件——`tests/MudAdmin.Modules.AiKnowledge.Tests` 已有 SQLite 模板库（`TestSqliteDatabase`/`SqliteSchemaTemplate`）与内存库模式，编译幂等/digest 复用/重编用其覆盖；工具与引用一致性用 `MudAdmin.UnitTests` 的 `Category=Component` 离线集成；判官熔断/降级用 Fake 模型端口注入；中间件等价回归做法具象化为"同一 `AiTurnRequest` 分别执行旧路径（重构前提交）与新路径，断言工具调用序列与终帧 citations 快照一致"，以黄金报文方式固化；Push 运行以"挂起-纠偏-恢复单飞"集成用例验收（含 CAS 并发与租约过期回收）；图谱收益按 R3 载体执行，未达标保持默认关闭。所有新增端点须过 `contract-gate.ps1 -UpdateBaseline` 并人工审 diff。

---

## 1. 背景与目标

### 1.1 为什么现在做

- PRD-33 已把"检索"工具化（模型可多步检索），PRD-34 已把"编排/回放/评测"补齐，RAG-01 已把"解析/分块/召回"增强。但检索的"认知粒度"仍停留在**文本块相似度**：模型拿到的是若干零散 chunk，缺"文档目录—章节—页面—实体关系"的**结构化地图**，多跳、汇总、跨文档关联类问题仍答不准。RAGFlow 的核心优势恰在此——**索引期编译结构、检索期导航**。
- 项目未发布，处于架构定型最后窗口。将"知识编译 + 导航检索 + 图谱/本体 + 可组合中间件 + 动态工具 + Push 运行"一次定型，避免后续被动加装。
- 本文延续本项目"治理领先"的立场：新增能力全部纳入既有四动作位（查/读/编译/运维）、配额用量、授权、脱敏、审计、多端一致，零新增表级权限模型。

### 1.2 现有能力底座（代码核查，本文复用）

| 能力 | 现状落点 | 本文复用方式 |
| --- | --- | --- |
| 索引流水线 | `AIKnowledge/Core/Application/Indexing/Stages/*`（Preparer/ChunkBuilder/Embedding/Enrichment/VectorPublisher/ProgressReporter） | 在 `IndexEnrichmentPipeline`/完成阶段**追加编译阶段**（编译失败不阻断索引完成，记降级） |
| 分块 | `Chunking/*`（ParentChild/Hierarchical/Semantic/Recursive/Table/Qa/Presentation + `RegionSemanticApplier`） | 编译产物以 `chunk_id` 关联分块，不重建分块 |
| 检索主管线 | `Retrieval/Stages/AiKnowledgeRecallOrchestrator` + `AiKnowledgeFusionProcessor` + `AiKnowledgeKnnRefiner` + `AiKnowledgePostRetrievalPipeline` + `RetrievalCitationAssembler` | 导航/图谱作为**独立工具**调用，不改编排主管线 |
| 向量存储 | `Persistence/VectorStores/*`（BuiltIn/PgVector/Qdrant，`AiVectorStoreResolver`） | 编译产物的 embedding 复用 `IEmbeddingClient` 与既有存储抽象 |
| 元数据 | `Domain/AiKnowledgeMetadataSchema` | `search_metadata` 工具复用其 schema 过滤 |
| 检索工具 | `MudAdmin.AI/Tools/Sources/RetrievalToolSource.cs`（`search_knowledge/read_chunk/list_documents/get_document_outline` 四工具 + `AiAgenticBudget`） | 升级 `get_document_outline` 为 `navigate_tree`；新增图谱/正则/元数据工具 |
| 证据/引用 | `MudAdmin.AI/Retrieval/AiClaimFilter.cs`、`AiRetrievalLedger`（`AiTurnModels`）、`AiCitationBinder`（AIKnowledge） | 增强判官与登记；编号绑定仍单一事实 |
| 护栏/预算 | `MudAdmin.AI/Tools/GuardedAIFunction.cs`、`AiToolTurnBudget.cs`、`AiRetrievalLedger.TryBeginSameCall`（同调用护栏） | 迁为"工具护栏中间件"，行为等价 |
| 工具目录 | `MudAdmin.AI/Tools/AiToolCatalog.cs`、`IAiToolSource.cs`（15 个来源） | 动态工具检索在目录层增强 |

### 1.3 差距清单（本方案补齐）

见 §0.2 的 GAP-A ~ GAP-G；FR-A ~ FR-H 逐条对应。

---

## 2. 目标与非目标

### 2.1 目标

1. **知识编译（结构化地图）**：索引完成时把文档编译为**结构树（Tree）/页面索引（PageIndex）/章节摘要（Wiki）**，可选编译**实体关系（Graph）与本体断言（Ontology）**，全部落可寻址产物表，随内容 digest 复用。
2. **导航式 Agentic 检索**：在 PRD-33 基础上扩展检索工具集（`navigate_tree`/`graph_explore`/`traverse_ontology`/`grep_chunks`/`search_metadata`），模型可"按目录下钻、沿关系扩展、全局定位、按元数据精筛"，并与既有 `search/read` 协同；工具有可用性感知（无编译产物则优雅降级）。
3. **证据治理**：引入候选**相关性判官**（LLM-as-judge，可配降级/熔断）与**证据登记/引用一致性**增强，保证"看到=命中=引用"三方一致；生成后句级 `claim_filter` 增强为"无证据断言提示"。
4. **知识图谱/本体**：实体、关系、断言三层模型 + 2 跳图探索/本体遍历工具，支撑多跳与结构化问答；默认关闭、按库灰度。
5. **可组合 Agent 中间件**：确立 `IAiTurnMiddleware`（BeforeAgent/BeforeModel/AfterModel/AfterAgent/WrapModel/ToolInvoke 六钩子）与 `IToolContributor`，把现有横切能力迁为预置中间件（Summarization/Reduction/ToolGuard/Approval/Telemetry/Skill/SubAgent/DynamicToolSearch），支持按 Agent 组合；行为等价、单一事实。
6. **动态工具检索**：工具数超阈值时启用 `search_tools` 元工具，按需检索并挂载工具，避免静态裁剪丢能力。
7. **Push 式运行**：为长时间/自动运行提供 turn 生命周期与运行中 preempt/分级 stop，支持"边跑边纠偏"。
8. **零倒退**：治理/安全/三端/门禁/MAF 围栏/出站唯一执行点全部保持；写动作仍"提案+确认"；工具默认拒绝 + 数据范围裁剪。

### 2.2 非目标（本期不做）

- 不引入图数据库（Neo4j 等）或 eino/第三方图引擎；图谱用关系库邻接表 + 关键词/向量兜底。
- 不自研通用 Pregel/图执行引擎（DAG 编排已在 PRD-34）。
- 不做纯自然语言自动生成编排图（AI 画图）。
- 不开放脚本级编译插件 / 任意表达式求值；编译算法内置、可配参数。
- 不做模板市场 / 协同编辑 / 公开分享。
- 不把编译/图谱工具暴露到 `/mcp`；不开放给未授权角色。
- 不改 `Agentic` 基础多步循环与深度档位的既有口径（PRD-33），只在其上扩展工具与治理。

---

## 3. 名词与术语

| 术语 | 含义 |
| --- | --- |
| 知识编译（Compile） | 索引期基于文档内容预计算结构化产物的过程（Tree/PageIndex/Wiki/Graph/Ontology） |
| 结构树（StructureTree） | 文档的"目录—章节—小节—段落"层级结构，节点可引用 chunk 集合 |
| 页面索引（PageIndex） | 按页/幻灯片/工作表组织的标题+摘要+锚点，面向长文档与演示稿 |
| Wiki 摘要 | 文档/章节级的机器摘要与关键词，供导航与概览 |
| 实体（Entity）/关系（Relation） | 从文本抽取的规范化实体与实体间有向关系，构成知识图谱 |
| 本体断言（Ontology Assertion） | 结构化三元组（主语-谓词-宾语）+ 证据来源，区别于自由关系 |
| 导航检索 | 通过操作结构/图谱（而非仅相似度）定位内容的多步检索方式 |
| 证据判官（Decision Judge） | 对候选片段做相关性打分/过滤的模型，可熔断降级 |
| 证据登记（Evidence Registry） | 本轮命中片段去重、稳定编号、引用绑定的账本（复用 `AiRetrievalLedger`） |
| 中间件（Middleware） | 在 Agent 轮次的固定钩子点插入的可组合横切逻辑 |
| ToolContributor | 中间件向 Agent 贡献工具的能力（自动装配，免手工 Bind） |
| 动态工具检索 | 工具库超阈值时，经 `search_tools` 元工具按需检索并挂载工具 |
| Push 运行 | 运行中可被外部事件（preempt/stop）干预的执行模式 |

---

## 4. 用户角色与场景

| 角色 | 场景 | 关键诉求 |
| --- | --- | --- |
| 终端/业务用户 | 就长文档、规程、报告提问（多跳、汇总、跨文档） | 答得全、有出处、不编造 |
| 知识库管理员 | 建库、看编译健康、按库开启图谱/本体 | 编译状态可见、失败可重试、收益可见 |
| 智能体配置者 | 给智能体选检索工具集、深度、证据治理策略 | 组合灵活、发布前可体检 |
| AI 管理员 | 管中间件/动态工具/判官模型、Push 运行开关 | 可控、可审计、可灰度 |
| 运维/QA | 看导航检索轨迹、图谱命中、判官降级率、回归评测 | 可观测、可量化、可回放（PRD-34） |
| 安全/合规 | 授权、脱敏、写动作确认、图谱证据溯源 | 默认最小权限、可追溯 |

---

## 5. 能力域总览与分期

| 期 | 能力域 | FR | 价值 | 交付独立可验证 |
| --- | --- | --- | --- | --- |
| **P1** | 知识编译（Tree/PageIndex/Wiki）+ 导航检索工具 + 证据治理 | FR-A、FR-B、FR-C | 高（直接提升召回与准确性） | 是（RAG 侧闭环） |
| **P2** | 知识图谱/本体（Entity/Relation/Ontology）+ 图探索工具；可组合中间件；动态工具检索 | FR-D、FR-E、FR-F | 高（多跳/结构化 + 架构扩展性） | 是（图谱 / 中间件可各自独立） |
| **P3** | Push 式运行（turn 生命周期 / preempt / stop） | FR-G | 中（长任务纠偏） | 是（运行态闭环） |
| 贯穿 | 可观测/用量/权限/三端/门禁 | FR-H | — | 每期随附 |

> "一步到位"= 每期架构一次定型、下线旧路径，不保留过渡双轨；分期仅表示交付顺序与可独立回滚点。

---

## 6. 功能需求（EARS）

### FR-A 知识编译流水线

| 编号 | 需求 |
| --- | --- |
| FR-A.1 | 系统应在知识库文档**索引完成阶段**异步触发编译（`IndexCompileStage`），按库配置编译 `Tree`/`PageIndex`/`Wiki`（默认开启）；`Graph`/`Ontology` 默认关闭、按库开启。编译失败**不阻断"索引完成"**，记降级状态与原因，可单独重编。 |
| FR-A.2 | 系统应产出**结构树**：从标题层级（复用 `RegionSemanticApplier`/版面标题与 Markdown 标题）构建 `structure_node`（root→section→subsection→paragraph），节点含 `title/level/order_no/path/page_no?/chunk_refs[]/summary`；一棵树归属一个 `(knowledge_id, document_id)`；节点可空（无标题文档退化为单层）。 |
| FR-A.3 | 系统应产出**页面索引**：按 PDF 页 / PPTX 幻灯片 / Excel 工作表 / 段落窗口生成 `page_index` 行（`page_no/title/summary/anchor_chunk_ids[]`），面向长文档快速定位。 |
| FR-A.4 | 系统应产出 **Wiki 摘要**：文档级与章节级摘要 + 关键词（`wiki` 行：`scope(document/section)/ref_id/title/summary/keywords/embedding?`），供概览与导航提示；摘要生成复用既有 LLM 模型与降级/配额归因（`Scene=compile`）。 |
| FR-A.5 | 系统应保证编译的**幂等与 digest 复用**：编译输入 digest = 内容 SHA256 + 编译版本 + 模型规格 + 参数；同 digest 命中则复用产物，否则重建；文档重索引/内容变更时旧产物失效重建（不做双轨读取）。 |
| FR-A.6 | 系统应提供**编译健康与重编**：文档/库级编译状态（Pending/Compiling/Ready/Failed/Skipped）独立于索引状态展示；失败可单文档/整库重编；编译耗时、产物计数、降级原因入可观测。 |
| FR-A.7 | 系统应对编译提供**治理**：编译产物为只读派生物，不参与原文召回主管线的替换；写入复用 `TimeProvider`、`[LoggerMessage]`、`JsonDefaults.Web`；退出码/错误分类固定（`compile_disabled/model_unavailable/parse_empty/budget_exhausted/failed`）。 |

### FR-B 导航式 Agentic 检索工具集

| 编号 | 需求 |
| --- | --- |
| FR-B.1 | 系统应把现有 `get_document_outline` 工具**升级为 `navigate_tree`**（一步到位改名，不新增平行工具）：入参 `{knowledgeId?, documentId?, path?, depth<=3}`，返回结构树切片（标题/层级/摘要/可下钻 chunk 引用与 `nextPath`），支持"逐层下钻"；未发布无兼容负担，旧工具名直接下线。 |
| FR-B.2 | 系统应新增 `graph_explore`：入参 `{knowledgeId, entity?, relationType?, depth<=2}`，从实体出发做 2 跳邻接遍历，返回关联实体/关系/证据 chunk 引用（超跳/超量收敛并提示）。 |
| FR-B.3 | 系统应新增 `traverse_ontology`：入参 `{knowledgeId, subject, predicate?, object?}`，查询本体断言并返回匹配三元组 + 证据来源。 |
| FR-B.4 | 系统应新增 `grep_chunks`：入参 `{knowledgeId, pattern, scope?, isRegex?}`，在可见范围内做**正则/关键词全库定位**（复用关键词通道 + 正则扫描），返回命中片段与位置；正则长度/复杂度有护栏，防灾难性回溯。 |
| FR-B.5 | 系统应新增 `search_metadata`：入参 `{knowledgeId, filters}`，按 `AiKnowledgeMetadataSchema` 结构化过滤（枚举/数值/日期/文本），返回匹配文档/片段，作为精筛入口。 |
| FR-B.6 | 系统应保证导航工具的**可用性感知与优雅降级**：无编译产物时 `navigate_tree/graph_explore/traverse_ontology` 返回 `not_compiled` 提示并自动回退 `search`；某库无图谱时 `graph_explore` 明确不可用（参照 RAGFlow `nav_tool_enablement` 的"数据集级缺失才标不可用"口径）。 |
| FR-B.7 | 系统应让全部导航工具走**插件化工具源**（`IAiToolSource`，新增 `GraphToolSource` 归类图/本体/结构工具）与既有 `GuardedAIFunction`/工具预算/授权/脱敏；`RequiresGrant=true`、默认不授予、不进 `/mcp`；工具键稳定（`retrieval:navigate_tree` 等）。 |
| FR-B.8 | 系统应让导航工具结果统一经**不可信内容边界包裹**与脱敏、截断，携带稳定 `[ID:n]` 供引用绑定；越权/不可见片段一律剔除，不泄露存在性。 |

### FR-C 检索决策与证据治理

| 编号 | 需求 |
| --- | --- |
| FR-C.1 | 系统应提供**候选相关性判官**（`IDecisionJudge`）：对召回候选片段按问题意图做相关性打分（0~1）与过滤，阈值可配；判官模型可配、支持降级与**熔断**（连续失败快速跳过，不影响主链路），判官失败时按"全部保留"降级并记警告。 |
| FR-C.2 | 系统应增强**证据登记**（复用 `AiRetrievalLedger`）：本轮所有工具（含导航/图谱）命中片段去重合并、分配稳定 `[ID:n]`，多轮同片段不重复编号；未读/hint 治理沿用 PRD-33 看门狗。 |
| FR-C.3 | 系统应保证**引用三方一致**：模型看到的片段集合 ⇔ 证据登记 ⇔ 终帧 `citations`（`[k] ⇔ citations[k-1]`），越界剔除；导航/图谱工具产生的片段与 `search/read` 同等纳入绑定。 |
| FR-C.4 | 系统应增强 `claim_filter`：生成后对答案做"无证据断言"检测（回答中无对应证据支撑的陈述给出提示或降权），默认 Warning 级提示，可配强校验；不篡改原文语义、不产生二次模型幻觉。 |
| FR-C.5 | 系统应对判官与 claim_filter 计入**用量归因**（`Scene=retrieval`/`chat`），不占对话配额（与 PRD-33/RAG-01 非对话链路口径一致）；判官熔断/降级入可观测指标。 |

### FR-D 知识图谱 / 本体

| 编号 | 需求 |
| --- | --- |
| FR-D.1 | 系统应在编译期（按库开启 `GraphEnabled`）从分块抽取**实体**与**关系**：实体含 `name/type/normalized/aliases/description/embedding?`；关系含 `source/target/relation_type/weight/evidence_chunk_ids[]`；按 `(knowledge_id, normalized_name, type)` 去重合并。 |
| FR-D.2 | 系统应在编译期（按库开启 `OntologyEnabled`）抽取**本体断言**三元组（`subject-predicate-object` + 证据 chunk），用于结构化问答与强约束遍历；断言可选映射到实体关系。 |
| FR-D.3 | 系统应把图谱落关系库**邻接表**（`entity`/`relation`/`ontology_assertion`），检索期 2 跳邻接扩展用 SQL 递归/多查询实现；**不建重型图数据库**；超 2 跳或超节点数收敛并提示"可缩小范围"。 |
| FR-D.4 | 系统应保证图谱抽取的**幂等与 digest 复用**、按库灰度、失败降级：抽取失败不阻断索引，标 `graph_skipped` 仅保留文本检索；`GraphEnabled=false` 时相关表不写、工具不可见。 |
| FR-D.5 | 系统应让 `graph_explore`/`traverse_ontology` 结果严格受**可见性与数据范围**约束（仅返回当前用户可读文档的证据片段），越权证据剔除。 |
| FR-D.6 | 系统应提供图谱**运维最小面**：实体/关系计数、抽取失败率、按库开关；不提供面向终端的图谱编辑器（避免范围蔓延）。 |
| FR-D.7 | 系统应在**入库主干前**复用 `modules/AiOrchestration` 的 `AiEvalService` 评测链（评测集/用例/LLM-as-judge/阈值校验，见 R3）新增图谱收益用例，量化多跳问题占比、引用准确率、答案质量增益，达阈值方可默认推荐开启；未达标则保持默认关闭（保留能力、不默认启用），此为本方案对 RAG-01 附录 C 暂缓令的替代性闸门。 |

### FR-E 可组合 Agent 中间件

| 编号 | 需求 |
| --- | --- |
| FR-E.1 | 系统应定义 `IAiTurnMiddleware`，固定六钩子：`BeforeAgent`（改指令/工具/直返表）、`BeforeModelRewrite`、`AfterModelRewrite`、`AfterAgent`、`WrapModel`（装饰模型调用）、`ToolInvoke`（工具调用洋葱：超时/重试/降级/审批/限流/结果削减）。钩子输入输出为既有 `AiTurnAttemptScope`/消息/事件归一化结构。 |
| FR-E.2 | 系统应定义 `IToolContributor`：中间件可贡献工具（`ContributeTools`/`ContributeToolInfos`/`ContributeReturnDirectly`），Agent 构建时自动合并入工具集与 `AiToolCatalog`，免手工 Bind。 |
| FR-E.3 | 系统应把现有横切能力**搬迁为预置中间件**并从旧路径删除（同窗口，禁止双写）：`SummarizationMiddleware`（源头 `AiContextSummarizer`/`AiHistoryAssembler.BuildSummaryAsync`）、`ReductionMiddleware`（单条/累计结果削减，源头 `GuardedAIFunction.Clamp` + `AiToolTurnBudget`）、`ToolGuardMiddleware`（超时/重试/降级/同调用护栏，源头 `GuardedAIFunction` + `AiRetrievalLedger.TryBeginSameCall`）、`ApprovalMiddleware`（写动作提案，源头 `AiToolTurnScope.Proposals`）、`TelemetryMiddleware`（用量/指标）、`SkillMiddleware`（技能注入）、`SubAgentMiddleware`（子智能体即工具）、`DynamicToolSearchMiddleware`（见 FR-F）。中间件整体落 `MudAdmin.AI`（适配器内部，见 R4），`AiTurnAttemptScope` 保持 internal。 |
| FR-E.4 | 系统应保证中间件**行为等价**：搬迁以"同输入同输出"回归为合并前置；中间件顺序确定（默认：Guard→审批→Skill→SubAgent→DynamicTool→Telemetry→Model 装饰），顺序可配但默认收敛。 |
| FR-E.5 | 系统应把中间件接入**单一编排点**（`AiTurnPlanner`/`AiTurnEngine` 的准备-尝试流程与 PRD-34 的 Agent 节点适配器），config 模式与 graph 的 Agent 节点共用同一中间件管道；禁止在控制器/工具源内散落横切逻辑。 |
| FR-E.6 | 系统应保证中间件**不得持有 Scoped 可变轮级字段**（沿用既有约束：轮级状态放 `AiTurnAttemptScope`，每尝试新建）；MAF 类型仅在 `WrapModel` 的适配器实现内出现。 |

### FR-F 动态工具检索

| 编号 | 需求 |
| --- | --- |
| FR-F.1 | 系统应提供 `search_tools(query)` 元工具：当某 Agent 可用工具数 > 阈值（`Ai:Tools:DynamicSearchThreshold`，默认 40）时启用；模型经 `search_tools` 检索工具描述，命中后由 `DynamicToolSearchMiddleware` 动态挂载对应工具进入本轮可调用集。 |
| FR-F.2 | 系统应保证动态挂载**不绕过授权**：仅能在"模型能力 ∩ 快照声明 ∩ 用户授权 ∩ 预算"裁剪后的候选集中检索与挂载；`search_tools` 自身 `RequiresGrant=false`（元工具，无副作用）但受工具预算约束。 |
| FR-F.3 | 系统应在工具数 ≤ 阈值时**不启用**动态检索（直接全量挂载），避免过度工程；启用/关闭由配置与 Agent 组合共同决定。 |
| FR-F.4 | 系统应记录动态挂载事件（检索命中的工具、挂载次数）入可观测，便于评估工具库组织质量。 |

### FR-G Push 式 Agent 运行

| 编号 | 需求 |
| --- | --- |
| FR-G.1 | 系统应为长时间/自动运行引入 **turn 生命周期**：`idle → planning → active → idle`；运行态落 `sys_ai_push_turn`（或扩展运行态表），记录当前 turn、状态、preempt/stop 信号。 |
| FR-G.2 | 系统应支持**运行中 preempt（纠偏）**：用户可在 Agent 推进过程中提交一条纠偏消息，系统在安全边界（当前模型调用/工具调用完成后）注入并以新指令续跑，历史保留；preempt 有超时与降级（超时则忽略并提示）。 |
| FR-G.3 | 系统应支持**分级 stop**：`graceful`（当前步骤完成后停并保留部分产物）、`immediate`（尽快中断在途调用），复用既有取消语义与配额部分结算口径。 |
| FR-G.4 | 系统应保证 Push 运行的**单飞与幂等**：同一 turn 的 preempt/stop 并发只生效一次（CAS）；进程重启后按运行态归位（沿用 PRD-34 `AiAgentRuntime` 租约机制）。 |
| FR-G.5 | 系统应让 Push 运行**复用既有 SSE 通道**：新增 `phase=preempt_applied/stopped` 帧；preempt 输入经既有对话端点或新增 `POST /ai/orchestration/runs/{runId}/preempt`（权限同对话）；不新增独立长连接协议。 |
| FR-G.6 | 系统应对 Push 运行保持**治理一致**：配额、脱敏、写动作提案、审计口径不变；默认仅对具备"长任务"能力的 Agent / 自动运行启用，交互短问答仍走请求-响应。 |

### FR-H 可观测 / 用量 / 权限 / 三端（贯穿）

| 编号 | 需求 |
| --- | --- |
| FR-H.1 | 系统应新增指标（`TelemetryNames.PlatformMeter` 登记）：`ai.rag.compile.duration`/`ai.rag.compile.result`、`ai.rag.navigate.call`（tool/result）、`ai.rag.graph.explore`、`ai.retrieval.judge`（result=kept/dropped/degraded）、`ai.agent.middleware.hook`、`ai.tool.dynamic.mount`、`ai.push.preempt`/`ai.push.stop`；维度取闭合集合，不带高基数。 |
| FR-H.2 | 系统应对编译/图谱/判官等非对话模型调用写 `sys_ai_usage`（`Scene ∈ compile/retrieval/graph`；现值仅 `chat/index/retrieval/claim_review/memory`，需扩展 `AiUsageScenes.Compile`/`Graph`），不占对话配额；父子轮归因沿用既有字段。 |
| FR-H.3 | 系统应新增最小权限码：知识编译运维复用 `ai:knowledge:document:*` 口径（重编/健康），图谱开关纳入 `ai:knowledge:edit`；不新增面向终端的图谱权限；Push 运行复用 `ai:chat:use`/`ai:agent-run:*`。全部写操作与业务 GET 标 `[OperLog]`。 |
| FR-H.4 | 系统应在**三端**以最小面呈现：管理端知识库工作台新增"编译/图谱健康"Tab（状态、计数、重编、按库开关、收益看板入口）；对话时间线新增导航检索阶段（"正在浏览目录/沿关系扩展/全局检索"）与来源；APP 复用同一 `phase` 帧，不引入 PC 依赖。 |
| FR-H.5 | 系统应保持**契约与门禁**：新增端点落 OpenAPI `resource` 组（`/ai` 前缀）、`R<T>`、权限基线、黄金报文；新配置登记 `config.manifest.json`；前端 `pnpm check:api-drift`/`check:permissions`/i18n/字典门禁绿。 |

---

## 7. 系统架构设计

### 7.1 分层与落点

```
framework/MudAdmin.Api.Contracts/Ai/            # 跨模块端口与 DTO（模块可引用；见 R4，中间件不在此层）
  ├─ IAiKnowledgeCompiler / IKnowledgeStructureReader / IKnowledgeGraphReader
  ├─ IDecisionJudge / IEvidencePort（增强）
  └─ IAiPushTurnController（preempt/stop）

modules/AIKnowledge/Core/                        # 编译与读取实现（自包含，仅依赖 Contracts/SharedKernel/Infra.Abstractions）
  ├─ Application/Compile/                        # 编译编排：Tree/PageIndex/Wiki/Graph/Ontology 阶段
  │    ├─ StructureTreeBuilder / PageIndexBuilder / WikiSummarizer
  │    └─ EntityRelationExtractor / OntologyExtractor / CompileDigest
  ├─ Application/Retrieval/Navigation/           # 导航/图谱读取服务（供工具端口调用）
  ├─ Domain/                                     # 新增实体（结构/页索引/wiki/entity/relation/assertion/compile_state）
  └─ Persistence/Compile/                        # 编译产物仓储 + 邻接表查询（SQLite/PG 兼容）
modules/AIKnowledge/Api/Controllers/             # 编译健康/重编/图谱开关端点（resource 组）

modules/AiOrchestration（PRD-34）                 # Agent 节点经既有编排/对话端口无感复用，不直引中间件

framework/MudAdmin.AI/                           # 适配器实现层
  ├─ Tools/Sources/RetrievalToolSource.cs        # 导航工具升级 + GraphToolSource（图谱/正则/元数据）
  ├─ Middleware/                                 # IAiTurnMiddleware/IToolContributor/管道 + 预置实现（适配器内部）
  ├─ Retrieval/DecisionJudge.cs                  # 判官（降级/熔断）
  └─ Chat/Turns/*                                 # Planner/Engine 接入中间件管道、Push 运行时

Persistence.FreeSql                              # 编译产物/邻接表/运行态仓储实现、实体映射登记
```

- **端口方向**：AIKnowledge / AiOrchestration 只依赖 Contracts；实现（编译、判官、中间件）在 `MudAdmin.AI` 或模块自身；`Persistence.FreeSql` 提供存储；宿主组合根注入。`InfrastructureBoundaryTests`/`DependencyTests` 守护。
- **单一事实**：引用编号 `AiRetrievalLedger`、预算 `AiToolTurnBudget`、脱敏 `IAiContentMaskPort`、配额 `AiQuotaLedger`、提案 `AiToolProposalState` 均为唯一实现，导航/图谱/判官全部复用，禁止另起。

### 7.2 知识编译数据流

```
文档索引完成（IndexProgress = Ready）
  → IndexCompileStage（异步、可重试、失败不阻断索引）
     ├─ StructureTreeBuilder：标题层级 + 版面/段落 → structure_node[]
     ├─ PageIndexBuilder：页/幻灯片/工作表 → page_index[]
     ├─ WikiSummarizer：文档/章节摘要（LLM，Scene=compile，降级可跳过）
     ├─ [GraphEnabled] EntityRelationExtractor → entity[]/relation[]（实体 embedding 复用 IEmbeddingClient）
     └─ [OntologyEnabled] OntologyExtractor → ontology_assertion[]
  → 写 CompileDigest（内容SHA+编译版本+模型规格+参数）
  → 更新 ai_knowledge_document.compile_stage/compile_state
```

- 编译产物一律以 `chunk_id`/`document_id` 关联既有分块，不重建分块、不改 recall 主链。
- 幂等：同 digest 命中复用；内容变更/参数变更重建。

### 7.3 导航检索数据流与循环状态机

```
Agent 轮次（复用 PRD-33 基础循环 + LoopGuard + 预算）
  模型选择工具：
    ├─ search（既有，向量+关键词混合召回）
    ├─ navigate_tree（结构树逐层下钻，返回子节点 + nextPath + chunk 引用）
    ├─ graph_explore（实体 2 跳，返回关系 + 证据 chunk）
    ├─ traverse_ontology（三元组查询）
    ├─ grep_chunks（全库正则/关键词定位）
    ├─ search_metadata（元数据精筛）
    ├─ read_chunk（既有，读正文）
    └─ list_documents（既有）
  每步：候选 → [可选] DecisionJudge 打分过滤（熔断降级） → 证据登记（AI 稳定编号）
  收敛：轮次/墙钟/token 三重预算；无新增证据 → 收口
  终态：AiCitationBinder 绑定 [k]⇔citations[k-1]；claim_filter 提示无证据断言
```

- 工具可用性：`navigate_tree/graph_explore/traverse_ontology` 无产物时返回 `not_compiled` 并回退。

### 7.4 中间件管道与工具装配

```
AiTurnAttemptScope（每尝试新建）
  → MiddlewarePipeline（顺序可配，默认收敛）
     BeforeAgent → [工具装配：config.Tools + 各中间件 ContributeTools（含 DynamicToolSearch）]
     → Loop:
         BeforeModelRewrite → WrapModel(装饰: Telemetry/Retry/Failover/StateGuard) → 模型
         → AfterModelRewrite → 工具调用(ToolInvoke 洋葱: Guard/Approval/Reduction/Skill)
     → AfterAgent
```

- 现有 `GuardedAIFunction`/`AiContextSummarizer`/结果削减/审批 的**逻辑搬迁**为对应中间件，旧实现删除（同窗口）。
- 中间件不持有轮级可变字段；状态全在 `AiTurnAttemptScope`。

### 7.5 Push 运行时状态机

```
idle ──beginTurn──▶ planning ──beginActive──▶ active ──endTurn──▶ idle
                        │                          │
                        └──preempt(安全边界注入)────┘
active ──stop(graceful|immediate)──▶ stopping ──▶ idle(保留部分产物)
```

- 复用 SSE：`phase=preempt_applied/stopped`；preempt 端点 `POST /ai/orchestration/runs/{runId}/preempt`。
- 单飞：运行态 CAS + 租约（复用 `AiAgentRuntime`）。

---

## 8. 数据模型（CodeFirst 自动同步，全部 `AuditableEntity`/`LogicalDeleteEntity`，映射登记）

| 表 | 关键字段 | 说明 |
| --- | --- | --- |
| `ai_knowledge_structure_node` | id, knowledge_id, document_id, parent_id, node_type(toc/section/subsection/paragraph/page), title, level, order_no, path, page_no?, chunk_refs_json, summary | 结构树节点 |
| `ai_knowledge_page_index` | id, knowledge_id, document_id, page_no, title, summary, anchor_chunk_ids_json | 页面/幻灯片/工作表索引 |
| `ai_knowledge_wiki` | id, knowledge_id, document_id, scope(document/section), ref_id, title, summary, keywords_json, embedding_ref? | Wiki 摘要 |
| `ai_knowledge_entity` | id, knowledge_id, name, type, normalized, aliases_json, description, embedding_ref? | 实体 |
| `ai_knowledge_relation` | id, knowledge_id, source_entity_id, target_entity_id, relation_type, weight, evidence_chunk_ids_json | 关系（邻接表） |
| `ai_knowledge_ontology_assertion` | id, knowledge_id, subject, predicate, object, evidence_chunk_ids_json | 本体断言 |
| `ai_knowledge_compile_state` | id, knowledge_id, document_id, stage, digest, status, error_code, error_message, artifact_counts_json, started_at, finished_at | 编译状态与 digest |
| `sys_ai_push_turn` | id, run_id, session_id, turn_no, status(idle/planning/active/stopping), preempt_payload_json, stop_mode, updated_at | Push 运行态（可复用运行态表扩展，二选一由 S 阶段裁决，倾向独立表避免污染 `sys_ai_agent_run`） |

- 幂等/并发：编译状态乐观锁（`Version`）+ CAS；图谱实体去重唯一索引 `(knowledge_id, normalized, type)`；关系唯一 `(knowledge_id, source, target, relation_type)`。
- digest 语义沿用 RAG-01：内容 SHA + 编译版本 + 模型规格 + 参数；升版使旧产物自然失效，提供"全量重编"命令，不双读。

---

## 9. 契约与接口

### 9.1 新增端点（均落 OpenAPI `resource` 组 `/ai` 前缀，`R<T>` + `[OperLog]`）

| 端点 | 权限 | 说明 |
| --- | --- | --- |
| `GET /ai/knowledge/{id}/compile/health` | `ai:knowledge:document:list` | 库/文档编译状态、产物计数、失败明细 |
| `POST /ai/knowledge/{id}/documents/{documentId}/recompile` | `ai:knowledge:document:reprocess` | 单文档重编 |
| `POST /ai/knowledge/{id}/recompile` | `ai:knowledge:document:reprocess` | 整库重编 |
| `GET /ai/knowledge/{id}/compile/settings` / `PUT .../settings` | `ai:knowledge:query` / `ai:knowledge:edit` | Graph/Ontology 等开关 |
| `GET /ai/knowledge/{id}/graph/summary` | `ai:knowledge:query` | 实体/关系计数、抽取失败率（运维最小面） |
| `POST /ai/orchestration/runs/{runId}/preempt` | `ai:chat:use` | Push 运行纠偏（interactive/自动运行同权） |
| `POST /ai/orchestration/eval/sets/{setId}/graph-benefit` | `ai:eval:manage` | 图谱收益评测（基线 vs 图谱策略，结论回写运行报告，供 FR-D.7 闸门留档） |

### 9.2 端口（Contracts）

- `IAiKnowledgeCompiler`（触发/查询编译，实现于 AIKnowledge 模块，供索引完成钩子与控制器调用）
- `IKnowledgeStructureReader` / `IKnowledgeGraphReader`（导航/图谱读取，工具源实现调用）
- `IDecisionJudge`（判官；`MudAdmin.AI` 实现，降级/熔断）
- `IAiPushTurnController`（preempt/stop）
- 中间件三件套（`IAiTurnMiddleware`/`IToolContributor`/`IAiMiddlewarePipeline`）按 R4 落 `MudAdmin.AI` 内部，不进 Contracts。

### 9.3 工具键（`RequiresGrant=true`，默认不授予，不进 `/mcp`）

`retrieval:navigate_tree`、`retrieval:graph_explore`、`retrieval:traverse_ontology`、`retrieval:grep_chunks`、`retrieval:search_metadata`；`search_tools` 为元工具（无授权键，受预算）。

---

## 10. 配置与门禁

| 配置键 | 默认 | 说明 | 登记 |
| --- | --- | --- | --- |
| `Ai:Rag:Compile:Enabled` | true | 编译总开关（Tree/PageIndex/Wiki） | manifest decision |
| `Ai:Rag:Compile:GraphEnabled` | false | 图谱抽取（按库可覆盖） | manifest decision |
| `Ai:Rag:Compile:OntologyEnabled` | false | 本体断言抽取 | manifest decision |
| `Ai:Rag:Compile:WikiSummaryEnabled` | true | Wiki 摘要 | manifest wiring |
| `Ai:Rag:Compile:MaxEntitiesPerDoc` / `MaxRelationsPerDoc` | 200/1000 | 抽取上限（防爆） | wiring |
| `Ai:Rag:Navigate:MaxDepth` / `MaxNodesPerCall` | 3 / 50 | 导航/图探索收敛 | wiring |
| `Ai:Rag:Judge:Enabled` / `Threshold` / `MaxConcurrent` | true / 0.3 / 4 | 判官 | decision |
| `Ai:Tools:DynamicSearchThreshold` | 40 | 动态工具检索阈值 | wiring |
| `Ai:Middleware:Order`（可选） | 默认序列 | 中间件顺序覆盖 | wiring（禁止随意改） |
| `Ai:Push:Enabled` / `PreemptTimeoutMs` | false / 5000 | Push 运行 | decision |

门禁自检：`ConfigManifestArchitectureTests`（叶子键双向）、`ConfigConsumptionArchitectureTests`（禁裸读）、`ObservabilityArchitectureTests`（Meter 集中 `TelemetryNames`）、`OutboundPolicyArchitectureTests`（不得新建出站节）、`DateTimeArchitectureTests`/`JsonSerializationArchitectureTests`/`CommentHygieneArchitectureTests`、`InfrastructureBoundaryTests`/`DependencyTests`、`ContractTests`（schema 只增、黄金报文、权限基线）、`CommentHygiene`。

---

## 11. 权限与安全

1. 编译/图谱/导航工具全部纳入既有四动作位与授权体系；工具默认拒绝、超管旁路、数据范围裁剪、越权片段剔除（不泄露存在性）。
2. 编译产物为只读派生；原文召回主链不受影响；导航/图谱结果进模型前统一脱敏 + 不可信内容边界包裹。
3. 判官/摘要等模型调用不外泄原文，用量入 `sys_ai_usage`，不占对话配额。
4. 动态工具检索不得成为授权旁路：只在已裁剪候选集中检索挂载。
5. Push 运行复用既有提案/审计/配额；preempt/stop 需登录态与运行归属校验（owner + 超管）。
6. `grep_chunks` 正则护栏防灾难性回溯；`graph_explore` 跳数/节点数硬上限。
7. 未授权/未编译一律优雅降级，不抛内部异常、不把堆栈透用户。

---

## 12. 前端（三端，最小面）

- **管理端**：知识库工作台新增「编译 / 图谱」Tab：编译状态（Pending/Compiling/Ready/Failed/Skipped）+ 产物计数 + 失败原因 + 一键重编；按库 Graph/Ontology 开关；图谱摘要（实体/关系计数、失败率、评测收益入口，载体按 R3 为 `AiEvalService` 评测链）。
- **对话时间线（三端一致）**：新增导航检索阶段帧文案（"正在浏览文档目录 / 沿实体关系扩展 / 全文定位"），复用既有 `phase` 帧与状态条合并规则（错误 > 提示 > 阶段）。
- **配置器**：智能体配置的检索工具集选择新增导航/图谱工具项；中间件/动态工具以"能力开关"呈现（不暴露内部管道细节）。
- **APP 边界**：仅消费 `phase` 帧与契约，不引入 `@mud/ui`/`antdv-next`；i18n 走命名空间。
- 类型：新增编译/图谱/判官 DTO 上提 `@mud/contracts/ai`；视图逻辑薄壳复用 `@mud/core/ai`。

---

## 13. 分期实施计划（一步到位，单重构窗口内 P1 → P3）

| 阶段 | 交付 | 关键前置 | 独立验证 |
| --- | --- | --- | --- |
| **S1（P1）** | 编译底座：结构树/页索引/Wiki 编译阶段 + 编译状态表 + 健康/重编端点 + `navigate_tree` 升级 + 判官 + 证据治理增强 | 索引完成钩子；`IEmbeddingClient` 复用 | 模块测试（SQLite 内存库 + Fake 编译/检索）+ `AiEvalService` 评测链基线 |
| **S2（P1）** | 管理端编译/图谱 Tab + 对话阶段帧（三端） | S1 契约 | 前端单测 + `pnpm check` |
| **S3（P2）** | 图谱/本体：实体关系/断言抽取 + `graph_explore`/`traverse_ontology`/`grep_chunks`/`search_metadata` + 按库灰度 | S1 | 图谱召回收益评测 + 越权剔除用例 |
| **S4（P2）** | 中间件重构（先立后破，行为等价）+ 动态工具检索 | 无（可独立并行） | 中间件等价回归 + `search_tools` 集成 |
| **S5（P3）** | Push 运行（turn 生命周期 + preempt/stop + 端点 + 帧） | 运行态与租约 | 挂起-纠偏-恢复单飞集成用例 |
| **贯穿** | 指标/用量/权限/门禁基线更新 | 各阶段 | `gate.ps1` Fast/Full + `contract-gate.ps1` + `pnpm gate` |

- 一步到位：旧路径（`GuardedAIFunction` 内联、静态裁剪的旧逻辑）在对应阶段删除，无过渡双轨；`CompileDigest` 升版一次，不做旧产物兼容。

---

## 14. 验收标准

1. 文档索引完成后生成结构树/页索引/Wiki；编译失败不阻断索引完成且可重编；同 digest 复用、内容变更重建。
2. 导航工具可用：`navigate_tree` 逐层下钻、`graph_explore` 2 跳、`traverse_ontology` 三元组、`grep_chunks` 正则定位、`search_metadata` 精筛；无产物返回 `not_compiled` 并回退 `search`。
3. 引用三方一致：模型所见片段 ⇔ 证据登记 ⇔ 终帧 `citations`；导航/图谱片段同等绑定；越权片段剔除。
4. 判官熔断降级不阻断主链；`claim_filter` 无证据断言有提示；用量归因正确、不占对话配额。
5. 图谱按库灰度：`GraphEnabled=false` 时相关表不写、工具不可见；`AiEvalService` 评测链量化收益（见 R3），未达标保持默认关闭。
6. 中间件：现有横切能力全部迁为中间件、旧实现删除、行为等价回归通过；`IToolContributor` 自动装配工具；中间件不持有轮级可变字段。
7. 动态工具检索：工具数超阈值启用 `search_tools`，挂载不绕过授权；低阈值不启用。
8. Push 运行：preempt 在安全边界生效、stop 分级、单飞幂等、重启归位；SSE 帧与端到端闭环。
9. 门禁全绿：`./tools/gate.ps1`（Fast；发布前 Full）、`./tools/contract-gate.ps1`、前端 `pnpm lint && pnpm typecheck && pnpm test:unit`（触共享包/边界追加 `pnpm gate`）；图谱收益评测按 R3 载体执行并留档。
10. 需求基线同步：`docs/需求说明-05/06` 增补本文 FR 落地口径；RAG-01 附录 C 图谱暂缓改为"本文 FR-D 正式立项 + 收益闸门"。

---

## 15. 风险与开放问题

| 风险/问题 | 影响 | 对策 |
| --- | --- | --- |
| 编译成本（LLM 摘要/抽取）放大索引成本 | 成本上升 | `Scene=compile` 独立计量、默认只 Wiki；图谱默认关闭；按 digest 复用 |
| 图谱收益未验证 | 投入回报不确定 | FR-D.7 以 `AiEvalService` 评测链量化门槛（见 R3）；未达标保持关闭 |
| 导航工具与既有 recall 结果重复/不一致 | 引用混乱 | 统一 `AiRetrievalLedger` 去重编号；单一 `AiCitationBinder` |
| 中间件重构回归面大 | 行为漂移 | 先立后破 + 行为等价回归；分阶段可独立回滚 |
| 动态工具检索引入不确定性 | 工具可用性抖动 | 阈值触发、授权不绕过、挂载事件可观 |
| Push 运行对多实例/SSE 冲击 | 状态一致性 | 运行态 CAS + 租约；复用 SSE phase 帧；默认仅长任务启用 |
| 图谱邻接表 2 跳性能 | 查询慢 | 邻接表索引 + 跳数/节点硬上限 + 超限收敛提示 |
| `sys_ai_push_turn` 与 `sys_ai_agent_run` 职责边界 | 语义污染 | 独立表；复用租约机制不复用运行语义（S5 裁决） |

**开放问题**：①判官默认模型与阈值需 `AiEvalService` 评测链校准；②图谱/本体抽取的实体类型体系（是否引入受控类型表）在 S3 定稿；③Push 运行是否对交互短问答开放（默认否）。

---

## 16. 与已有 PRD / 需求基线的边界修订（交付物）

1. `docs/需求说明-06-AI知识库.md` 增补：知识编译、导航/图谱检索、判官与证据治理、按库图谱开关的 FR 章节（编号顺延，不与既有冲突）。
2. `docs/需求说明-05-AI.md` 增补：可组合中间件、动态工具检索、Push 运行、导航检索阶段帧的 FR 章节。
3. `RAG能力完善方案.md` 附录 C：GraphRAG 暂缓令改为"由 PRD-35 FR-D 正式立项，收益闸门见 FR-D.7"。
4. `PRD-34 §0.3` 边界表补一行：知识编译/导航检索由 PRD-35 承接（原 PRD-36 并入）。
5. 契约基线 `permissions.baseline.json`/`openapi.baseline.json`/黄金报文经 `contract-gate.ps1 -UpdateBaseline` 重生成并人工审 diff；前端 `pnpm gen:permissions` 同步。

---

## 附录 A 关键文件清单

| 动作 | 文件 |
| --- | --- |
| 新增端口 | `backend/framework/MudAdmin.Api.Contracts/Ai/IAiKnowledgeCompiler.cs`、`IKnowledgeStructureReader.cs`、`IKnowledgeGraphReader.cs`、`IDecisionJudge.cs`、`IAiTurnMiddleware.cs`、`IAiPushTurnController.cs` |
| 新增编译实现 | `backend/modules/AIKnowledge/Core/Application/Compile/*`（Tree/PageIndex/Wiki/Graph/Ontology/Digest） |
| 新增导航读取 | `backend/modules/AIKnowledge/Core/Application/Retrieval/Navigation/*` |
| 新增实体/映射 | `backend/modules/AIKnowledge/Core/Domain/*` + `EntityMappings`（或 `IEntityMappingContributor`） |
| 新增存储 | `backend/modules/AIKnowledge/Core/Persistence/Compile/*` |
| 新增工具源 | `backend/framework/MudAdmin.AI/Tools/Sources/GraphToolSource.cs`（升级 `RetrievalToolSource.cs`） |
| 中间件 | `backend/framework/MudAdmin.AI/Middleware/*`（预置实现 + 管道），改造 `Chat/Turns/AiTurnPlanner.cs`/`AiTurnEngine.cs` |
| 判官 | `backend/framework/MudAdmin.AI/Retrieval/DecisionJudge.cs`（增强 `AiClaimFilter.cs`） |
| Push 运行 | `backend/framework/MudAdmin.AI/Chat/Turns/*` + 运行态仓储 |
| 端点 | `backend/modules/AIKnowledge/Api/Controllers/*`、`modules/AiOrchestration/Api/Controllers/*`（preempt） |
| 前端 | `frontend/packages/contracts/src/ai/*`、`frontend/admin/src/views/ai/knowledge/*`、`packages/ai/src/views/*` |
| 文档 | `docs/需求说明-05-AI.md`、`docs/需求说明-06-AI知识库.md`、`RAG能力完善方案.md` 附录 C |

## 附录 B 门禁与交付自检矩阵

| 交付面 | 门禁 |
| --- | --- |
| 端口/模块边界 | `InfrastructureBoundaryTests`、`DependencyTests`、`DirectoryLayoutArchitectureTests` |
| 编译/图谱幂等 | 模块测试（SQLite 内存库）+ `SeedSmoke`（若涉及种子） |
| 检索/引用一致 | `AiToolCatalog`/`GuardedAIFunction` 单测 + 端到端离线集成（`Category=Component`） |
| 中间件等价 | 同输入同输出回归（config 模式 + Agent 节点） |
| 契约 | `contract-gate.ps1`（OpenAPI 只增、黄金报文、权限基线） |
| 配置/日志/时间/JSON | `ConfigManifest*`、`ConfigConsumption*`、`ComplexityArchitectureTests`（LOGGEN）、`DateTimeArchitectureTests`、`JsonSerializationArchitectureTests` |
| 观测 | `ObservabilityArchitectureTests`（Meter/ActivitySource 集中） |
| 前端 | `pnpm lint && pnpm typecheck && pnpm test:unit`；触边界/共享包追加 `pnpm gate` |

## 附录 C RAGFlow 算法移植登记（Apache-2.0 再分发）

> 移植代码文件头须标注"对应上游：RAGFlow `<路径>`"。

| 本文模块 | 上游参照（RAGFlow） | 移植性质 |
| --- | --- | --- |
| 结构树/页索引/Wiki 编译 | `internal/agentic_rag/compiled_knowledge.go`、`compiled_serve.go` | 理念借鉴 + 自研实现（结构树算法对齐 `navigate_tree` 构建） |
| navigate_tree | `internal/agentic_rag/tool_navigate_tree.go`、`tool_navigate_structure.go`、`nav_tool_enablement.go` | 工具契约与可用性判定借鉴 |
| graph_explore | `internal/agentic_rag/tool_graph_explore.go` | 2 跳遍历语义借鉴 |
| traverse_ontology | `internal/agentic_rag/tool_traverse_ontology.go`、`tool_search_ontology.go` | 三元组查询语义借鉴 |
| grep_chunks | `internal/agentic_rag/tool_grep_chunks.go`、`tool_list_chunks.go` | 检索语义借鉴 |
| 实体关系/本体抽取 | `internal/agentic_rag/ontology_service.go`、`kg_service.go`、`ontology_run.go` | 抽取与本体建模借鉴 |
| 判官/熔断 | `internal/agentic_rag/decision_judge.go`、`decision_breaker.go`、`decision_filter.go` | 打分/过滤/熔断语义借鉴 |
| 证据登记/引用 | `internal/agentic_rag/evidence_registry.go`、`citations.go` | 稳定编号与一致性借鉴 |
| 中间件 | `internal/harness/core/middlewares/*`、`contracts.go`、`tool_contributor.go` | 钩子/贡献工具理念借鉴 |
| 动态工具检索 | `internal/harness/core/middlewares/dynamictool/toolsearch` | 元工具检索借鉴 |
| Push 运行 | `internal/harness/core/agent_loop.go`（preempt/stopController/turn） | 生命周期与干预语义借鉴 |

---

> 本文为技术与产品设计基线，实施须结合公司合规与安全评审；图谱/沙箱类能力上线前需产品 + 安全双签字。