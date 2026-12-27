# AI 知识库全链路 Bug 修复与功能完善方案（PRD-KB-01）

| 项 | 内容 |
|---|---|
| 文档版本 | v1.0（首次发布，待评审） |
| 日期 | 2026-12-26 |
| 状态 | 已评审（2026-12-26，四视角结论见 §10）；Phase 0 → Phase 5 已实施完成，FR-KB-10 验收结论「有条件通过」（机制齐备、收益实测不足，默认开关维持关闭） |
| 适用代码 | `backend/modules/AIKnowledge/*`、`backend/framework/MudAdmin.Documents/*`、`backend/framework/MudAdmin.AI/*`、`backend/framework/MudAdmin.Api.Contracts/*`、`backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs`、`backend/appsettings*.json`、`config.manifest.json`、前端知识库相关页面 |
| 前置依据 | 《AI知识库 vs RAGFlow(Go) 全链路对比分析》（2026-12 代码级）；《AI知识库Core-代码审查报告》；《RAG能力完善方案（PRD-RAG-01）》v1.1；《PRD-35-AI智能体与RAG高阶能力增强方案》；《需求说明-06-AI知识库》 |
| 约束前提 | **项目未发布**：不做旧数据兼容、不保留双轨读取、不维护过渡方案；允许 digest 升版 + 全量重建；允许移植 RAGFlow（Apache-2.0）算法并转写为 C#（须标注出处） |
| 文档定位 | 「补漏 + 纠偏 + 深化」：已落地且验收通过的 PRD-RAG-01 条目不重复设计，仅列出**未落地项、新发现缺陷、需对齐的验收口径** |

---

## 1. 背景与目标

### 1.1 背景

《RAG能力完善方案（PRD-RAG-01）》v1.1 已定义了 G1~G4 四条差距与 FR-A~FR-G 需求，其中大部分已在当前代码中落地（见 §2）。本次基于 2026-12 的 Ragflow Go 源码对比与对当前代码的二次复核，确认三类遗留工作：

1. **真实缺陷**：预设可选不可用、外部解析宿主装配不一致、语义分块静默降级不可见、裸引用误挂风险等；
2. **承诺未闭环**：DSL/管线只有 `pipeline_version_id` 列与枚举位，`ai_knowledge_chunk_pipeline` 表与解释器不存在；`manual` 直接抛 `DomainException`；
3. **能力深度不足**：tokenizer 仅 cl100k + 启发式回退、词法通道无 IDF/rank_feature、多模态默认关闭、可观测性未覆盖降级原因。

### 1.2 目标

| 目标 | 口径 |
|---|---|
| 缺陷清零 | P0 缺陷全部修复并可复现验证；P1 缺陷有明确处置（修复或经评审接受） |
| 能力对齐 | tokenizer/截断阶梯/IDF 词法通道/embedding_input/DSL 管线达到 Ragflow 同配置基线 |
| 质量闭环 | 评测集 + baseline + 回归 diff 成为合并门禁；任意索引/召回可定位降级原因 |
| 一步到位 | digest v6（在 v5 基础上递增）+ 全量重建命令交付；不保留旧分段双读 |
| 默认安全 | 高成本与外呼能力默认关闭；DSL 纯白名单；外部解析失败必回落本地 |

### 1.3 非范围

- 不实现音视频解析（产品口径为不支持，上传端拦截并给出专用文案）；
- 不引入 ES/OpenSearch/NATS 等新基础设施（现有 BuiltIn/PgVector/Qdrant + 进程内事件足够）；GraphRAG 的算法与排期以 PRD-35 FR-D 为准，本方案只列验收依赖；
- 不重复 PRD-RAG-01 已完成的 ALG-1/2/4/6/8 与 FR-C/D/E 设计。

---

## 2. 现状核对（已落地 / 部分 / 未落地）

> 结论来自本次源码复核；「已落地」指读到真实逻辑而非仅接口/常量。

| 主题 | 状态 | 证据（文件:行 / 常量） |
|---|---|---|
| 事件驱动索引派发 + Quartz 兜底 | ✅ 已落地 | `Jobs/AiKnowledgeIndexDispatcher.cs`、`Jobs/AiKnowledgeIndexJob.cs`（`FallbackPendingAgeSeconds=60`） |
| RunId fencing / 租约代次 | ✅ 已落地 | `AiKnowledgeDocumentCommands.Complete`、`leaseCoordinator.CompleteAsync`；`runId/generation/leaseUntil` 校验 |
| outbox 向量同步 + 墓碑 + 退避重试 | ✅ 已落地 | `Application/VectorSync/AiKnowledgeVectorSynchronizer.cs`、`VectorSyncRetryPolicy.cs` |
| 候选上限 200 / CoarseTopK 512 | ✅ 已落地 | `AiOptions.cs:369`（`MaxRetrievalCandidates = 200`）、`:372`（`CoarseTopK = 512`） |
| 三种融合（WeightedSum/Rrf/Knn） | ✅ 已落地 | `AiOptions.cs:708-720`；`Retrieval/Stages/AiKnowledgeFusionProcessor.cs` |
| 词项相似度（ALG-4 等价） | ✅ 已落地 | `Retrieval/AiTermSimilarity.cs`；`Stages/AiKnowledgeKnnRefiner.cs` |
| 评测链 | ✅ 已落地 | `modules/AiOrchestration/Core/Runtime/AiEvalService.cs` + `SysAiEvalSet/Case/Run` |
| 外部解析 MinerU/Docling + 出站白名单 + 回落 | ✅ 已落地 | `Parsing/External/ExternalDocumentParser.cs`；`OutboundPolicyGuard`；`IndexDocumentPreparer.ResolveExtractionAsync` |
| OCR 人工校对三方合并 + 索引重建 | ✅ 已落地 | `OcrProofread/ProofreadMergeService.cs`、`Indexing/Proofread/AiKnowledgeOcrProofreadIndexer.cs` |
| 媒体引用骨架 | 🟡 部分 | `MediaRefExtractor.cs` 真实存在；`NullMediaRefExtractor.cs` 为桩；`MediaRefsEnabled=false`（默认关） |
| 知识编译执行器（Wiki/Structure/Graph 抽取） | 🟡 部分 | `Application/Compile/*`、`Jobs/AiKnowledgeCompileDispatcher.cs`；默认 `GraphEnabled=false`、`OntologyEnabled=false` |
| Agentic 检索开关与工具源 | 🟡 部分 | `MudAdmin.AI/Chat/Turns/AiAgentTurnResolver.cs`、`Tools/Sources/{RetrievalToolSource,GraphToolSource}.cs`；默认 `AgenticRetrievalEnabled=false` |
| 分块预设常量（12 种） | 🟡 部分 | `AiKnowledgeChunkingPresets.cs` 已定义 12 个常量，但 `manual`/`dsl` 无实现；`KnowledgeChunker.cs:42-47,162-163` 对二者直接抛 `DomainException`。前端 `fields.ts` 仅暴露其中 6 个 |
| DSL 管线 / 单事实源 | ✅ 已落地（Phase 1） | `Domain/AiKnowledgeChunkPipeline.cs`、`Application/Chunking/Pipeline/{AiKnowledgeChunkPipelineExecution,AiKnowledgeChunkPipelineDsl}.cs`、`AiKnowledgeEntityMappings.cs:415-440`（新表 + `uk_ai_knowledge_chunk_pipeline_version`）、`AiKnowledgeBase.ActivePipelineVersionId/BindActivePipeline` |
| 人工切块 manual | ✅ 已落地（Phase 1） | `AiKnowledgeDocument.ManualBoundariesJson`（映射 `:137`）、`ReplaceManualBoundaries`、`KnowledgeChunker` manual 分支按边界物化并标 `source_kind=manual` |
| rank_feature 提权 | ✅ 已落地 | `Retrieval/RankFeature.cs`（Tag/FirstPage/Heading/QuestionBlock 四权重），由 `AiKnowledgePostRetrievalPipeline` 消费；FR-KB-05 只需归一来源，不新建第二套 |
| tokenizer 资产化 | ❌ 未落地 | `TokenCounter.cs:9,33-35,71-73`：仅 `TiktokenTokenizer.CreateForModel` + ASCII÷4 启发式回退；`Microsoft.ML.Tokenizers` 3.0.0 已在 `Directory.Packages.props:58` 且边界白名单已登记，可直接扩展 |
| 超窗比例截断阶梯 | ❌ 未落地 | `IndexEmbeddingService.EmbedSingleWithShrinkAsync/ShrinkHead` 为对半收缩 |
| embedding_input 落库 | ❌ 未落地 | `ApplyFileNameWeightAsync` 只写向量，不记录产生向量的输入 |
| HTML / JSONL 解析 | ❌ 未落地 | `PlainTextFormatExtractor.cs:12-14` 扩展名不含 `.html/.htm/.jsonl`；`DocumentExtractionDispatcher.cs:57` 文案亦不含 |
| 词法通道 IDF / 同义词 | ❌ 未落地 | `Core/Persistence/Search/AiKnowledgeKeywordSearchReader.cs` 三方言为 FTS5 / trgm / LIKE + 计数打分；全仓无 IDF/同义词实现（rank_feature 见上表，已落地） |
| 语义分块降级可见性 | 🟡 部分 | `SemanticChunkingStrategy` 显式 Warning + 回退 Recursive；但未进 trace/diag，管理端不可见 |
| HNSW 维度超限感知 | 🟡 部分 | `PgVectorVectorStore.cs:21,312-317` 明确跳过 >2000 维并回落精确扫描；但无诊断暴露 |

---

## 3. 缺陷清单（Bug）

> 编号规则：BUG-NN；优先级 P0 阻断可用性/正确性，P1 影响质量或可维护性，P2 风险与优化。每条含证据、影响、修复方案、验收。

### BUG-01（P0）`manual` / `dsl` 预设可选但索引必失败

- **现象**：用户在库设置选择 `manual` 或 `dsl` 后，索引阶段直接抛 `DomainException("预设「…」需绑定切块管线后启用")`，文档失败。
- **证据**：`Application/Chunking/KnowledgeChunker.cs:42-47`（注释「本期仅留枚举位：显式拒绝」）、`:162-163`（switch 分支抛异常）。
- **影响**：功能承诺与可选项不一致；前端可选、后端必炸，属可用性缺陷。
- **修复方案**（二选一，本方案推荐 A）：
  - A. **一步到位实现**：新增 `ai_knowledge_chunk_pipeline` 表/实体 + 白名单 DSL 解释器 + manual 坐标物化（详见 FR-KB-03/04），随后开放预设；
  - B. 若本期不实现，则在 API 与前端**隐藏/禁用**这两个预设，并在选择时返回明确文案，禁止「可选但必败」。
- **评审决策**：采用 **A（一步到位实现）**。理由：项目未发布，不允许保留「可选但必败」的过渡态；且 DSL/manual 是 FR-KB-03/04 的载体，隐藏预设只是把缺陷推到 API 契约层。B 仅在 A 无法在本期交付时作为回退，不得作为最终形态。
- **验收**：A：DSL 与 manual 均可完成索引并召回；B：前端无法选中或提交即被拒且不进入队列。

### BUG-02（P0）外部解析器宿主装配不一致，分离部署下必然静默降级

- **现象**：`MudAdmin.Worker` 组合根只装配 `AddMudAdminDocuments`，未装配 `AddMudAdminExternalDocumentParsers`；Api 与 `MudAdmin.AIWorker` 均装配。若索引执行落在 Worker 宿主，MinerU/Docling 档会走 `NullExternalDocumentParser`（`Fail("执行端未装配外部解析器")`），`ResolveExtractionAsync` 捕获后回落本地——行为不报错，但与库配置的 `parse_profile` 不符。
- **证据**：`hosts/MudAdmin.Worker/Composition/WorkerCompositionExtensions.cs:53,59`（注册 AiKnowledgeModule + `AddMudAdminDocuments`，但**未**注册 `AddMudAdminExternalDocumentParsers`/`AddMudAdminMediaRefs`）；`hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs:91,102,104,107`、`hosts/MudAdmin.AIWorker/Program.cs:64,70,72,75`（四件齐全）；`hosts/MudAdmin.JobWorker/Program.cs:79`（仅文档读者）。空实现兜底见 `AiKnowledgeModule.cs:68,70`。注意宿主名大小写为 `MudAdmin.AIWorker`。
- **影响**：同一份配置在不同宿主行为不同；用户以为用了 SOTA 解析，实际用本地引擎，质量差异不可预期。
- **修复方案**：①统一装配——凡承载 AIKnowledge 索引的宿主都必须 `AddMudAdminExternalDocumentParsers(...)`（本期同时补 `AddMudAdminMediaRefs`，消除媒体链路的同类分歧）；②`IndexDocumentPreparer.ResolveExtractionAsync`（`:194-232`）已实现「未装配/未配置/调用失败 → 回落 local + 注记」，无需重写，但当前把 `document.ParseProfile` 直接改写为生效档（`:67`），请求档丢失——需新增 `requested_parse_profile` 列保留请求值，并把「未装配」与「调用失败」两类原因分别写入诊断；③运维手册注明「外部解析档位要求执行端装配」。
- **验收**：Worker 宿主下 `parse_profile=mineru` 要么真实调用并在 `sys_ai_usage` 留痕，要么显式降级为 `local` 且在文档诊断/管理端可见，绝不出现「配置 mineru、实际 local、无任何提示」。
- **实施回填（2026-12-26，Phase 1）**：`MudAdmin.Worker` 组合根已补齐 `AddMudAdminExternalDocumentParsers(...)` 与 `AddMudAdminMediaRefs()`；新增架构门禁 `AiKnowledgeHostCompositionArchitectureTests`，凡注册 `AddMudAdminAiKnowledgeModule` 的宿主缺任一装配即测试红。请求档/生效档拆分为 `requested_parse_profile`/`parse_profile` 两列，回落原因按「未装配或地址未配置」与「调用失败」两类写入 `degraded_reasons`，治理端文档列表与详情均已展示。运维手册新增 §6.7 说明执行端装配要求。

### BUG-03（P0）语义分块缺句向量时静默降级，质量损失不可见

- **现象**：`summary`/`enriched` 预设使用 `SemanticChunkingStrategy`；当句向量缺失时回退 `RecursiveChunkingStrategy` 并记 Warning。日志有，但文档/库维度不可见。
- **证据**：`Application/Chunking/SemanticChunkingStrategy.cs`（缺向量 → Warning + 回退）；`KnowledgeChunker.RequiresSentenceEmbeddings`（`:129-130`）。
- **影响**：用户选择了语义分块，实际得到普通递归块；召回质量下降却无法归因。
- **修复方案**：①降级事件进入 `RetrievalTrace`/诊断聚合（按文档记录 `chunking_fallback=recursive_reason`）；②库级启动校验：库使用语义预设但未配置句向量模型/嵌入模型不可用时，配置保存即告警（或索引前置校验失败并给出原因）；③管理端库详情展示「切块策略实际生效来源」。
- **验收**：构造句向量不可用的场景，诊断端点与文档详情可见降级原因；配置态有告警。
- **实施回填（2026-12-26，Phase 1）**：降级注记 `chunking_fallback=recursive_reason` / `chunking_fallback=pipeline_sentence_reason` 由切块层产出，索引管线并入文档诊断 `degraded_reasons`，治理端文档详情与运维列表可见；库工作台/详情同时展示实际生效的切块来源（active pipeline 或库级预设）。句向量取自库绑定 embedding 模型、索引期必算，缺向量属数据相关事件而非静态配置错误，因此不做库级启动阻断，改由上述逐文档诊断暴露（符合本条「或索引前置校验失败并给出原因」的替代口径）。

### BUG-04（P1）`TokenCounter` 启发式回退导致 token 预算失真

- **现象**：`TiktokenTokenizer.CreateForModel(name)` 失败时退化为「ASCII 每 4 字符 1 token，其余每字符 1」，中文按字符计数。
- **证据**：`Infrastructure.Abstractions/Text/TokenCounter.cs:9,33-35,71-73`。
- **影响**：`TokenAwareChunkingStrategy` 的窗口、嵌入超窗判据全部失真；中文长文会被系统性低估/高估 token 数，触发意外截断或超长嵌入失败。
- **修复方案**：见 FR-KB-01（真实 tokenizer 资产 + 显式 fallback 标记）。过渡期在 trace/diag 暴露 `tokenizer_mode=fallback`。
- **验收**：对同一中文语料，真实 tokenizer 与启发式的块大小偏差可量化并出现在报告中；fallback 场景在 trace 可见。
- **实施回填（2026-12-26，Phase 2）**：新增 `IEmbeddingTokenCounter` 端口与 `EmbeddingTokenCount.FallbackLabel` 单一口径——真实分词为 `real`/`asset`，未指定资产又无可用编码器为 `fallback`，模型卡声明词表资产但加载失败为 `asset_missing`（即便回落内置编码也告警）。块级计数改为按模型卡的 `EmbeddingModelKey`/`TokenizerAssetId` 取口径（无上下文时回落库级 `ChunkTokenizerModel`），降级时写 `AiKnowledgeMetrics.OnTokenizerFallback` 指标并在索引诊断追加 `tokenizer_fallback=` 注记（含 `tokenizer_mode` 与资产缺失原因）；超窗裁剪注记同样携带 `tokenizer_mode`。

### BUG-05（P1）零长度语义占位块与正文块同权竞争 TopK

- **现象**：空正文区域生成零长度占位块（仅 `Keywords/SemanticDescription` 可检索），与正常正文块一起进入候选池、参与融合与冗余过滤。
- **证据**：`Application/Chunking/RegionSemanticApplier.cs:8-10`（设计意图说明）、`:29-39,61-65`（补齐逻辑）、`:89-92`（`CreatePlaceholder` 零长正文）。
- **影响**：占位块会占用 `TopK`/`RerankCandidateLimit` 名额，稀释正文召回；其分数来源与正文块不同却同权排序，结果不稳定。
- **修复方案**：①召回侧标记 `source=semantic_placeholder` 并在 trace 展示；②排序上对占位块降权或限制其在单次结果中的占比（建议 ≤ 20%）；③若库级开启 `filter_empty`（新增开关，默认开），在召回入口剔除零长正文块，仅在其关键词命中时作为补充候选注入。
- **验收**：含大量图片区域的文档召回结果中，正文块占比不低于基线；占位块来源在 trace 可区分；`filter_empty` 开关行为可验证。
- **实施回填（2026-12-26，Phase 2）**：新增 `AiKnowledgePlaceholderPolicy` 统一判定（复用块级 `SemanticSource`，不新增字段）与护栏常量（降权 ×0.8、占比上限 20%）。链路覆盖召回入口 `placeholder_filter`（`filter_empty` 默认开，剔除纯向量命中的占位块、保留关键词命中）、`placeholder_weight` 降权、`placeholder_cap` 按分数升序丢弃直到占比达标、`knn_fusion` 同步降权、`citation_empty_content` 空正文不作为引用；指标 `retrieval.placeholder.filtered.count` 按 `reason=filter_empty/share_cap` 打标，trace 汇总保留占位块的来源明细。

### BUG-06（P1）裸 `[n]` 引用归一化的误挂风险

- **现象**：模型把规范 `[ID:n]` 简写成裸 `[n]` 时会被统一归一化；正文中出现普通方括号数字（如版本号 `v[1]`、数组下标、数学区间）可能被误判为引用 marker，若恰好命中合法片段编号则误挂。
- **证据**：`Retrieval/AiCitationBinder.cs` 的 `NormalizeBareMarkers` + `ValidationPatterns.BareCitationMarker()`；`BindAsync` 先归一化再回库校验。
- **影响**：引用误挂（错误归因）或正常文本被改写，属答案正确性风险。
- **修复方案**：收紧裸 marker 判据——要求 `[n]` 出现在句末/标点前、或前面存在「引用/参见/出处/来源/［ID」等语境标记；或直接取消裸归一化（一步到位只认 `[ID:n]`，提示词侧约束模型）。推荐后者 + prompt 强化，冲突时记 Warning。
- **验收**：构造含 `arr[1]`、`v[2]` 等干扰文本的样例，引用结果零误挂；模型显式 `[ID:n]` 全部正确重写。
- **实施回填（2026-12-26，Phase 1）**：一步到位取消裸 `[n]` 归一化——绑定层只认 `[ID:n]`，`arr[1]`/`v[2]` 等正文方括号数字不再进入引用解析；裸 marker 仅用于「本轮无注入片段」时剥离残留死引用。prompt 侧（`AiKnowledgeAugmenter`）明确要求「只能写 [ID:n]，严禁省略 ID 写成裸编号」，并在历史消息清洗中剥离旧展示引用 `[k]` 避免诱导。新增用例覆盖零误挂与规范标记重写。

### BUG-07（P1）PgVector HNSW 维度超限无感知，检索性能退化

- **现象**：向量维度 > `PgVectorHnswDimensionLimit`(2000) 时不建 HNSW，回落精确扫描；`hnsw.iterative_scan` 同样跳过。行为正确但无告警。
- **证据**：`Persistence/VectorStores/PgVectorVectorStore.cs:21`（注释）、`:312-317`（条件建索引）、`:165-187`（iterative scan 前置判断）。
- **影响**：3072 维模型用户在大库上检索延迟显著上升而不知情。
- **修复方案**：①`EnsureCollection` 返回/记录实际索引类型（hnsw/exact）与维度；②`GET ai/knowledge/ops/status` 暴露 `vector_index_type`、`hnsw_skipped_reason`；③启动自检：Provider=PgVector 且任一启用模型维度 > 上限时告警（不阻断）。
- **验收**：3072 维配置下诊断端点显示 `exact` 与原因；P95 延迟回归用例覆盖。
- **实施回填（2026-12-26，Phase 1）**：新增 `IVectorIndexInspector.DescribeAsync` 诊断端口与 `AiVectorIndexInfo`，`PgVectorVectorStore` 实现之（按集合与维度返回 `hnsw`/`exact` 及跳过原因）；`GET ai/knowledge/ops/status` 增加 `vectorDimension`/`vectorIndexType`/`hnswSkippedReason`，代表性集合取可见范围内已发布目标的最大维度。超限仍不阻断、只告警。

### BUG-08（P2）BuiltIn 向量库 O(N) 扫描的规模上限与告警缺失

- **现象**：内置向量库按 SQL 游标分页 + 进程内最小堆流式 topK，内存 O(topK+BatchSize)，但单次查询仍全表扫描。
- **证据**：`Persistence/VectorStores/BuiltInVectorStore.cs:16-17,116-121,140-141,187-208`。
- **影响**：百万级 chunk 时 P95 退化；当前无阈值告警与迁移建议。
- **修复方案**：①规模阈值告警（可配 `Ai:Rag:BuiltInVectorScaleWarningChunks`，默认 200000）；②超阈值时 ops/status 输出「建议迁移 PgVector/Qdrant」；③性能用例守护 CoarseTopK=512 下的 P95。
- **验收**：压测报告给出 10万/100万 chunk 的召回 P95；超阈值告警可触发。
- **实施回填（2026-12-26，Phase 3）**：`AiRagOptions.BuiltInVectorScaleWarningChunks`（默认 200000，0 关闭）已落配置并纳入启动期校验（不得为负）。`BuiltInVectorStore` 单次扫描统计可见已发布分段数（`LastScanChunkCount`/`LastScanBatchCount`），超阈值时记录一次性 Warning（含「建议迁移到 PgVector 或 Qdrant」）；`GET ai/knowledge/ops/status` 新增 `visibleChunks`（可见性下推计数，隐藏库不计入）、`builtInScaleWarningChunks`、`vectorScaleAdvice`，仅在 Provider=BuiltIn 且超阈值时给出迁移建议。性能基线用例升级为双口径守护：10 万分段下同时守住用户侧 TopK=5 与粗排池 CoarseTopK=512 的 P95，`Retrieval/Fixtures/perf-baseline.json` 字段同步升级。本机实测（同一 sqlite 语料、20 次取 P95）：**10 万 chunk：扫描 P95 = 792.899ms、粗排池 P95 = 779.591ms**（两个口径同量级，最小堆使 topK 规模不改变扫描成本）；**100 万 chunk：扫描 P95 = 7823.652ms、粗排池 P95 = 7648.885ms**，相对 10 万约 9.9×，与 O(N) 全表扫描一致——这正是默认 20 万告警阈值存在的依据，也是超阈值必须给出迁移建议的量化理由。

### BUG-09（P2）词法通道的 term 截断与慢查询回退

- **现象**：PostgresTrigram 方言最多取 4 个 term；SQLite FTS/LIKE 在零命中或异常时回退 LIKE。
- **证据**：`Persistence/Search/AiKnowledgeKeywordSearchReader.cs`（`SqliteFtsKeywordSearchDialect` / `PostgresTrigramKeywordSearchDialect` / `LikeKeywordSearchDialect`）。
- **影响**：长查询召回不全；LIKE 回退可能慢查询且无度量。
- **修复方案**：①term 上限可配（默认 8），超出分批 OR 并合并去重；②回退路径加超时与计数指标（trace 暴露 `keyword_channel_fallback=like`）；③回退触发率纳入诊断。
- **验收**：长查询召回率提升且 P95 可控；fallback 计数可见。
- **实施回填（2026-12-26，Phase 3）**：新增 `AiRagOptions.HybridSearchTermLimit`（默认 8，启动期校验 1~32）在 Reader 层统一截断术语：pg_trgm 方言按 4 词/批 OR 检索并按 ChunkId 合并去重，SQLite FTS 单条 MATCH 同受该上限约束（不再写死 4 词）。LIKE 回退新增超时 `HybridSearchLikeFallbackTimeoutSeconds`（默认 5 秒，0 关闭，超时按零命中处理并记 `reason=timeout`）、指标 `retrieval.keyword.search.count`（channel=fulltext/like/zero_term）与 `retrieval.keyword.like_fallback.count`（reason=zero_hit/exception/timeout），trace 记 `keyword_channel_fallback=like`；其中「无可用全文词」的查询同样计入通道尝试，保证触发率分母完整、比率不越过 1。ops/status 新增 `keywordSearchCount`/`keywordLikeFallbackCount`/`keywordFallbackRate`（进程内累计、重启清零）。用例覆盖长同义查询回退召回、term 上限截断、LIKE 超时归零与计数、以及 ops/status 回退率。

---

## 4. 功能完善需求（FR-KB）

> 命名沿用仓库惯例；与 PRD-RAG-01 重叠处标注承接关系。

### FR-KB-01　tokenizer 资产化与超窗比例截断阶梯

**对应上游**：RAGFlow `internal/tokenizer/*`（bpe/spm/wordpiece/datrie、tiktoken-go）、`internal/entity/models/embed_limit.go` 的 `OverLimitLadder`。

**需求**：

1. 新增端口 `IEmbeddingTokenCounter`（模块内或 Infrastructure.Abstractions），实现类支持真实分词资产：cl100k_base（现有）、以及从模型目录加载的 BPE/SPM/WordPiece 词表（`.NET` 侧用 `Microsoft.ML.Tokenizers` 的 BPE/SentencePiece 加载能力，或随模型下发 `tokenizer.json`）。
2. 模型卡（`SysAiModel`）扩展：`TokenizerAssetId`、`MaxTokens`（无值时按 provider 约定解析，等价 Ragflow `ResolveMaxTokens`）、`BatchSize`。
3. 超窗处理改为比例阶梯 `1 → 0.75 → 0.5 → 0.25 → 0.125`（地板 64 token），替换现有对半 `ShrinkHead`；仅对超限输入单独重试，禁止整批重发（对齐 Ragflow `embedWithRetry` 语义）。
4. 资产缺失时的行为（评审定稿）：**允许显式 fallback，但禁止静默**——必须返回 `tokenizer_mode=fallback`（或 `asset_missing`）并写入 `AiKnowledgeMetrics` 计数与索引诊断；仅当模型卡声明「无需真实分词」时才允许关闭告警。不采用「直接拒绝嵌入」，因为会阻断未配置资产的历史模型。实现约束：`Microsoft.ML.Tokenizers` 3.0.0 已就绪（`Directory.Packages.props:58`、边界白名单 `InfrastructureBoundaryTests.cs:96`），新增资产加载只能落在 `MudAdmin.Infrastructure.Abstractions`，不得引入第二套 token 计数口径。

**验收**：同一语料在真实 tokenizer 与启发式下的块大小偏差报告；超窗输入不导致整批失败；裁剪次数与终版窗口大小可在 trace 查看。

**实施回填（2026-12-26，Phase 2）**：`IEmbeddingTokenCounter`/`EmbeddingTokenCounter` 落在 `Infrastructure.Abstractions`（唯一计数口径），外部词表资产支持 `.tiktoken`/`.model`/`tokenizer.json` 并按文件时间戳热更新；模型卡扩展 `TokenizerAssetId`/`MaxTokens`/`BatchSize`，窗口解析为模型卡优先、ada/cl100k/text-embedding-3 取 8191、其余默认 8192，批大小与全局配置统一钳到 [1,256]。超窗改为单条比例阶梯 `1 → 0.75 → 0.5 → 0.25 → 0.125`（地板 64 token），每档从原文重裁，仅对被拒批次的逐块重发，全部档位失败才置空该块；裁剪注记携带档位、终版窗口与 `tokenizer_mode`。

### FR-KB-02　embedding_input 落库与 digest v6

**对应上游**：RAGFlow `internal/engine/types/chunk_embedding_input.go`。

**需求**：

1. `ai_knowledge_chunk` 增列 `embedding_input_json`，记录产生该向量的 `title`、`fields`、`title_weight`、`tokenizer_asset_id`、`embedding_model_key`、`dimension`；写入走既有 `JsonDefaults.Storage`，禁止 `new JsonSerializerOptions`。
2. `IndexDigest` **在现有 v5 基础上递增到 v6**（代码现状 `DigestSchemaVersion=5`，`ChunkKernelVersion=3`，见 `IndexDigest.cs:23,33`；原文「v3」为旧口径，照写会造成版本回退）。显式枚举新增输入：切块管线版本与哈希、tokenizer 资产 id、`embedding_input_json` 契约版本；其中 `FileNameEmbdWeight`（`:109`）与 `embedding_model_key`（`:78`）**已在 v5 中**，不得重复登记。全量重建命令 `RebuildAllAiKnowledgeIndexesCommand` 已存在（`Commands/AiKnowledgeOpsCommands.cs:19`，按库分组复用批量重处理并写 `LastFullRebuildAt`），本期只需补管理端入口与幂等验证，不新建第二套命令。
3. 换 embedding 模型或改文件名权重后，可依据 `embedding_input_json` 精确判定需要重算的块（本一步到位直接作为重建判据，不做双轨读取）。

**验收**：修改 `FileNameEmbdWeight` 后旧块被识别并重建；digest v6 未命中的旧分段全部消失；重复执行全量重建结果一致。

**实施回填（2026-12-26，Phase 2 已完成）**：`DigestSchemaVersion=6` 的输入序列已包含切块管线版本/哈希、manual 人工边界指纹、tokenizer 资产 id 与 `EmbeddingInputContractVersion=1`；`ai_knowledge_chunk.embedding_input_json` 已落列（映射 `Position(34)`，`JsonDefaults.Storage` 往返），逐块快照 `title/fields/title_weight/tokenizer_asset_id/embedding_model_key/dimension`，其中 `fields` 与向量文本 `AiChunkVectorText.Resolve` 同口径（含占位块的「摘要 + 区域关键词」）。管理端 `POST ai/knowledge/ops/rebuild-all-indexes` 入口与重复执行幂等用例齐备；换模型/改文件名权重经 digest v6 失配后由全量重建淘汰旧分段。

### FR-KB-03　DSL 切块管线与单事实源（承接 PRD-RAG-01 FR-B.2/B.4 未落地部分）

**对应上游**：RAGFlow `internal/parser/chunk/split.go`、`postprocess.go`、`internal/ingestion/component/chunker/*`、`internal/ingestion/pipeline/template/*.json`。

**需求**：

1. 新增表 `ai_knowledge_chunk_pipeline`：`knowledge_id`、名称、种类（template/dsl）、模板快照 JSON、DSL JSON、版本号、启用态、审计列全集；映射在 `Persistence/AiKnowledgeEntityMappings.cs` 显式声明。库级唯一 active 绑定。
2. DSL 白名单算子（闭集）：`split(sentence|char|paragraph|length)`、`merge(by_heading|by_size)`、`filter(min_len|drop_empty|drop_duplicates)`、`parent_child(delims)`、`qa_parse`、`title_hierarchy(levels, cap, root_as_heading)`、`table_rows_per_chunk`。解释器必须是纯函数、静态校验、步数上限、未知字段一律拒绝（禁止宽松反序列化）。
3. 单事实源裁决（沿用 PRD-RAG-01）：库绑定管线后，管线快照是唯一生效配置，库级 `ChunkTargetChars/Overlap/Preset/...` 不再参与 digest 与切块；未绑定的库沿用库级字段；管线版本递增必须触发全库重建；UI 明示当前生效来源。
4. 现有策略（Recursive/TokenAware/Semantic/Hierarchical/ParentChild/Presentation/Table/QA）作为算子实现，保证既有预设可一键固化为模板，避免两套行为。

**验收**：DSL 与模板产出一致；恶意 DSL（循环、未知字段、空算子）被拒；绑定后全局默认变更不影响已绑定库；版本递增触发全库重建。

**实施回填（2026-12-26，Phase 1 已落地）**：

1. **表与映射**：`ai_knowledge_chunk_pipeline` 由 `AiKnowledgeEntityMappings.cs:415-440` 显式声明，列序与索引见 §6.1；`Id` 非自增，由用例 `NextVersion` 语义递增（库内 `pipeline_version` 从 1 起）。
2. **DSL 解释器**：`AiKnowledgeChunkPipelineDsl.Parse` 为纯函数严格解析——闭集白名单算子（split/merge/filter/parent_child/qa_parse/title_hierarchy/table_rows_per_chunk）、静态校验、未知字段与重复源算子一律拒绝、规范化 SHA-256 作为哈希，步数上限 `MaxOperators=24`（达到上限放行、超限拒绝）。空白 DSL 在应用层即拒绝，不进解析器。
3. **模板固化**：既有策略由 `BuildTemplateSnapshot` 序列化为固定键序快照（仅含实际设置的字段），`ComputeTemplateHash` 与 `FromTemplate` 保证可复算、可反解回创建时策略；template 与 dsl 载荷互斥（另一组字段必须留空），避免「快照与 DSL 同时生效」。
4. **单事实源裁决**：`AiKnowledgeBase.BindActivePipeline/UnbindActivePipeline` 表达 active 绑定；绑定变化调用 `UpdateAsync(..., requiresReindex:true)` 触发整库重建；重复提交同一绑定幂等（不产生无意义重建）。工作台读模型装配 `activePipeline*` 字段供 UI 明示生效来源。
5. **设置端端点**（`Api/Controllers/AiKnowledgeController.cs:174-197`）：`GET {id}/pipelines`（处理器内校验 ManageBit）、`POST {id}/pipelines`（新建版本）、`PUT {id}/pipeline-binding`（绑定/解绑）。跨库管线、过期表单（强 CAS）、CAS 失败分别给出可读拒绝/冲突，不做弱更新。
6. **并发口径**：绑定请求携带库行 `Version`，经 `MarkExpectedVersion` 做表单停留期强 CAS；库内 `pipeline_version` 唯一索引兜底并发新建同名版本号。

### FR-KB-04　人工切块 manual

**需求**：`manual` 预设下允许对单篇文档提交人工边界（字符区间列表），服务端用**与 DSL 同一个坐标契约校验器**（`Text == PrefixText + fullText[Start..End]`、非负界内、StartPosition 单调）校验后直接物化为块，跳过自动策略；人工块与自动块共用 `chunk_no` 唯一索引；`chunk.source_kind` 取 `auto/manual/dsl`。

**验收**：破坏坐标契约的边界索引失败并给出可读原因；人工块可召回；同一文档混排人工/自动块的 `chunk_no` 无冲突。

**实施回填（2026-12-26，Phase 1 已落地）**：

1. **提交链路**：`PUT {id}/documents/{documentId}/manual-boundaries` → `ReplaceAiKnowledgeDocumentManualBoundariesCommandHandler`：提交期做结构预检（JSON 可解析、边界字段形态正确、长度上限 `MaxManualBoundariesLength=8_000`），trim 后落 `ai_knowledge_document.manual_boundaries_json` 并复用既有文档重跑通道立即触发重处理；空值表示清除人工边界（回到自动策略）；文档不存在时报错而非静默落库。
2. **索引期物化**：`KnowledgeChunker` 的 manual 分支用与 DSL 同一坐标契约校验器结合全文复验（`Text == PrefixText + fullText[Start..End]`、非负界内、StartPosition 单调、边界数上限 4000），随后由 `MaterializeWithAutoFill` 物化为块并补齐未覆盖区间；校验失败给出可读原因，不再抛裸异常。
3. **标识与唯一性**：块标记 `source_kind=manual`（自动块为 `auto`、DSL 块为 `dsl`），与 `ai_knowledge_chunk.uk_ai_knowledge_chunk_document_no(document_id,chunk_no,index_generation)` 共用同一 `chunk_no` 唯一索引，混排不冲突。人工边界指纹经 `IndexDigest.ComputeManualBoundariesHash` 进入 digest v6，结构未变时产出稳定值。
4. **预设语义修正**：`manual` 不再是「未绑定即拒绝」的占位预设——提交人工边界后即可完成索引并召回；未提交边界时仍显式报错并说明原因。

### FR-KB-05　词法通道 IDF / rank_feature / 同义词

**对应上游**：RAGFlow `internal/service/nlp/retrieval.go`（`scripted_sim` IDF 公式、`rank_feature{pagerank_fea:10}`）、`synonym.go`、`wordnet.go`、`term_weight.go`。

**需求**：

1. 新增 `IAiKeywordScorer`（模块内纯算法），在现有关键词方言之上叠加 IDF 打分：`idf = ln(1 + (N - df + 0.5)/(df + 0.5)) / ln(1 + (N - 0.5)/1.5)`（对齐上游 scripted_sim），并对 `*_ltks`/`content_ltks` 字段生效；输出可复算的 `tsim`。
2. `rank_feature`：**已落地**（`Retrieval/RankFeature.cs:22/73/89` + `AiRagRankFeatureOptions`，由后处理管线消费）。本期只做两件事：把 IDF/tsim 作为**加性项**接入同一条提权链（不得新建第二套提权来源），并允许块级「重要块」标记参与；`AiTermSimilarity` 的词项分继续独立，不并入 rank_feature。
3. 中文同义词：新增业务可维护的同义词表（可放 `sys_ai_synonym` 或配置节），查询期扩展；简繁归一（opencc 思路，轻量映射表即可）。词形还原/英文词干作为可选增强，不作为首版验收硬指标。
4. 与 `AiTermSimilarity` 的分工：`tsim` 只允许来自 `IAiKeywordScorer`，关键词通道的原始计数分保持独立，不得混用（避免双事实源）。

**验收**：同义/近义词查询召回率相对现状提升（评测集 diff）；trace 显示 `tsim/vsim` 分解与 IDF 明细；同义词维护接口可用。

### FR-KB-06　解析格式与 QA 门控

**需求**：

1. 新增 `HtmlFormatExtractor`（正文提取复用并升级现有 `HtmlTagStripPatterns`，输出 title/正文/层级，支持 `<article>/<main>` 优先）与 `JsonlFormatExtractor`（逐行 JSON → section，字段白名单可配）。
2. `QaChunkParser` 由「扩展名白名单」改为「内容形态判定」：只要文本可被识别为问答对即按 QA 成块；文件名仅用于告警提示。这样 docx/pdf 抽取后的文本同样可享受 QA 预设。
3. 音视频在 `SupportedExtensions` 校验前显式特判，返回专用文案（如「不支持音/视频格式」），避免落入笼统的「暂不支持的文件类型」。
4. 格式白名单与文案由后端 `limits` 端点下发，前端不硬编码。

**验收**：html/jsonl 样本可索引并被召回；docx/pdf 使用 qa 预设真正按问答成块（或有明确提示）；音视频拒绝文案精确。

**实施回填（2026-12-26，Phase 3b 已完成）**：新增 `HtmlFormatExtractor`（`.html/.htm`，`<article>/<main>` 优先、title 独立首段、h1~h6 层级、注释剥离、图片 alt 入文）与 `JsonlFormatExtractor`（`.jsonl/.ndjson`，逐行 JSON 对象按 `Ai:Rag:JsonlFieldWhitelist` 顺序拼接，默认白名单 `title,text,content,chunk,body,paragraph,answer,question,summary,document`，坏行跳过、全坏返回「文件未包含可提取的文本」）；`QaChunkParser` 删除扩展名白名单，改为 `IsQaContent` 内容形态判定（TAB/Markdown 两列强信号，ASCII 逗号需左侧像问句），`KnowledgeChunker` 据此门控并在未命中时输出「qa 预设未识别为问答形态，已回落通用分块策略」告警；音视频在扩展名校验前特判返回 `不支持音/视频格式`；`limits` 端点经 `IDocumentTextExtractor.SupportedExtensions` 自动下发 html/jsonl 与 `DocumentMediaFormats.All`。正则字面量已聚合到 `HtmlTagStripPatterns`（Comment/Attribute），消除与 `MimeHtmlPatterns`/`EpubFormatExtractor` 的跨文件重复。

### FR-KB-07　多模态块落地（MediaRefs）

**需求**：将 `MediaRefsEnabled` 从「默认关」推进到「按库开关、默认开」或「默认关但具备完整可用链路」（二选一由产品定，本方案要求至少链路可验证）：

1. 打通 `MediaRefExtractor` → `IndexAttachmentProcessor` → `AiKnowledgeMediaRefBinder` → chunk `media_refs_json`（UTF-16 偏移锚点 + OSS 缩略图键）。
2. 图片经视觉模型生成的描述文本进入**关键词通道**，不作为可引用正文（沿用占位块引用排除规则）。
3. 缩略图失败只留原图引用并写注记，不阻断索引；媒体访问鉴权复用现有 OSS 规则。

**验收**：图片可作为独立候选在召回结果中出现；其 AI 描述不出现在引用正文；删除文档时媒体引用级联清理。

**实施回填（2026-12-26，Phase 3c 已完成）**：采取「默认关但链路完整可验证」口径（保持 `Ai:Rag:MediaRefsEnabled=false`，避免默认增加视觉调用成本）。链路缺口已补齐并测试收口：① `PdfRegionSemanticDescriber` 解除与 `RegionDescriptionEnabled` 的隐式耦合——仅开 `MediaRefsEnabled` 也会产出图形裁剪图且不开启视觉会话（原实现会静默拿不到任何媒体载荷）；② 新增 `DocumentSection.MediaSourceOssId`，`MediaRefExtractor` 以片段自带对象优先、回落文档源对象，图片型附件（`image/*` 或 `.png/.jpg/...` 扩展名）由 `IndexAttachmentProcessor` 合成「附件：{文件名}」图形片段并入索引，成为可独立召回的候选；③ `Downscale` 对未带尺寸的载荷按解码结果重编码 PNG，保证缩略图对象后缀/MIME 一致；④ 召回读模型 `ListReadyCitationRowsAsync` 回表 `media_refs_json`，预览项新增 `AiKnowledgePreviewMedia`（源对象/页码/UTF-16 锚点/缩略图对象），非法列值按无媒体降级不阻断预览；⑤ 知识库级删除经 `ListKnowledgeMediaOssIdsAsync` 级联清理全部文档（含逻辑删除历史文档）的附件与缩略图对象，元数据无法解析的文档不再静默漏删——随附未解析清单并由删除端写告警日志待人工核对。AI 区域描述仍只进关键词通道：占位块引用排除沿用既有规则（空正文不作为引用）。

### FR-KB-08　可观测性与诊断闭环

**需求**：`GET ai/knowledge/ops/status` 与文档/库诊断增字段：

- `tokenizer_mode`（real/fallback/asset_missing）；
- `vector_provider` + `vector_index_type`（hnsw/exact）+ `hnsw_skipped_reason`；
- `parse_profile_requested` / `parse_profile_effective`（含降级原因）；
- `chunking_fallback`（如 semantic→recursive 及原因）；
- `embedding_degraded_blocks`（置空/截断块数）；
- `keyword_channel_fallback` 计数；
- 绑定管线的库展示 `pipeline_id/version/hash`；
- `RetrievalTrace` 接入上述字段（已有骨架，默认 NoOp，预览可开）。

**验收**：任意一次索引与召回都能在 trace/诊断中定位「为什么不是最优路径」；上述字段在演示环境可截图留档。

**实施回填（2026-12-26，Phase 4 已完成）**：按「配置态 / 文档态 / 请求态」三层落地，避免把运行期事实塞进配置快照。① 配置态 `GET ai/knowledge/ops/status` 新增 `tokenizerFallbackCount` / `embeddingDegradedBlocks` / `chunkingFallbackCount` 三个进程内累计（重启清零），与 Meter `indexing.tokenizer.fallback.count`(reason) / `indexing.embedding.degraded_blocks.count`(reason) / `indexing.chunking.fallback.count`(reason) 同一事实源；连同既有 `provider` / `vectorIndexType` / `hnswSkippedReason` / `parseProfile` / 外部档可用性 / `keywordSearchCount` / `keywordLikeFallbackCount` / `keywordFallbackRate` / 可见分段规模与迁移建议，覆盖 token 计数、嵌入降级、切块回退、向量形态四条线。② 文档态队列行 `requestedParseProfile` / `parseProfile` / `degradedReasons`（含 `tokenizer_fallback=heuristic|asset_missing`、`chunking_fallback=...`）与 `last_run_id`，保证单次索引的降级原因与请求/生效双档可追溯。③ 请求态 `IRetrievalTraceSink` 新增 `SetIndexDiagnostics`：预览 trace 输出本次实际命中的 `vectorProvider` / `vectorIndexType` / `hnswSkippedReason`（仅 IncludeTrace=true 时向实现 `IVectorIndexInspector` 的适配器查询，生产链路零开销），叠加既有通道 fallback reason（关键词 LIKE 回退/超时、占位块过滤）、阶段进出数、粗排池与 KNN 二段明细。管线身份在工作台库列表 `ActivePipelineVersionId/Name/Kind/Hash` 与分段行 `PipelineVersionId` 闭环。已附用例：嵌入置空按原因累计、切块回退计数、ops/status 静态值一致性、预览 trace 索引形态回显。

### FR-KB-09　评测基线与回归门禁

**需求**：复用 `AiEvalService`/`SysAiEvalSet/Case/Run`：

1. 样本集随仓库版本化（建议 `backend/modules/AiOrchestration/samples/*.jsonl`，字段 `{id, question, expectedChunkIds[], expectedDocIds[], tags[]}`），首版 ≥ 30 条，覆盖单库直查、多库融合、无命中、多跳/长查询四类；
2. 首次运行写入 `baseline.json`；每次涉及召回/分块/融合的改动必须输出 diff（命中率、引用准确率、误挂率、P95 延迟），人工签核后方可合入；
3. 不接入 CI 的外部服务依赖（RAGFlow 基线以手工录入参考值形式存在于 `samples/README.md`）。

**验收**：baseline 可复现；回归 diff 脚本化；本方案各项能力上线均有对应样本与数字结论。

**实施回填（2026-12-26，Phase 4 已完成）**：评测基座升级为可复现的回归门禁，替代「口头承诺指标没退步」。① `RecallEvaluationTests` 在基线断言前把本轮指标落盘到 `backend/artifacts/recall/current.json`，RRF 回退路径单独 `current-rrf.json`；性能用例落 `current-perf.json`（TopK=5 扫描与粗排池双口径 P95）。制品目录不入库，`Fixtures/*.json` baseline 仍是唯一版本化事实源。② 新增 `tools/recall-eval.ps1`：设置 `MUDADMIN_RECALL_EVAL=1`（`-Perf` 追加 `MUDADMIN_PERF_EVAL=1`）执行带基线断言的评测，读取 baseline 与 current 生成 `artifacts/recall/latest-diff.md`（Recall@1/@3/@5、MRR、引用准确率、误挂率、样本数对照；性能按 25% 环境噪声容差判定），任一指标劣化或 P95 超阈值即非零退出；脚本不自动改写基线，只允许人工上调（棘轮）。③ `modules/AiOrchestration/samples/README.md` 补充门禁用法、diff 报告模板与人工签核流程（指标名 + 旧值→新值 + 样本/语料变更）。本轮实测：默认融合与 RRF 六项指标全部持平，TopK=5 扫描 P95 727.782ms、粗排池 737.418ms（基线 792.899 / 779.591，阈值 ×1.25 = 991.124 / 974.489），`recall-eval.ps1` 与 `-Perf` 均 exit 0。

### FR-KB-10　Agentic 检索与知识编译对齐验收（不重复设计）

**需求**：按 PRD-35 FR-D/FR-E 既定方案，对本方案涉及的能力做验收对齐：

1. `AgenticRetrievalEnabled=true` 时，多轮工具调用（grep_chunks / search_bm25_chunks / search_semantic_chunks / list_chunks / navigate_tree / navigate_structure）在预算内完成，且每轮复用同一可见性目标集合（禁止跨轮扩大权限面）；
2. Compile 的 Wiki/Graph/Ontology 开关与产物可见性、引用回库校验符合既有规则；
3. Claim Filter 的删除比例护栏（>30% 回退）与用量计量有效。

**验收**：以评测集中多跳样本的命中率与引用准确率作为收益闸门；未达标保持默认关闭。

**实施回填（2026-12-26，Phase 5 已完成）**：三项机制对齐验收通过，收益实测不足，默认开关维持关闭；结论「有条件通过」，详见《AI知识库-高阶能力对齐验收记录.md》。① **命名勘误**：条目中 `search_bm25_chunks` / `search_semantic_chunks` / `list_chunks` / `navigate_structure` 在代码中不存在，实际工具契约为 `search_knowledge` / `read_chunk` / `list_documents` / `grep_chunks` / `search_metadata` / `navigate_tree` / `graph_explore` / `traverse_ontology`（BM25 关键词通道并入 `search_knowledge`/`grep_chunks`，语义检索即向量通道，结构导航由 `navigate_tree` 承担），已按能力等价逐条核对。② **Agentic 预算与权限不变式**：轮次 = min(`AgenticMaxRounds`, `MaxCallsPerTurn`)，叠加墙钟与字符上限，每次工具调用入口校验；每轮仍经 `RetrievalTargetPreparer.ApplyVisibilityAsync(ReadBit)` 重新取交集、绑定外 `knowledgeId` 被拒——不存在跨轮扩大权限面路径；定向用例 64 + 25 通过。③ **Compile 产物可见性与引用回库**：结构树/图谱读取均先 ReadBit 校验，图谱证据经可见性谓词过滤并计 `ScopeViolationCount`；`AiCitationBinder` 三表 join 校验 chunk + 库可见 + Ready + Enabled，越界 marker 删除；用例 43 通过。④ **Claim Filter 护栏与计量**：总开关 false、Warning 档，阈值 0.5 / 回落 0.8 / 下限 0.2 / 删除比例护栏 30% / 超时 30s，超限整答案回退 `removal_guard`；判定按 `Scene=ClaimReview` 记 `sys_ai_usage`（当前无专用 meter）；用例 13 通过。⑤ **收益闸门**：多跳对照（未开启图谱/Agentic、代理向量）10 条可答样本 Recall@1 0.9 / @3 1.0 / @5 1.0、MRR 0.95、引用准确率 0.28、误挂率 0（`backend/artifacts/recall/current-multihop.json`）；图谱收益双闸与三阈值（0.2 / 0.1 / 0.6）机制经 `AiGraphBenefitEvalTests` 6 例验证，但 PRD-35 留档无真实运行数字，Agentic 增益与构建成本同样缺真实模型实测。故 `AgenticRetrievalEnabled` / `ClaimFilterEnabled` / `Compile:GraphEnabled` / `Compile:OntologyEnabled` 保持默认关闭，`Compile:Enabled` / `WikiSummaryEnabled` 维持现状。

**复验修订（2026-12-27）**：初验后复验发现 9 项实现/文档偏差并全部修复、补测——①② 中「每轮绑定集合」原仅覆盖检索入口，`read_chunk`/`navigate_tree` 曾按用户可见性直读绑定外库，现只读端口与结构查询均按 `allowedKnowledgeIds` 收敛（空绑定拒绝）；③ 中通用知识库更新曾静默清除图谱/本体覆盖且不重编、编译设置端点忽略并发冲突、图谱读取未校验库 `Enabled`，现开关仅经编译设置端点写入并 force 重编、并发冲突显式报错、停用库统一 `not_compiled`；④ 中 Claim Filter 成功计量原记 0/0 token、Warning 提示先于引用绑定追加、相关参数缺启动期校验，现按结构化调用真实用量归因、提示在归因后追加、取值域纳入一致性校验；另前端检索轮次识别补齐 5 个导航类固定阶段文案。全文与证据见《AI知识库-高阶能力对齐验收记录》第 8 节。

---

## 5. 架构约束与设计决策

1. **分层与归属**：tokenizer/嵌入资产、外部解析、媒体抽取适配器继续放在 `MudAdmin.Documents` / `Infrastructure.Abstractions` 端口 + 适配器；模块 Core 只依赖 SharedKernel / Api.Contracts / Infrastructure.Abstractions；ArchTests 白名单维持，新增包必须登记。
2. **配置单事实源**：所有新旋钮进 `AiRagOptions` + `appsettings.Shared.json` + `config.manifest.json`，启动期校验取值域（如 `CoarseTopK ≥ TopK`、overlap 双护栏）；管线绑定后库级切块字段失效。
3. **digest 与重建**：在 v5 基础上递增到 **v6** + 既有 `RebuildAllAiKnowledgeIndexesCommand`（补齐管理端入口）；旧目标由墓碑与新 digest 自然淘汰，不双读。
4. **算法可溯源**：移植处在文件头标注「对应上游：RAGFlow <路径>，Apache-2.0」，并在附录登记。
5. **默认姿态**：DSL 解释器白名单、无任意代码执行；外部解析默认 local、失败必回落；Agentic/Claim 默认关闭；MMR/LostInTheMiddle 默认关闭但保留。
6. **测试与门禁**：每个工作包必须带定向单测；`./tools/gate.ps1` 全绿；评测基线 diff 人工签核。

---

## 6. 数据模型变更（CodeFirst，无手写 DDL）

| 表 | 变更 | 说明 |
|---|---|---|
| `ai_knowledge` | 新增 `active_pipeline_version_id`（可空；库级唯一 active 绑定） | FR-KB-03 单事实源裁决的落点；未绑定 = 沿用库级切块字段 |
| `ai_knowledge_document` | **新增 `requested_parse_profile`**（记录用户请求档）；现有 `parse_profile` 语义收窄为「实际生效档」（当前代码在 `IndexDocumentPreparer.cs:67` 直接回写，请求值会丢失）；复用 `last_run_id`、`degraded_reasons` | 支撑 BUG-02/FR-KB-08 的 requested/effective 双档口径 |
| `ai_knowledge_chunk` | `source_kind`（auto/manual/dsl）、`media_refs_json`、`pipeline_version_id` **均已存在**；**仅新增** `embedding_input_json` | 人工块与媒体已备好载体，本期补 embedding 输入审计 |
| `ai_knowledge_chunk_pipeline`（新） | 库级管线：种类、快照/DSL、版本号、哈希、启用态、审计列全集 | FR-KB-03；映射显式声明（漏配启动即失败）；库级唯一 active 绑定由 `ai_knowledge.active_pipeline_version_id` 表达 |
| `sys_ai_synonym`（新，可选） | 词项、同义词集、语言、启用态 | FR-KB-05 中文同义扩展 |
| 评测样本（仓库文件，非表） | `samples/*.jsonl` + `baseline.json` | FR-KB-09 |

新增表必须含基类审计列全集（ArchTests 会红）；JSON 字段统一 `JsonDefaults.Storage` 往返。

### 6.1 实施回填（2026-12-26，Phase 1）

`ai_knowledge_chunk_pipeline` 实际列序与约束见 `AiKnowledgeEntityMappings.cs:415-440`：`id`（主键、非自增）、`knowledge_id`、`name`、`kind`（template/dsl）、`template_snapshot_json`、`dsl_json`、`pipeline_version`、`enabled`、`pipeline_hash`（SHA-256 hex），加审计列 `create_dept/create_by/create_time/update_by/update_time/del_flag/version`；唯一索引 `uk_ai_knowledge_chunk_pipeline_version(knowledge_id,pipeline_version)`，普通索引 `idx_ai_knowledge_chunk_pipeline_knowledge(knowledge_id)`。库级 active 绑定落在 `ai_knowledge.active_pipeline_version_id`（映射 `Position(35)`，可空），实体方法 `BindActivePipeline/UnbindActivePipeline` 幂等返回是否变化。

`ai_knowledge_document.manual_boundaries_json` 已落列（`MaxManualBoundariesLength=8_000`，映射 `Position(51)`），`requested_parse_profile` 已落列（`Position(50)`，与生效档 `parse_profile` 分离）。`ai_knowledge_chunk.embedding_input_json` 属 Phase 2，当前未落列；`source_kind`/`media_refs_json`/`pipeline_version_id` 为既有列，本期仅补语义。

单事实源裁决在 digest 与切块两处同口径：绑定后 `IndexDigest.DocumentChunkInputs` 携带 `PipelineVersionId/PipelineHash/ManualBoundariesHash`，库级 `ChunkTargetChars/Overlap/Preset/...` 在摘要中统一中和；人工边界指纹空值归一化为 `NoProofreadHash`（`"none"`），使调用方传 `null` 与显式 `"none"` 产出同一摘要，避免出现第二套口径。

---

## 7. 分阶段实施计划

> 每阶段收口标准：Core 构建 0 警告 0 错误；`./tools/gate.ps1` 全绿；涉及配置键双向校验通过；评测 diff 有人工签核。

### Phase 0　定稿与基线

- 本方案评审通过（见 §10）；BUG-01 决策已定稿为 A；
- 评测基座已存在：`tests/MudAdmin.Modules.AiKnowledge.Tests/Retrieval/Fixtures/recall-baseline.json` 与 `recall-dataset.csv`、`RecallEvaluationTests`。本期在其上扩展为 FR-KB-09 的 `samples/*.jsonl`（≥30 条）与 baseline，并把 `MudAdmin.Modules.AiOrchestration` 纳入 `tools/coverage-thresholds.json`；
- 输出现状基线：召回命中率/引用准确率/误挂率/P95 四项入库（P95 以带 `Category=Performance` 的基准测试产出）。

### Phase 1　P0 缺陷修复与 BUG-01 承载

- **FR-KB-03（管线表/绑定/白名单解释器）与 FR-KB-04（manual）前移至本期**：BUG-01 决策为 A，若仍把二者留在 Phase 2，BUG-01 在 Phase 1 无法关闭，P0 缺陷清单会出现「已评审但未闭环」的空档。前移后一次性交付，不保留双轨。
- BUG-02（宿主统一装配 + requested/effective 双档落库）、BUG-03（降级进诊断/配置告警）、BUG-06（取消裸 marker 归一化并强化 prompt）、BUG-07（HNSW 维度感知进 ops/status）；
- 首批诊断字段（FR-KB-08）：`requested_parse_profile`/`parse_profile`、`chunking_fallback`、`vector_index_type`/`hnsw_skipped_reason`、`pipeline_id/version/hash`；
- 交付：BUG-01~03、06、07 复现用例全绿；DSL 与 manual 可完成索引并召回。

> **实施状态（2026-12-26）**：FR-KB-03/FR-KB-04 已交付（表/绑定/白名单 DSL/manual 物化 + 设置端端点 + 单事实源裁决，详见 §6.1 与 FR-KB-03/04 回填），BUG-01 随 `manual`/`dsl` 预设可用而关闭；digest 已升至 v6。BUG-02/03/06/07 均已修复并附复现用例（宿主装配门禁、请求/生效双档、切块降级注记、裸引用取消、HNSW 维度感知进 ops/status）。AIKnowledge 测试工程 net10.0/net11.0 各 920 通过 / 4 跳过 / 0 失败；架构门禁含新增宿主装配校验。

### Phase 2　能力基座（tokenizer / embedding_input / digest v6）

- FR-KB-01（tokenizer 资产 + 1→0.75→0.5→0.25→0.125 比例截断阶梯）、FR-KB-02（`embedding_input_json` + digest v6 + 全量重建管理端入口）；
- BUG-04（tokenizer fallback 可见）、BUG-05（占位块降权/`filter_empty`）收口；
- 交付：digest v6 全量重建可执行且幂等；超窗输入不整批失败；裁剪次数与终版窗口可在 trace 查看。

### Phase 3　检索与解析增强

- FR-KB-05（IDF/rank_feature/同义词）、FR-KB-06（HTML/JSONL/QA 门控/音视频文案）、FR-KB-07（多模态）；
- BUG-08、BUG-09；
- 交付：评测 diff 显示召回/引用指标不劣于 baseline；媒体块用例通过。

> **实施状态（2026-12-26）**：FR-KB-05（词法 IDF 加性项、`RankFeature.Boost` 单一口径、`sys_ai_synonym` 中文同义扩展）、FR-KB-06（html/jsonl 抽取、docx/pdf 的 QA 预设按内容生效与明确提示、音视频拒绝文案精确化）、FR-KB-07（MediaRefs 媒体引用 + OSS 缩略图键 + AI 描述仅进关键词通道）均已交付并附用例。BUG-08/BUG-09 修复完成（详见各自回填）：规模阈值告警与 ops/status 迁移建议、双口径扫描 P95 守护、term 上限可配与 pg_trgm 分批 OR 合并去重、LIKE 回退超时/计数/trace、回退触发率诊断。AIKnowledge 测试工程 net10.0：973 通过 / 4 跳过 / 0 失败；性能基线 `perf-baseline.json` 已升级双口径并通过。

### Phase 4　可观测性与验收闭环

- FR-KB-08 全量字段接入 trace 与 ops/status；
- FR-KB-09 回归门禁固化（diff 报告模板、签核流程）；
- 交付：任意索引/召回可定位降级原因；门禁文档化。

> **实施状态（2026-12-26）**：FR-KB-08 全量字段已按配置态/文档态/请求态三层闭环（详见 FR-KB-08 回填）；FR-KB-09 回归门禁固化完成，`tools/recall-eval.ps1` 与 `-Perf` 均通过且报告模板、签核流程已写入 samples/README.md（详见 FR-KB-09 回填）。AIKnowledge 测试工程 net10.0：975 通过 / 4 跳过 / 0 失败。

### Phase 5　高阶能力对齐验收

- FR-KB-10：Agentic 多轮检索预算与权限不变式、Compile 产物、Claim Filter 护栏；
- 收益闸门评估（多跳样本命中率、Agentic 增益、构建成本），决定默认开关姿态；
- 交付：验收记录（可参考《PRD-33-Agentic检索实施与验收记录》格式）。

> **实施状态（2026-12-26）**：FR-KB-10 三项机制对齐验收通过（详见 FR-KB-10 回填与《AI知识库-高阶能力对齐验收记录.md》）；多跳对照与收益闸门机制齐备但缺真实模型实测，默认开关维持关闭。定向测试：UnitTests Agentic/Claim 相关 64 通过、AiTurnEngine 25 通过、AIKnowledge 编译/引用/导航 43 通过、AiOrchestration 图谱收益闸门 6 通过；`tools/recall-eval.ps1`（含 `-Perf`）exit 0。交付前 `backend/tools/gate.ps1 -Profile Full` 已全绿：9 个测试工程 0 失败（含 AiKnowledge 975 通过 / 5 跳过），跨套件合并行覆盖 68.2% 达标，GenCompileSmoke 通过。

### 工作包与影响文件速查

| 工作包 | 内容 | 主要落点 |
|---|---|---|
| WP1 缺陷修复 | BUG-01~07 | `Application/Chunking/*`、`IndexDocumentPreparer`、`AiCitationBinder`、`PgVectorVectorStore`、`AiOptions` |
| WP2 诊断字段 | FR-KB-08 | `ReadModels/AiKnowledgeOpsQueryHandlers.cs`、`Retrieval/IRetrievalTraceSink.cs`、`Dtos/AiKnowledgeOpsDtos.cs` |
| WP3 tokenizer/截断 | FR-KB-01 | `Infrastructure.Abstractions/Text/*`、`Indexing/Stages/IndexEmbeddingService.cs`、`Domain/System/SysAiModel.cs` |
| WP4 embedding_input/digest v6 | FR-KB-02 | `Domain/AiKnowledgeChunk.cs`、`Persistence/AiKnowledgeEntityMappings.cs`、`Indexing/IndexDigest.cs`、`Commands/AiKnowledgeOpsCommands.cs` |
| WP5 DSL/管线/manual | FR-KB-03/04 | `Application/Chunking/*`（新增 interpreter/validator）、`Application/Ports`、`Persistence/Stores`、`Domain/AiKnowledgeChunkPipeline.cs` |
| WP6 词法增强 | FR-KB-05 | `Application/Retrieval/AiKeywordScorer.cs`（新）、`Persistence/Search/*`、`Retrieval/Stages/AiKnowledgeFusionProcessor.cs` |
| WP7 格式与 QA | FR-KB-06 | `MudAdmin.Documents/Extraction/Formats/*`、`Application/Chunking/QaChunkParser.cs`、`DocumentExtractionDispatcher.cs` |
| WP8 多模态 | FR-KB-07 | `Indexing/Stages/IndexAttachmentProcessor.cs`、`AiKnowledgeMediaRefBinder.cs`、`MediaRefExtractor` 注册条件 |
| WP9 评测闭环 | FR-KB-09 | `modules/AiOrchestration/samples/*`、`Runtime/AiEvalService.cs` |
| WP10 高阶验收 | FR-KB-10 | `MudAdmin.Ai/Chat/Turns/*`、`Tools/Sources/*`、`Application/Compile/*` |

---

## 8. 验收标准汇总

1. **缺陷**：BUG-01~09 各有复现用例与修复验证；P0 全部关闭，P1 关闭或经评审接受。
2. **tokenizer**：真实分词资产可加载并按模型卡选择；超窗输入按 1→0.75→0.5→0.25→0.125 阶梯重试，不整批失败；fallback 在 trace 可见。
3. **embedding_input**：每个块的向量输入可追溯；digest v6 与全量重建幂等；旧分段全部淘汰。
4. **DSL/manual**：非法 DSL 被拒；绑定管线后库级切块参数失效；人工块坐标契约与 DSL 共用同一校验器。
5. **词法通道**：IDF/tsim 可复算并在 trace 展示；同义词维护可用；召回率不劣于 baseline。
6. **格式**：html/jsonl 可索引召回；docx/pdf 的 qa 预设按内容生效或明确提示；音视频拒绝文案精确。
7. **多模态**：图片可作为独立候选召回；AI 描述不进引用正文；媒体引用随文档级联清理。
8. **可观测**：配置态（ops/status）、文档态（诊断行/降级原因）与请求态（trace）分层覆盖 tokenizer/索引类型/解析档/降级原因/管线版本，任意一次索引与召回可定位「为什么不是最优路径」。
9. **评测**：baseline 与回归 diff 可复现，命中率、引用准确率、误挂率、P95 四项有数字结论。
10. **门禁**：`./tools/gate.ps1` 全绿；ArchTests 无新增违规；新增包/表/配置键均有登记。

---

## 9. 风险与对策

| 风险 | 对策 |
|---|---|
| 一步到位重构引入回归 | 分阶段 + 评测 baseline diff + digest 全量重建 + 灰度开关（默认关项保持关） |
| tokenizer 资产体积与分发 | 资产随模型目录按需下发；缺失时显式拒绝该模型嵌入并告警，不用启发式静默替代 |
| 外部解析依赖网络 | 默认 local；失败必回落并记录 effective profile；出站白名单 |
| DSL 注入 | 白名单闭集 + 静态校验 + 步数上限 + 无 I/O 纯函数解释器 |
| Agentic/编译成本高 | 默认关闭 + 预算硬上限 + 按库/智能体开关 + 收益闸门决定默认姿态 |
| 分离部署行为不一致 | 统一执行端装配；无消息传输时按 60s 兜底并在运维手册注明（沿用 PRD-RAG-01 结论） |
| 词法通道改造影响性能 | 先在 SQLite/Postgres 小库验证 P95；term 分批与超时；必要时回退旧计数分（配置开关） |

---

## 10. 评审结论（2026-12-26，四视角）

> 评审方式：逐条比对方案断言与当前代码（含宿主装配、映射、配置、前端、评测基座）。下列「事实修正」为评审副产物，已回填到对应章节。

### 10.1 产品经理视角

**问题真实性**：BUG-01~09 均可在代码中定位，非臆测。但两点定性需修正：

- BUG-01 的入口目前只在 API 契约层——前端 `library/knowledge-form/fields.ts` 的预设下拉只有 paper/laws/table/presentation/one/qa 六项，并未暴露 `manual`/`dsl`。因此「用户可选中后必失败」在当前 UI 不成立，真实风险是「API 接受非法预设 + 未来开放即炸」。仍属 P0，因为预设常量已进入领域字典且管理端API可写入。
- BUG-07/08 是「性能退化不可感知」，不影响正确性，维持 P1/P2 合理。

**方案必要性**：FR-KB-01/02/03/04 必要；FR-KB-05 中 IDF 与同义词必要，但 rank_feature 已完成，属重复立项；FR-KB-07 多模态链路骨架已存在（`MediaRefExtractor`/`AiKnowledgeMediaRefBinder`/`IndexAttachmentProcessor`），只需按库开关与验收，不需要从零实现。

**业务逻辑完整性**：缺失三处闭环——① 解析请求档被生效档覆盖，用户无法追溯「我配了什么、实际用了什么」；② 语义分块降级只进日志，库/文档维度不可见；③ 外部解析在 Worker 执行端静默降级（见 BUG-02）。三者均已纳入 Phase 1。

**是否最优解**：在「未发布、允许一步到位」前提下，A 方案（实现 DSL/manual）优于 B（隐藏）。B 会把契约缺陷留在 API 层，且 DSL/manual 是后续所有切块能力的载体，隐藏等于推迟而非消除。

### 10.2 系统架构师视角

**前后端闭环**：方案描述的字段/端点均能落到既有分层——诊断配置态走 `AiKnowledgeOpsStatusVo`，文档态走 `AiKnowledgeDocument`/读模型，请求态走 `IRetrievalTraceSink`。不存在跨层强耦合。

**架构合理性**：三点需修正后实施：

1. **digest 版本**：代码已是 `DigestSchemaVersion=5`（v5 纳入了人工校对载荷指纹，`IndexDigest.cs:33`），另有 `ChunkKernelVersion=3`、`DocumentExtractionPipeline.Version`。方案通篇「升版 v3」是旧口径，照做会版本回退。定稿：**递增到 v6**，且 `FileNameEmbdWeight`、`embedding_model_key` 已在 v5 中，不得重复登记。
2. **单事实源落点**：管线绑定需要 `ai_knowledge.active_pipeline_version_id`，方案原文未写该列；库级唯一 active 绑定由此列表达，否则裁决无载体。
3. **端口归属**：`OutboundPolicyGuard` 在 `MudAdmin.SharedKernel/Security/`，不在 `MudAdmin.Documents/Parsing/External/`；宿主名是 `MudAdmin.AIWorker`（大写 AI）。已在附录修正。

**兼容性**：新增表必须带基类审计列全集（`AuditableEntity`/`ConcurrencyEntity`），JSON 统一 `JsonDefaults.Storage`；新增第三方包只需中央包管理 + `InfrastructureBoundaryTests` 白名单登记。`Microsoft.ML.Tokenizers` 3.0.0 已就绪且宿主白名单已登记，FR-KB-01 无新增包阻力。

### 10.3 高级程序员视角（重复与冗余排查）

- **rank_feature 重复立项**：`Retrieval/RankFeature.cs` 已实现四权重并由后处理管线消费，FR-KB-05 只接入 IDF 加性项，禁止新建第二套提权链。
- **重建命令重复**：`RebuildAllAiKnowledgeIndexesCommand` 已存在，FR-KB-02 只补管理端入口与幂等用例。
- **诊断机制复用**：`SemanticSource` 已能标识占位块，BUG-05 直接复用，不新增 `source=semantic_placeholder` 字段；降级原因优先复用 `AiKnowledgeDocument.DegradedReasons` 与 `AiKnowledgeMetrics` 既有计数器，避免每个缺陷各造一套埋点。
- **BUG-02 与既有回落重叠**：`ResolveExtractionAsync` 已实现未装配→local + 注记，不需要再写一套「能力探测」，只需保留 requested 值并区分「未装配/调用失败」两类原因。
- **命名冲突**：`DocumentExtractionPipeline.Version`（文档抽取管线）与新增切块 DSL 管线版本是两件事，实体/字段命名须显式区分（`chunk_pipeline_*`），避免 digest 误用。

### 10.4 质量保障视角

**可落地性**：每个工作包均可给出定向单测，且仓库已有 SQLite 内存库测试基座（`Testing/TestSqliteDatabase`、`AiKnowledgeComposition`）与召回评测夹具（`Fixtures/recall-baseline.json`、`RecallEvaluationTests`）。方案所需的「复现用例全绿」可实现。

**缺口与补充**：

1. `samples/` 目录与评测样本集当前**不存在**，FR-KB-09 需从零建立；首版 ≥30 条按四类场景组织。
2. `MudAdmin.Modules.AiOrchestration` 未纳入 `tools/coverage-thresholds.json`，评测模块不受行覆盖率门禁；本期补录。
3. BUG-07/08 的 P95 结论需要可重复的性能用例：建议新增 `Category=Performance` 的基准测试（BuiltIn 10万 chunk 扫描 P95、PgVector 3072 维 exact 扫描 P95），否则「P95 不劣化」只能口头承诺。
4. 门禁 `./tools/gate.ps1` Fast 档默认不采集覆盖率，交付前需至少跑一次 `-Coverage` 或 Full，确认新增代码不跌破棘轮阈值。

### 10.5 评审后的实施决策台账

| # | 决策 | 结论 |
|---|---|---|
| D1 | BUG-01 采用 A 方案 | DSL 管线 + manual 前移至 Phase 1 一并交付，不保留隐藏态 |
| D2 | digest 版本 | v5 → **v6**，禁止回退；已存在输入不重复登记 |
| D3 | tokenizer fallback | 允许显式 fallback，必须可见（mode + 指标 + 诊断），禁止静默 |
| D4 | 占位块 | 复用 `SemanticSource`，新增 `filter_empty` 开关与占比护栏 |
| D5 | 裸 `[n]` 引用 | 一步到位取消裸归一化，仅认 `[ID:n]`，prompt 侧强化 |
| D6 | rank_feature | 沿用既有实现，仅接入 IDF 加性项 |
| D7 | 重建命令 | 沿用既有命令，补管理端入口与幂等验证 |
| D8 | 评测 | 以现有 recall 夹具为基座扩展 `samples/*.jsonl`，补 Performance 用例 |

### 10.6 与代码现状不符的事实修正清单（已回填正文）

| 原文表述 | 实际 | 处理 |
|---|---|---|
| digest 升版 v3 | 已是 v5（另有 ChunkKernelVersion=3） | 全文改 v6 |
| 分块预设「扩到 12 种未落地」 | 12 个常量已存在，manual/dsl 不可用 | 改为「部分」并说明 |
| rank_feature 未落地 | 已实现 | FR-KB-05 改为归一来源 |
| `effective_parse_profile` 新增列 | 现有 `parse_profile` 被生效值覆盖，请求值丢失 | 改为新增 `requested_parse_profile` |
| 宿主 `MudAdmin.AiWorker` | `MudAdmin.AIWorker` | 已改 |
| `OutboundPolicyGuard` 在 Documents | 在 SharedKernel/Security | 已改 |
| 评测 samples 目录 | 不存在 | Phase 0 明示新建 |
| `RebuildAll...Command` 待建 | 已存在 | 改为补入口 |

---

## 附录 A：关键证据索引

- 预设拒绝：`backend/modules/AIKnowledge/Core/Application/Chunking/KnowledgeChunker.cs:42-47,162-163`
- QA 门控：`KnowledgeChunker.cs:58-79,212-214`
- 语义回退：`Application/Chunking/SemanticChunkingStrategy.cs`；`KnowledgeChunker.cs:129-130`
- 区域占位块：`Application/Chunking/RegionSemanticApplier.cs:8-10,29-39,61-65,89-92`
- 引用归一化：`Application/Retrieval/AiCitationBinder.cs`（`NormalizeBareMarkers`）；`SharedKernel/Utils/ValidationPatterns.cs:89-90`
- tokenizer：`framework/MudAdmin.Infrastructure.Abstractions/Text/TokenCounter.cs:9,33-35,71-73`
- 外部解析装配：`hosts/MudAdmin.Worker/Composition/WorkerCompositionExtensions.cs:53,59`（缺 External/MediaRefs）；`hosts/MudAdmin.Api/Composition/ApiCompositionExtensions.cs:91,102,104,107`；`hosts/MudAdmin.AIWorker/Program.cs:64,70,72,75`；出站白名单 `MudAdmin.SharedKernel/Security/OutboundPolicyGuard.cs:14`
- 格式：`framework/MudAdmin.Documents/Extraction/Formats/PlainTextFormatExtractor.cs:12-14`；`Extraction/DocumentExtractionDispatcher.cs:22,48,57`
- 管线列：`Persistence/AiKnowledgeEntityMappings.cs:208`（`PipelineVersionId`）；全仓无 `ai_knowledge_chunk_pipeline`
- 向量库：`Persistence/VectorStores/BuiltInVectorStore.cs:16-17,116-121`；`PgVectorVectorStore.cs:21,105,165-187,312-317`
- 配置默认：`framework/MudAdmin.SharedKernel/Options/AiOptions.cs:369,372,424,426,429,468,473-477,485,488,524,530,535,554,578-591,613,686-687,708-720,728-729`

## 附录 B：与既有文档的关系

| 文档 | 关系 |
|---|---|
| 《RAG能力完善方案（PRD-RAG-01）》 | 已完成部分不重复；本方案承接其 FR-B.2/B.3/B.4（管线/DSL/manual）的**未落地部分**，并对其 FR-D/E 的验收口径做补充 |
| 《PRD-35-AI智能体与RAG高阶能力增强方案》 | Agentic/GraphRAG/Compile 的设计与排期以其为准，本方案仅列验收依赖（FR-KB-10） |
| 《AI知识库Core-代码审查报告》 | 其架构级整改（Npgsql 登记、上帝类拆分、长参数收敛）已完成，本方案不再重复；新增缺陷以本方案为准 |
| 《需求说明-06-AI知识库》 | 硬约束（四动作位、停用降级、引用校验、发布阻断、digest 语义、权限下推）继续有效 |

## 附录 C：移植算法登记（Apache-2.0）

| # | 算法/机制 | 上游路径 | 落点 |
|---|---|---|---|
| 1 | OverLimitLadder 超窗比例阶梯 | `internal/entity/models/embed_limit.go` | `IndexEmbeddingService` |
| 2 | tokenizer 资产族（BPE/SPM/WordPiece/datrie） | `internal/tokenizer/*` | `Infrastructure.Abstractions/Text/*` |
| 3 | embedding_input 记录 | `internal/engine/types/chunk_embedding_input.go` | `AiKnowledgeChunk` + 映射 |
| 4 | GeneralChunker 参数语义 / DSL 算子 | `internal/ingestion/component/chunker/general.go`、`internal/parser/chunk/*` | `Application/Chunking/*`（新解释器） |
| 5 | scripted_sim IDF / rank_feature | `internal/service/nlp/retrieval.go` | `AiKeywordScorer` |
| 6 | 同义词扩展 | `internal/service/nlp/synonym.go` | `sys_ai_synonym` + 查询扩展 |
