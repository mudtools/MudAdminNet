# RAG 知识库缺陷修复与能力完善方案

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v1.1（v1.0 经四视角评审 + 代码事实核验后修订） |
| 编制日期 | 2026-12-09 |
| 评审日期 | 2026-12-09（6 组并行只读代码核验，证据为文件 + 行号） |
| 文档定位 | 基于《RagFlow vs MudAdminNet RAG 能力对比分析》的修复与重构实施方案 |
| 适用阶段 | 项目未发布；不兼容旧数据、不保留过渡代码，允许一步到位重构 |
| 目标读者 | 产品经理、后端、前端、测试、架构评审 |
| 关联基线 | `backend/AGENTS.md`、`docs/需求说明-06-AI知识库.md`（**本方案改动须同步修订该文**，见 §5.6）、`docs/PRD/PRD-19-业务应用缺陷修复与能力完善方案-v1.0.md`、RagFlow（D:\Repos\ragflow，Go 原生重写版）核心算法提取结论 |

* * *

## 摘要

> v1.1 修订摘要（详见「零、评审结论与方案修订」）：原 v1.0 的 8 项缺陷中 **BUG-01 不成立**（发布两步已在同一事务内），3 项部分成立、4 项成立；5 个能力方向中 **批量上传 API 与 children 二次细分属重复建设，予以删除**；另补 4 项 v1.0 遗漏的 P0 级连带工作（digest 复用维度、执行端端口装配、需求基线同步、库级字段配套）。

- **缺陷修复（7 项，BUG-01 核验后撤销）**：内置向量库超限检查时机、pg_trgm 短模式失效、`one` 预设无大小护栏、索引失败无告警、引用越界断言滞后（含智能体多库作用域缺口）、删除墓碑无限重试无死信、presentation 无块大小软告警。
- **能力完善（4 个方向）**：入库（进度 / 取消 / 失败通知 / OCR 档位模型化）、分块（QA 分块 / 父子检索隐藏父行 / 标题识别 / 文件名加权）、PDF 图片（视觉转录入库 / 图注合并 / 跨页合并 / 表格 HTML）、召回（加权融合 / VectorOnly / RetrievalByChildren / rank feature / term weighting / 三级降级）、检索展示（引用规范与 provenance 绑定 / 原文定位高亮 / 元数据过滤校验与构造器 / 导出评测）。
- **转译策略**：RagFlow 核心算法按本报告给出的公式与参数直接转译为 C#，不引入其运行时依赖；所有改动收敛在 `MudAdmin.Modules.AiKnowledge`、`MudAdmin.Documents`、`MudAdmin.Ai` 三个既有程序集内，不新增架构层、不新增程序集引用。
- **交付节奏**：迭代 A（缺陷修复 + 入库地基）→ 迭代 B（文档理解增强）→ 迭代 C（检索增强与引用闭环）→ 迭代 D（体验与 P2 收口）；无数据迁移，开发/测试库直接重建。

---

## 零、评审结论与方案修订（v1.1）

### 0.1 评审方法与总体结论

评审方式：把 v1.0 的每条断言（缺陷现象、证据行号、现状描述、落点）拆成核验任务，按代码事实逐条比对，共 6 组只读核验（缺陷 1-4 / 缺陷 5-8 / 入库 / 分块与解析 / 召回与展示 / 工程门禁）。**结论以工作区代码为准，v1.0 中与代码不符的表述已在本版就地修订，并在各条目下以「核验结论」标注。**

| 维度 | 结论 |
| --- | --- |
| 问题真实性 | 8 项缺陷：**1 项不成立**（BUG-01）、**3 项部分成立**（BUG-03 / BUG-05 / BUG-06）、**4 项成立**（BUG-02 / BUG-04 / BUG-07 / BUG-08）。 |
| 方案必要性 | 5 个能力方向中 **2 项整体重复，予以删除**（F1.1 批量上传 API、F2.1 children 二次细分）；**1 项与非目标自相矛盾**（F5.4 评测 vs §1.3），需重新定界。 |
| 业务逻辑完整性 | v1.0 遗漏 4 项连带工作，其中 **digest 复用维度扩展为 P0**（不改会让新分块能力在重索引时错误复用旧分段）。 |
| 架构兼容性 | 3 处硬冲突已给出改法：新建视觉端口与既有 `IPdfPageVisionTranscriber` 重复且分层违规；`chunking_strategy_override` 违反 `ChunkSizingOverride` 既有约定；加权融合推翻 `AiVectorRrf` 的显式设计前提。 |
| 冗余代码 | 6 处字段/能力重复（`question` vs `questions`、`page_no` vs `page`、`chunk_order_int` vs `chunk_no`、新视觉端口 vs 既有端口、批量上传 API vs 既有链路、`pdfjs-dist` vs `@vue-office/pdf`）。 |
| 测试可落地性 | 主体可落地；需补齐 PG Trait、Retriever 纯单测改造成本、真模型用例的资产跳过约定。 |

### 0.2 产品经理视角

**问题真实性**

1. **BUG-01 必须撤销**。v1.0 把它列为"数据一致性级、必须最先修复"，但 `PublishVectorOutboxCommand` 已实现 `ITransactionalCommand`（`Application/AiKnowledgeCommands.cs:481`），由 `TransactionPipelineBehavior` 用 `IUnitOfWork` 包裹；仓储注入 Scoped `IFreeSql` 自动加入当前事务。进程在两步之间崩溃 → 整事务回滚，**不存在**"outbox 已 Succeeded 而文档未更新"的中间态。此外 `ClaimVectorOutboxAsync`（`Persistence/AiKnowledgeRepository.VectorSync.cs:181-187`）已支持 `Upserted` 状态租约过期重入，向量记录 ID 为确定性 `"{targetId}:{chunkId}"`（`:525`），远端 upsert 幂等。按 v1.0 去"修"一个已被事务保证的时序，只会引入无谓的顺序调整风险。
2. **BUG-05 比 v1.0 描述更严重**。索引超限兜底分支（`Persistence/AiKnowledgeRepository.cs:668-681`）不仅没有通知，**连一条日志都没有**（该文件全文仅 `:706-708` 一条关键词回退 Warning）。"用户隔天才发现知识库不可用"成立且低估了排查难度。
3. **BUG-06 的真实风险面比 v1.0 大**。v1.0 只提"库内问答链路"；实际 `MafAiChatClient.cs:1000` 的越界断言仅在 `scope.Kind == AiChatScopeKinds.Knowledge` 生效，**智能体多库作用域（`AiChatScopeKinds.Agent`）完全没有断言**。这条应从"纵深防御缺口"升级为"智能体路径的实质缺口"。
4. **BUG-02 / BUG-04 / BUG-07 / BUG-08 成立**，但 BUG-04 措辞需收敛：现状并非"无任何护栏"，已有 `MaxDocumentBytes`（默认 20MB）入口校验与 `MaxDocumentChars` 抽取截断硬失败；缺的是"产出超大块"这一可预知风险的**前置可见性**。

**方案必要性**

5. **F1.1 批量上传 API 属重复建设，删除**。现状已具备完整的多文件链路：前端 `documents-panel.vue:785-802` 上传控件已带 `multiple`，队列逻辑在 `ai-knowledge/use-document-upload.ts:30-132`（串行 pump、失败保留可重试、成功/失败计数）；文档中心侧已有批量入口 `POST document/batch/knowledge-import`（`Modules.DocumentLibrary/Controllers/DocumentController.cs:325-330`，≤100 篇）。v1.0 的"新增 batch 接口"不仅重复，还与既有批量语义冲突：v1.0 要求"任一失败整体拒绝"，而既有批量命令刻意**不实现** `ITransactionalCommand`、采用"部分成功 + 逐条明细"语义（`Application/AiKnowledgeBatchCommands.cs:10-15,57-89`），需求基线 FR-2.18 也明确"部分成功语义，不做静默吞错"。新增一个语义相反的入口会制造两套口径。
6. **F2.1 children 二次细分属重复建设，删除**。`RecursiveChunkingStrategy.cs:20` 的分隔符序列已含 `。！？；`；父子模式下子块本来就是在父块正文内用当前策略再切（`KnowledgeChunker.cs:144`）。v1.0 描述的"父块按句号再切子块、子块不再 overlap"与现状能力等价。
7. **F5.4 与 §1.3 非目标矛盾**。§1.3 写"不做语料级评测平台（P2 仅提供检索结果导出与人工标注对比的最小能力）"，§4.5.4 却要求"评测集 CRUD + 批量跑 preview + 命中率报表"。二者必须统一：本版按 §1.3 收敛为**仅导出**（复用既有 `IExcelExporter`/`IExportNaming`），不做评测集实体与报表。
8. **F1.2 索引进度 / F1.3 取消 / F3.1 视觉转录 / F5.1 引用绑定 / F4.1 加权融合是真空白**，且都对应明确用户价值（过程可见、可中止、扫描件可用、答案可核查、融合可调），保留。

**业务逻辑完整性**

9. **P0 级遗漏：digest 复用维度未扩展**。`AiKnowledgeIndexer.ComputeIndexDigest`（`:281-300`）已把分块配置、策略/预设、增强开关、元数据 schema、Embedding 模型键、OCR 模式计入摘要。v1.0 新增的 QA 分块、父子隐藏父行模型、OCR 新档位、手动块都会改变分段结果，**若不同步扩展 digest，重索引会命中旧摘要并复用旧分段，新能力静默不生效**。已补入 §5.6 与迭代 A。
10. **需求基线未同步**。本方案至少推翻 `docs/需求说明-06-AI知识库.md` 的 FR-10.3（父子模式 `ParentText` 非空的验收）、FR-12.1（空结果降级口径与 `degraded_retry` trace）、FR-9.9（`ocrMode` 与 `enhancedOcr` 布尔入参）、FR-11.1（`questions` 字段语义）。不修订需求文档会出现"代码与需求基线互相矛盾"的长期隐患。已补入 §5.6。
11. **库级新字段配套未列**。`AiKnowledge` 是 `ConcurrencyEntity`，每个新字段都要配套领域 `ChangeXxx()` 方法、Validator、OpenAPI 基线更新；新增权限码还要同步权限目录与模块安装种子，否则 `ContractTests` 直接红。已补入 §5.2/§5.4。
12. **F1.3 状态机表述有误**。v1.0 把 `Syncing` 写进文档状态机。实际文档状态只有 `Pending/Processing/Ready/Failed`（`Api.Contracts/Ai/AiKnowledgeContracts.cs:12-18`），`Syncing` 属于**独立的向量同步状态列** `vector_sync_status`（`:20-26`，映射 `AiKnowledgeEntityMappings.cs:72`）。取消只需在文档状态上新增 `Cancelled`（「取消中」为 `Processing + CancelRequested` 派生态，不落库），不触碰向量同步状态。

### 0.3 系统架构师视角

**前后端逻辑闭环**

13. **视觉转录在执行端不可解析（v1.0 未识别，阻断级）**。索引跑在 JobWorker，而 `MudAdmin.JobWorker/Program.cs:59` 只调用 `AddMudAdminAiEmbedding`（执行端最小装配，`AiServiceCollectionExtensions.cs:95-116`，注册 Embedding / 配额预留 / 块增强 / 元数据抽取 / 重排），**不注册** `IPdfPageVisionTranscriber`（仅 `AddMudAdminAi:47` 注册，Web 宿主专用）。v1.0 的"实现保留在 `MudAdmin.Ai`"若照做，Vision 档索引会在执行端解析失败。修法见 §4.3.1：把转录器注册进执行端最小装配，或由索引器在端口不可解析时降级为"保留 `UnreadablePages` + 记 Warning"。
14. **新建 `IVisualPageTranscriber` 会违反分层门禁**。既有端口 `IPdfPageVisionTranscriber` 位于 `framework/MudAdmin.Application/Ai/Ports/`，签名用 `AiModelDescriptor`（定义在同目录 `IAiModelRegistry.cs:31`）。v1.0 建议把新端口放 `Api.Contracts/Ai`，但 `LayeringTests.cs:70` 禁止 Contracts 依赖 Application —— 沿用 `AiModelDescriptor` 参数必红。修法：复用既有端口并把模型参数换成 Contracts 内类型或模型键字符串，不新建并行端口。
15. **加权融合推翻既有显式设计前提**。`AiVectorRrf.cs:11-12` 注释明确"跨通道原始分数不可比（关键词归一化分 vs 向量余弦分）"，这是 RRF 选型的理由。改为加权求和必须先论证可比性：关键词通道 `AiKnowledgeKeywordSearch.Rank`（`:144-181`）已输出 0..1 归一化分（`:179`）且已按 `KeywordChannelWeight`（默认 0.8，正文恒 1）加权，可直接作为 `tsim` 源；向量侧需把余弦截断到 0..1。该论证与 `tsim` 复用口径已写入 §4.4.1，**不要另造一套关键词打分**。
16. **F4.4 term weighting 依赖缺失**。rerank 送排 token 现在只有 `Row.Content`（`AiKnowledgeRetriever.cs:561-564`），`AiKnowledgeCitationRow`（`Application/Ports/IAiKnowledgeRepository.cs:113-128`）没有 Title / ImportantKeyword，且检索期不回表 `keywords`/`questions`。要做 `content + title×2 + importantKeyword×5 + question×6`，必须先扩 DTO 与仓储投影。rank feature 的 `tagScore` 还依赖元数据 schema 的 `important` 字段，而 `AiMetadataField`（`Domain/AiKnowledgeMetadataSchema.cs`）**没有该字段** —— 依赖不存在，需先扩 schema 模型。
17. **F4.5 三级降级会连带推翻既有校验与基线**。现有空结果降级是 `AiRagOptions.EmptyRetryEnabled/EmptyRetryThresholdFactor(0.6)/EmptyRetryTopKFactor(2)`（`AiOptions.cs:416-423`），配套 `ConfigConsistencyValidator.cs:433-443` 跨键校验、`config.manifest.json:20` 登记、trace `degraded_retry:` 前缀（`AiKnowledgeRetriever.cs:42`）与埋点（`Api.Contracts/Ai/AiKnowledgeMetrics.cs:65`）。改三级必须一并改这四处 + 需求基线 FR-12.1，不能只改检索器。

**与现有架构的兼容性**

18. **OpenAPI 分组表述错误**。v1.0 §5.4 写"全部落入 `ai` 相关 OpenAPI 分组"；实际只有 auth / system / resource / workflow / tool 五组（`hosts/MudAdmin.Api/OpenApi/OpenApiGroupExtensions.cs:20-29`），`/ai` 前缀归入 **resource** 组（`:23-24`）。`OpenApiGroupContractTests` 会对未归组路径直接红，新增 action 无需改分组，但文档口径必须改。
19. **配置治理与 v1.0 §5.3 冲突**。`backend/appsettings.Shared.json:101` 明确"Rag 全部算法调优参数不再落文件：默认值见 `AiRagOptions`，需要实验调优时由部署注入 `Ai__Rag__*` 环境变量"。而 `ConfigManifestArchitectureTests` 的 G-2（`:63-84`）要求"登记进 manifest 的键必须真实存在于配置文件"。因此 v1.0 提出的 10 个键不能"只登记 manifest"，正确做法是：**纯调优参数只加 `AiRagOptions` 属性（不落文件、不登记 manifest）；只有部署决策项（如 Vision 转录总开关）才落 `appsettings.Shared.json` 并登记 manifest**。
20. **`chunking_strategy_override` 违反既有约定**。`ChunkSizingOverride.cs:5` 注释明确"只覆盖数值，**不覆盖 ChunkingStrategy**"，且与既有 `ChunkingPreset`（`Domain/AiKnowledge.cs:48`，paper/laws/table/presentation/one）语义重叠。库级要覆盖的是"预设"而非"策略类"，建议改为扩展 `ChunkingPreset` 的取值集合（新增 `qa` 等预设），而不是新造一个策略覆盖字段。
21. **库级 `parent_child` 与全局 `ParentChildEnabled` 需明确优先级**，且 `ParentChildEnabled` 已计入 digest（`AiKnowledgeIndexer.cs:281-300`）—— 库级开关改值必须触发重建索引。查询期参数（`vector_similarity_weight` / `fusion_mode` / `vector_only` / `rank_feature_enabled`）**不得进 digest**，对齐 `RerankModelKey` 的既有约定（`AiKnowledge.cs:23-30`）。
22. **F2.3 隐藏父行与 `chunk_no` 唯一索引冲突**。`uk_ai_knowledge_chunk_document_no(document_id, chunk_no, index_generation)`（`AiKnowledgeEntityMappings.cs:130`）要求父行也有自己的 `chunk_no`；v1.0 另造 `chunk_order_int` 会与之重复。修法：父行占用正常 `chunk_no` 区间，用 `is_visible=false` + `parent_key` 表达层级，不新增排序列。
23. **F5.1 引用 DTO 加位置字段会牵动落库格式**。`AiChatCitation`（`Api.Contracts/Ai/AiDtos.cs:140-149`）无任何位置字段；加字段会变更 `AiCitationJson` 落库格式与前端 `frontend/packages/core/src/ai/chat-citation.ts` 的 `aiChatCitationKey` 去重键。项目未发布可一步到位，但三处必须同步改。

### 0.4 高级程序员视角（重复与冗余排查）

| # | v1.0 提案 | 现状已有 | 处置 |
| --- | --- | --- | --- |
| R1 | `POST ai/knowledge/{id}/documents/batch` | 前端多文件队列（`use-document-upload.ts`）+ 文档中心批量导入（`DocumentController.cs:325-330`） | **删除**，见 §0.2-5 |
| R2 | `RecursiveChunkingStrategy.ChildrenDelimiters` 二次细分 | 分隔符已含 `。！？；`（`RecursiveChunkingStrategy.cs:20`）；父子子块已在父正文内再切（`KnowledgeChunker.cs:144`） | **删除**，见 §0.2-6 |
| R3 | 新端口 `IVisualPageTranscriber`（`Api.Contracts/Ai`） | `IPdfPageVisionTranscriber`（`Application/Ai/Ports`）+ `PdfPageVisionTranscriber`（`MudAdmin.Ai/Chat`） | **复用**，不新建并行端口，见 §0.3-14 |
| R4 | `ai_knowledge_chunk.question` | `questions`（text，每行一条，LLM 生成的假设问题，`AiKnowledgeChunk.cs:18,55`） | **复用 `questions`**，QA 分块的真实问题写入同一列并在语义上区分来源（见 §4.2.2） |
| R5 | `ai_knowledge_chunk.page_no` | `page`（int?，chunk 列 + 3 处 DTO + 前端类型 `model.d.ts`） | **复用 `page`**，不新增 `page_no` |
| R6 | `ai_knowledge_chunk.chunk_order_int` | `chunk_no`（唯一索引成员） | **删除**，用 `is_visible` + `parent_key` 表达层级 |
| R7 | 关键词通道 `tsim` 新口径 | `AiKnowledgeKeywordSearch.Rank` 已输出 0..1 归一化并按 `KeywordChannelWeight` 加权 | **复用**，不新造打分 |
| R8 | 元数据过滤"从手写 JSON 升级为结构化条件" | 后端早已结构化：`AiMetadataFilterCondition` + `AiMetadataOperators`（14 个操作符，`Api.Contracts/Ai/AiKnowledgeContracts.cs:260-297`）+ `MetadataFilterEvaluator`（193 行） | **仅前端**是手写 JSON（`verify-panel.vue:98,187-191,344-348`）；后端真实缺口是**不校验 key 是否属于库级 schema、op 是否合法**（静默忽略），见 §4.5.3 |
| R9 | 新增 `pdfjs-dist` | admin 已依赖 `@vue-office/pdf`（catalog 2.0.10） | 先评估 `@vue-office/pdf` 能否满足"跳页 + 区间高亮"，不能则引入并说明取舍 |
| R10 | 检索评测集 + 命中率报表 | 无（真空白），但与 §1.3 非目标矛盾 | 收敛为仅导出 |

**其他冗余/风险点**

24. **父子模型替换要一次改三处**：索引期物化（`KnowledgeChunker.ChunkParentChild:113-165`）、检索期上下文喂养（`AiKnowledgeRetriever.cs:339-350`）、存储列 `parent_content`（`AiKnowledgeEntityMappings.cs:118`）。D4 的"隐藏父行"是合理改进（消除反范式冗余与父子竞争），但必须同步删除 `parent_content` 列与 `TextChunk.ParentText`，并修订需求基线 FR-10.3 的验收口径。
25. **F2.5 手动分块与 digest 复用、坐标契约、自动重索引三者冲突**：digest 命中会复用上一代分段（FR-13.1），而手动块要求"重新索引时保留"；同时坐标契约要求块文本必须是原文精确子串（`ChunkCoordinateContract.Verify`），手工编辑会破坏契约。收益低、冲突多，建议**从本方案移除**（若产品坚持，最小可行形态是"仅允许编辑 `keywords`/`questions` 等增强字段，不改正文"）。
26. **F2.6 标题识别落点错误**：现有 `HierarchicalMergerChunkingStrategy.cs:43-50` 只消费 `DocumentSection.HeadingLevel`，无启发式；而 `IDocumentTextExtractor` 契约要求 `Text` 必须是原文精确子串（`:6-8`），**不能在分块侧改写 section 文本**。真正的现成信号是 YOLO 版面已识别 `title` 标签（`Layout/PdfLayoutAnalyzer.cs:43`）却与 `abandon/figure` 一并丢弃（`DocumentTextExtractor.cs:908`）。建议改为"消费 YOLO `title` 标签 + Markdown/docx 标题护栏"，落点在抽取侧。
27. **F3.5 页内坐标的工作量被低估**：`OcrRecognitionResult` 只有 `(string? Text, FailureKind)`，**OCR 无任何 box 数据**；文字层的 `PdfTextWord(Text,Left,Top,Right,Bottom)` 与 `YoloBox` 均为 `internal`，未上契约。要做 `matchCharsToBoxes` 必须先扩 `Api.Contracts/Documents` 契约与 OCR 引擎返回结构。
28. **F3.4 表格 HTML**：`DocumentSection(Text, Heading, HeadingLevel, Page)` 无 Html 形态（`Api.Contracts/Documents/IDocumentTextExtractor.cs:11-15`），需扩契约并改造 `Tables/TableMarkdownWriter`。

### 0.5 质量保障视角

**可落地性评估**

29. **测试基础设施可用**：`tests/MudAdmin.Modules.AiKnowledge.Tests` 用 xunit + **NSubstitute**（非 Moq）+ `Xunit.SkippableFact` + FreeSql SqliteCore；`AiKnowledgeIndexer` 主构造 8 个必需接口 + 3 个可选，已有 `IEmbeddingClient` spy 断言范式（`AiKnowledgeIndexerTests.cs:31,93-94` 的 `Received(2).EmbedAsync`）—— BUG-02 的"断言零 embedding 调用"可直接落地。融合与后处理可纯单测（`RetrievalPostProcessTests.cs` 直测 `RedundancyFilter.ComputeKeepMask`/`ContextBudget`；`AiVectorProviderTests.cs:175,195` 直测 `AiVectorRrf.Fuse` 静态方法）。
30. **Retriever 纯单测偏重**：`AiKnowledgeRetriever` 有 9 个必需依赖（`:29-39`），现有覆盖全部走 sqlite（`AiKnowledgeRetrievalSqliteTests.cs`、`MetadataRetrievalSqliteTests.cs`）。新增的加权融合/RetrievalByChildren/三级降级若放在检索器内部，只能做 sqlite 集成级用例；**建议把融合与父子提升保持为独立纯函数/独立类**（如 `AiVectorWeightedFusion.Fuse(...)`、`RetrievalByChildren.Promote(...)`），以便单测。
31. **PG 用例无 Trait**：`Requires=*` 只在 `tests/MudAdmin.IntegrationTests` 目录强制（`TestSuiteManifestArchitectureTests.cs:66-96`），现有 Trait 只有 `Redis|MySQL|S3|Qdrant|Docker`，**不存在 PG 标记**；`PgVectorVectorStoreTests.cs` 是离线 SQL 构造断言（`:13` 离线连接串、`:39 BuildEnsureCollection`）。BUG-03 若要真连 PG 验证索引命中，需新增 `Requires=Postgres` Trait + `Skip.If` 约定。
32. **真模型/资产依赖用例必须显式跳过**：版面/TSR/OCR 用例依赖 `onnx/` 资产，视觉转录用例依赖模型端点；按 `backend/AGENTS.md` 约定必须 `Skip.If(...)` 显式跳过，禁止 `if (!ready) return;` 冒充通过。

**v1.0 测试方案的缺口（已补入 §5.5）**

33. 缺**故障注入**类用例的具体形态：BUG-01 撤销后无需注入；BUG-07 死信需"连续失败 10 次"的桩；F1.3 取消需"批次边界检查点"的可控桩（建议索引器暴露 `IIndexCancellationProbe` 或在批次边界读库，测试用 NSubstitute 控制）。
34. 缺**回归基线**：`tests/MudAdmin.Modules.AiKnowledge.Tests/Fixtures/recall-baseline.json` + `recall-dataset.csv` 已存在但需 `MUDADMIN_RECALL_EVAL=1` 才跑（非门禁）。召回行为变更（加权融合、父子提升、三级降级）**必须把该评测纳入交付门禁**，否则"召回质量变化"无客观依据。
35. 缺**前端验收的自动化替代**：F5.2 原文只写"手工验收清单"。建议把区间计算、页码换算等纯函数抽到 `frontend/admin/src/views/system/ai-knowledge/__tests__/` 做单测（现有 `knowledge-chunks-drawer.test.ts` 已是可参考范式）。

### 0.6 修订对照总表

| 原条目 | 评审结论 | 处置 |
| --- | --- | --- |
| BUG-01 外部向量发布崩溃恢复 | **不成立**（同事务 + 租约重入 + 幂等 ID） | 撤销；仅保留"启动对账"为可选 P2 |
| BUG-02 内置向量库超限检查时机 | 成立（仅 BuiltIn；digest 复用路径同样滞后） | 保留 P0，修法覆盖两条路径 |
| BUG-03 pg_trgm 短模式 | 部分成立（PG 实际是 `ILIKE '%token%'` OR 组合，非 trigram 模式查询；`tokens[0]` 常为完整短语可走索引） | 保留 P0，修法改为"补过短回退 + 术语来源统一" |
| BUG-04 `one` 预设无护栏 | 成立（已有字节/字符硬护栏，缺前置可见性） | 保留 P0，措辞收敛 |
| BUG-05 索引失败无告警 | 部分成立（上限可配；兜底分支连日志都没有） | 保留 P1，通知落点改为 Job/Indexer 而非仓储 |
| BUG-06 引用越界断言滞后 | 部分成立 + 扩大（智能体多库作用域无断言） | 保留 P1，范围扩大 |
| BUG-07 墓碑无限重试 | 成立（`Attempts` 是文档尝试次数快照，不可复用为删除重试计数；无死信状态） | 保留 P1，新增 `FailureCount` + `DeadLetter` |
| BUG-08 presentation 无软告警 | 成立（`ChunkPresentation` 是 static，无法打日志） | 保留 P2，需先解决可日志化 |
| F1.1 批量上传 API | **重复建设 + 语义冲突** | 删除 |
| F1.2 进度 / F1.3 取消 / F1.4 通知 | 真空白 | 保留（F1.3 状态机表述修正） |
| F1.5 OCR 档位（D1） | 成立但落点错（实为模块内静态类 `AiKnowledgeOcrMode`，参与 digest，库级档不存在，`enhancedOcr` 布尔入参需一并改） | 保留，落点与连带项修正 |
| F2.1 children 二次细分 | **重复建设** | 删除 |
| F2.2 QA 分块 | 真空白，但 `question` 列与 `questions` 重复 | 保留，改为复用 `questions` |
| F2.3 父子隐藏父行（D4） | 改进合理，需处理 `chunk_no` 唯一索引与 `parent_content` 下线 | 保留，字段方案修正 |
| F2.4 文件名加权 | 真空白 | 保留 P2 |
| F2.5 手动分块 | 与 digest 复用 / 坐标契约 / 自动重索引冲突 | **建议移除** |
| F2.6 标题识别增强 | 真空白但落点错 | 保留，改为抽取侧消费 YOLO `title` |
| F3.1 视觉转录入库 | 真缺口，但端口重复 + 执行端不可解析 | 保留，端口复用 + 执行端装配 |
| F3.2~F3.5 | 契约缺口大于预期（无 Html、无 box、坐标为 internal） | 保留 P2，前置契约扩展列入依赖 |
| F4.1 加权融合（D3） | 真空白，但推翻 RRF 设计前提 | 保留，需论证可比性 + 复用 `tsim` |
| F4.2 VectorOnly | 真空白 | 保留 |
| F4.3 RetrievalByChildren | 新语义（现状是上下文喂养去重） | 保留，明确替换关系 |
| F4.4 rank feature / term weighting | 依赖缺失（DTO 无 Title/ImportantKeyword；schema 无 `important`） | 保留，前置依赖补齐 |
| F4.5 三级降级 | 成立，但连带改校验/manifest/trace/埋点/需求基线 | 保留，连带项补齐 |
| F5.1 引用绑定（D5） | 真空白 | 保留 P0 |
| F5.2 原文定位（D10） | 字段已存在（`page` 非 `page_no`）；缺口是引用 DTO 无位置 + 无字符级高亮 | 保留，字段名与范围修正 |
| F5.3 元数据过滤可视化 | 后端已结构化；真缺口是 schema/op 校验 + 前端构造器 | 保留，范围修正 |
| F5.4 评测导出 | 与非目标矛盾 | 收敛为仅导出 |
| — | **新增**：digest 维度扩展（P0）、需求基线同步、执行端端口装配、库级字段配套 | 补入 §5.6 / §5.2 / §4.3.1 |

---

## 一、背景与目标

### 1.1 背景

对照 RagFlow（Go 原生重写版）逐层审查后，当前项目的 RAG 能力在**工程治理**（权限复核、事务一致性、内容 digest 复用、坐标契约自检、离线可测）上已达到甚至局部超越对标产品；但在**文档理解深度**与**检索精细化**上存在明确差距。同时代码审查发现了若干真实缺陷。

需要特别说明三处审查修正（避免误修复）：

1. **"外部向量弱一致窗口"不成立**：`PrepareExternalAsync` 只置 `Ready/Syncing`，不提前写 `PublishedTargetId`；检索一律按 `target.Id == document.PublishedTargetId` 连接。同步窗口内不会读到半写数据，无需修复。
2. **"外部向量发布崩溃恢复缺口"不成立（v1.1 新增）**：v1.0 把它列为 P0 数据一致性缺陷，但 `PublishVectorOutboxCommand` 已实现 `ITransactionalCommand`，置 `Succeeded`、建墓碑、更新 `PublishedTargetId`、清旧 chunk 全部在同一事务内；`ClaimVectorOutboxAsync` 已支持 `Upserted` 租约过期重入，向量记录 ID 确定性幂等。**撤销该缺陷**（详见 BUG-01）。
3. **"BuiltIn 检索全量内存打分"不成立**：已实现 SQL 游标分批 + topK 最小堆流式打分，内存 O(topK + BatchSize)。

### 1.2 本轮目标

1. **闭环缺陷**：修复第三章全部 7 项缺陷（BUG-01 经核验不成立已撤销），其中 BUG-02（超限检查时机）与 BUG-04（超大块护栏）为成本/体验级 P0，最先修复。
2. **入库体验对齐**：进度可见、主动取消、失败通知、OCR 档位模型化四类能力补齐（批量上传经核验已具备，不再重复建设）。
3. **文档理解对齐**：视觉转录进入索引链路、QA 分块、父子检索增强、标题信号利用，转译 RagFlow 经过验证的核心算法。
4. **召回精细化**：融合权重连续可调、VectorOnly、按子块提升父块、rank feature 与 term weighting 落地，让"调参"成为产品能力而非改代码。
5. **引用闭环**：建立"提示词约束 → 模型输出引用标记 → 后端 provenance 绑定校验 → 前端证据渲染"的完整链路，答案可核查；同时补齐智能体多库作用域的服务端断言。
6. **原文定位**：检索结果可跳转原文并按命中区间高亮，让解析质量可目视检验。
7. **连带一致性**：扩展索引 digest 维度、同步修订 `docs/需求说明-06-AI知识库.md`、补齐执行端（JobWorker）端口装配与库级字段配套，保证新能力真实生效而非静默失效。

### 1.3 非目标

- 不引入知识图谱 / 语义目录（RagFlow 亦为路线图能力，本期不做）。
- 不引入 Elasticsearch / Infinity 等新检索引擎；维持 BuiltIn / PgVector / Qdrant 三选一的部署级 Provider 模型。
- **不做检索评测平台**：不新建评测集实体、不做批量跑分与命中率报表；P2 仅提供预览结果导出（复用 `IExcelExporter`），供人工标注对比。召回质量回归改由既有 `Fixtures/recall-baseline.json` + `recall-dataset.csv` 评测用例承担并纳入门禁（见 §5.5）。
- 不做 OCR / DLA 模型的训练与微调；只消费既有 ONNX 资产与视觉模型端点。
- 不做历史数据迁移；开发/测试库直接重建（`UseAutoSyncStructure(true)` 自动同步新列）。
- 不改变多租户现状；权限模型维持现有资源位 + 数据范围体系。
- **不新增批量上传 API**（现有前端多文件队列 + 文档中心批量导入已覆盖，且批量语义统一为"部分成功 + 逐条明细"）。
- **不做手动分块**（与 digest 复用、坐标契约、自动重索引三者冲突，见 §0.4-25）。

---

## 二、关键产品决策（本方案默认口径）

| 编号 | 决策 | 理由 |
| --- | --- | --- |
| D1 | **一步到位替换文档 OCR 档枚举**：`AiKnowledgeOcrMode` 由 `Standard/Thorough` 改为 `Basic/Enhanced`（`Vision` 档随视觉转录留到迭代 B 追加）；库级可设默认档，文档级可覆盖。 | 视觉转录是维度能力的叠加，用枚举档位表达比"预算 + 布尔开关"组合更不易误配；项目未发布，改名零成本。 |
| D2 | **视觉转录使用系统视觉模型**（按库配置模型键，经 `IAiModelCatalog` + OpenAI 兼容客户端调用），不复用会话视觉链路。 | 索引发生在 JobWorker / 后台作业，无会话上下文；会话链路只保留给对话附件。 |
| D3 | **混合融合默认改为加权求和**：`sim = (1-vw)·tsim + vw·vsim`，`vw` 默认 0.3；保留 `FusionMode=Rrf` 作为可选算法（k=60）。 | RagFlow 实测默认口径；连续权重可表达"产品编号库偏关键词、散文库偏向量"的差异，RRF 仅按名次无法表达。 |
| D4 | **父子分块改为隐藏父行模型**：父行独立成行（`IsVisible=false`、`ParentKey` 由 xxhash 生成），检索默认只命中子行，命中后按 `ParentKey` 提升父块。 | 现方案"子块携带 ParentText"会在候选中冗余存储正文且父子互相竞争；隐藏父行检索精度更优、候选更干净，且父块文本可被深度阅读直接消费。 |
| D5 | **引用标记统一为 `[ID:n]`**（n 为当次检索结果的 1 基序号），由后端 `AiCitationBinder` 解析、校验、绑定为正式引用；不再依赖模型自由组织引用文本。 | 与 RagFlow provenance 三段式同构，可从模型输出稳定恢复证据链；同时消除"越界引用注入上下文"的纵深防御缺口。 |
| D6 | **QA 分块采用纯规则实现**（分隔符探测 + 问答模板），不调用 LLM；仅支持 `txt/csv/md` 三类输入。 | RagFlow Go 版 QAChunker 即纯规则；LLM 生成 QA 对成本高、质量不可控，先用规则覆盖 FAQ 主流形态。 |
| D7 | **分块预设允许库级覆盖**（扩展 `ChunkingPreset` 取值，新增 `qa` 等预设），未配置时回落全局预设；库级仍只能覆盖目标字符/重叠数值，**不覆盖策略类**。 | 现设计"库级不能改预设"导致"合同库想用层级、FAQ 库想用 QA"必须改全局配置，违背一库一用法的产品直觉。 |
| D8 | **删除墓碑引入死信与告警**：`AiKnowledgeVectorDelete` 复用既有 `Attempts` 字段并真正累加，上限 10 次后置 `DeadLetter` 并发站内通知；保留期由现有清理任务负责。 | 远端永久故障时避免无限重试长期占用 Job 吞吐，同时让残留对账可见。 |
| D9 | **`one` 预设增加软上限**：单块超过 `Ai:Rag:OneChunkSoftLimit`（默认 200,000 字符）时上传/索引给出警告，超过 `MaxDocumentChars` 仍硬失败。 | 现可产出长达 100 万字符的单块，远超常规 embedding 窗口与上下文预算，必须让用户在入口感知风险。 |
| D10 | **原文定位分两期**：一期做字符偏移级（txt/md/docx 文本高亮 + PDF 页码跳转）；二期做页内坐标级（OCR 字符框 `matchCharsToBoxes` 对齐）。 | 字符偏移基础设施已具备；页内坐标依赖解析侧补齐字符框（当前 OCR 返回结构无 box），放二期降低本期风险。 |
| D11 | **索引 digest 必须扩展新维度**（新增）：QA 分块开关、父子隐藏父行模型、OCR 新档位一律计入 `ComputeIndexDigest`；查询期参数（融合权重 / VectorOnly / rank feature）**不计入**。 | digest 命中会复用上一代分段；新分块能力不进摘要会导致"改了配置但重索引仍复用旧分段"、新能力静默失效。对齐 `RerankModelKey` 的既有约定。 |
| D12 | **Rag 调优参数不落配置文件**（新增）：`OneChunkSoftLimit` / `PageChunkSoftLimit` / `VectorSimilarityWeight` / `IndexProgressParseWeight`（及 `ChunkWeight`/`EmbedWeight`/`SyncWeight`） / `RankFeatureWeights` / `CitationContextTokenBudget` / `VisionMaxPages` / `VisionBudgetSeconds` 只加 `AiRagOptions` 属性，默认值写在类里，需要实验调优时由部署注入 `Ai__Rag__*` 环境变量；仅"部署决策项"（如 Vision 转录总开关 `Ai:Rag:VisionTranscriptionEnabled`）落 `appsettings.Shared.json` 并登记 `config.manifest.json`。 | `appsettings.Shared.json:101` 已确立"Rag 全部算法调优参数不再落文件"的治理口径，且 `ConfigManifestArchitectureTests` G-2 要求登记的键必须真实存在于配置文件 —— 只登记 manifest 会直接红。 |

> 若产品坚持保留旧 `AiKnowledgeOcrMode` 枚举名（Standard/Thorough）以减小 diff，可仅追加 `Vision` 档并将语义映射写进注释；本方案按 D1 一步到位执行。

**v1.1 评审修订说明**

- **D1 落点修正**：`AiKnowledgeOcrMode` 是**模块内静态类**（`Domain/AiKnowledgeDocument.cs:291-300`，含 `IsValid`/`Normalize`），不是 `MudAdmin.Documents` 的枚举；引用点 10 处（同文件 `:77,78,245`、`AiKnowledgeIndexer.cs:83,95,252,300`、`Dtos/AiKnowledgeDtos.cs:341`、`Dtos/AiKnowledgeMapping.cs:36`、`Persistence/AiKnowledgeRepository.cs:608`、`AiKnowledgeEntityMappings.cs:92`、导出列 `Controllers/AiKnowledgeController.cs:161`、测试 `AiKnowledgeDocumentDigestTests.cs:68,73,80`）。改名会使存量 `index_digest` 全部失效并触发全量重索引（未发布，可接受）；`Normalize()` 目前把非 `Thorough` 一律折成 `Standard`，必须同步重写。**连带项**：重索引命令的 `enhancedOcr` 布尔入参（`AiKnowledgeReprocessBo`，`Dtos/AiKnowledgeDtos.cs:194-204`）需改为档位入参；库级默认档字段当前**不存在**，需新增。
- **D3 前提修正**：`AiVectorRrf.cs:11-12` 显式声明"跨通道原始分数不可比"是 RRF 的选型理由。改为加权求和必须先建立可比性：关键词侧直接复用 `AiKnowledgeKeywordSearch.Rank` 已输出的 0..1 归一化分（`:179`，已按 `KeywordChannelWeight` 加权），向量侧把余弦截断到 0..1。**不得另造一套关键词打分**。
- **D4 字段方案修正**：父行必须占用正常 `chunk_no`（`uk_ai_knowledge_chunk_document_no(document_id, chunk_no, index_generation)`，`AiKnowledgeEntityMappings.cs:130`），**不新增 `chunk_order_int`**；层级由 `is_visible=false` + `parent_key` 表达。同步删除 `parent_content` 列与 `TextChunk.ParentText`，并修订需求基线 FR-10.3 的"`ParentText` 非空"验收。
- **D7 落点修正**：不新造 `chunking_strategy_override`（违反 `ChunkSizingOverride.cs:5` "只覆盖数值、不覆盖策略"的既有约定），改为扩展 `ChunkingPreset` 取值集合。
- **D8 字段修正**：`Attempts`/`NextAttemptAt`/`LastError` 字段**已存在**（`Domain/AiKnowledgeVectorDelete.cs:15,26,27`），`Fail()`（`:65-74`）不累加 `Attempts`；只需补 `DeadLetter`/`DeadLetteredAt` 并让失败分支真正累加。

* * *

## 三、缺陷修复清单

> 优先级定义：**P0** = 数据一致性 / 功能不可用 / 成本浪费，必须在迭代 A 完成；**P1** = 明确体验或健壮性缺口，迭代 A/B 完成；**P2** = 优化项，迭代 C/D 完成。
>
> **v1.1 核验说明**：本节每条已按工作区代码核验，结论以「核验结论」行标注。BUG-01 经核验**不成立**，保留条目仅作撤销记录，不进入任何迭代。

### BUG-01（撤销）外部向量发布崩溃恢复缺口

| 项 | 内容 |
| --- | --- |
| v1.0 现象 | `PublishVectorOutboxAsync` 先把 outbox 行置 `Succeeded`，再更新 `document.PublishedTargetId`。两步之间进程崩溃时，outbox 已是终态不再被 Job Claim，文档永久停留 `Syncing`、远端新向量成为孤儿。 |
| **核验结论** | **不成立，撤销。** `PublishVectorOutboxCommand` 已实现 `ITransactionalCommand`（`Application/AiKnowledgeCommands.cs:481-482`，Handler `:484-497`），由 `TransactionPipelineBehavior`（`framework/MudAdmin.Application/Behaviors/TransactionPipelineBehavior.cs:19-28`）用 `IUnitOfWork` 包裹；仓储注入 Scoped `IFreeSql` 自动加入当前事务。`PublishVectorOutboxAsync`（`Persistence/AiKnowledgeRepository.VectorSync.cs:251-319`）的置 `Succeeded`（`:269-282`）、建旧目标墓碑（`:287-297`）、更新 `VectorSyncStatus/PublishedTargetId`（`:298-311`）、清旧 chunk（`:316-318`）**全部在同一事务内**，崩溃即整体回滚，不存在中间态。 |
| 补充证据 | ① `ClaimVectorOutboxAsync`（`:181-187`）除 `Pending/Failed(到期)`、`Upserting(租约过期)` 外**已支持 `Upserted` 状态重入**（`requiresUpsert=false`，直接跳到 publish）；② 向量记录 ID 为确定性 `"{targetId}:{chunkId}"`（`:525`），远端 upsert 显式幂等（`Application/AiKnowledgeVectorSynchronizer.cs:38-45`）；③ 唯一缺口是"无启动期扫描 `Syncing` 文档的对账任务"，但在该事务模型下不必要。 |
| 处置 | **不修复**。若后续运维需要可观测性，可作为 P2 可选项新增"启动对账：扫描 `Syncing` 超租约时长的文档并告警"，不改变发布时序。 |
| 风险提示 | 按 v1.0 调整"先文档、后 outbox"的顺序反而会引入新风险：文档先落 `PublishedTargetId` 而 outbox 未置 `Succeeded` 时，若事务边界被误改会形成反向孤儿。**保持现状**。 |

### BUG-02（P0）内置向量库超限检查时机滞后

| 项 | 内容 |
| --- | --- |
| 现象 | `BuiltInMaxChunks`（默认 5000）的检查发生在解析、增强、embedding **之后**，超限才抛 `ServiceException`；用户已支付全部模型调用成本，仅得到一句失败文案。 |
| 证据 | `Application/AiKnowledgeIndexer.cs:158-168`（正常路径）；**复用路径同样滞后**：`:217` embed → `:229-235` 检查；默认值 `framework/MudAdmin.SharedKernel/Options/AiOptions.cs:539`。 |
| 核验结论 | **成立。** 阶段顺序实测为：读文件(`:73`) → `MaxDocumentBytes`(`:77`) → digest 复用(`:83-93`) → 抽取(`:94`) → 截断校验(`:105`) → 句向量(`:123`) → 分块(`:130`) → 元数据(`:134`) → 增强(`:137`) → embedding(`:139`) → 组装 chunk(`:140-150`) → target(`:155`) → **超限检查(`:158-168`)**。无任何前置分段数校验。 |
| 偏差 | 仅 `Provider=BuiltIn` 时触发（PgVector/Qdrant 无此上限），错误文案需按 provider 区分。 |
| 修法 | 把容量校验前移到**分块完成之后、句向量/embedding 之前**：`chunks.Count > BuiltInMaxChunks` 立即以领域错误失败，文案给出"当前 N 块 / 上限 M，请增大分块或改用 PgVector/Qdrant"。**两条路径都要改**：正常路径在 `:130` 之后、`:137` 增强之前；digest 复用路径在 `:217` embed 之前（复用路径的块数来自上一代分段，同样要校验）。 |
| 验收 | 新增用例：5001 块文档在 embedding 前失败且不产生 embedding 调用（用 NSubstitute spy `IEmbeddingClient` 断言 `DidNotReceive().EmbedAsync`，参考现有范式 `AiKnowledgeIndexerTests.cs:31,93-94`）；digest 复用路径同样断言零调用。 |

### BUG-03（P0）pg_trgm 关键词路径短模式失效

| 项 | 内容 |
| --- | --- |
| 现象 | PostgreSQL 路径的关键词通道术语过短（CJK 二元组/单字）无法命中 `GIN(trgm)` 索引；与 SQLite 路径使用的 `FullTextTerms`（≥3 字）不一致。 |
| 证据 | `Application/AiKnowledgeKeywordSearch.cs:227-241`（CJK `FlushCjk` 产 2 字二元组/单字）；`Persistence/AiKnowledgeRepository.cs:304`（SQLite 用 `FullTextTerms`，下限 3 字，`:106` 拒绝 <3，`:252-259` 三字窗口，词空则回退 LIKE `:305-308`）vs `:324`（PG 传 `tokens`）。 |
| 核验结论 | **部分成立。** PG 侧**不是**"trigram 模式查询"，而是 `ILIKE '%token%'` 的 OR 组合（`:375-381`，`tokens.Take(4)`）；`GIN(gin_trgm_ops)` 索引确实存在（`Persistence/AiKnowledgeSearchIndexInitializer.cs:62-75`）。2 字 pattern 抽不出 trigram，该 OR 分支确实走不了索引（代码注释 `:366` 已自认"索引不可用时查询仍可执行（全表扫描）"）。但 `tokens[0]` 在查询长度 2..64 时是**完整短语**（`AiKnowledgeKeywordSearch.cs:55-58`），通常 ≥3 字可走索引；OR 组合下整句未必全表扫描。 |
| 真实缺口 | PG 侧**缺少 SQLite 那样的"过短即回退/丢弃"逻辑**：短术语会作为 OR 分支参与查询，既走不了索引又污染候选。 |
| 修法 | ① 统一术语来源：PG 路径改用 `FullTextTerms`（≥3 字），过短术语直接丢弃而不是拼进 OR；② 保留 1–2 字查询的直查兜底（注释说明 trigram 失效边界）；③ 不改 `AiKnowledgeKeywordSearch.Rank` 的打分口径（已是 0..1 归一化，F4.1 要复用）。 |
| 验收 | 术语构造有单元测试（<3 字丢弃、≥3 字保留、CJK/拉丁混合）；PG 集成用例断言短术语不进入 OR 分支。**注意**：现有 Trait 只有 `Requires=Redis|MySQL|S3|Qdrant|Docker`，**无 PG 标记**；`PgVectorVectorStoreTests.cs` 是离线 SQL 构造断言（`:13` 离线连接串、`:39 BuildEnsureCollection`）。真连 PG 需新增 `Requires=Postgres` Trait + `Skip.If` 约定（`Requires` 值不受门禁约束，可自由新增）。 |

### BUG-04（P0）`one` 预设无大小护栏

| 项 | 内容 |
| --- | --- |
| 现象 | `one` 预设与"全文 ≤ 目标字符"短路产出**整篇单块**，长度可达 `MaxDocumentChars`（默认 1,000,000），远超常规 embedding 窗口与上下文预算。 |
| 证据 | `Application/Chunking/KnowledgeChunker.cs:50-53`（`one` 直接 `WholeDocumentChunk(text)`，`:80-93`，父子模式下 `ParentText` 也是整篇）、`:56-59`（全文 ≤ 目标短路）；`AiOptions.cs:278`（`MaxDocumentChars` 默认 1,000,000）。 |
| 核验结论 | **成立，措辞需收敛。** 并非"无任何护栏"：上传入口已有 `MaxDocumentBytes`（默认 20MB，`AiOptions.cs:275`，`Application/AiKnowledgeCommands.cs:251-254`），抽取截断会硬失败（`AiKnowledgeIndexer.cs:105-110`）。缺的是"会产出超大块"这一**可预知风险的前置可见性**。 |
| 修法 | 按 D9：新增 `Ai:Rag:OneChunkSoftLimit`（默认 200,000，按 D12 只加 `AiRagOptions` 属性不落文件）；软上限在**上传/索引入口**给出警告并要求确认；超 `MaxDocumentChars` 仍硬失败。 |
| 验收 | 用例覆盖"软上限警告""硬上限失败"两条路径；命令校验返回可操作的错误文案（中文）。 |

### BUG-05（P1）索引失败无告警闭环

| 项 | 内容 |
| --- | --- |
| 现象 | 索引重试上限耗尽后仅置 `Failed` + `LastError`；模块内无任何通知调用，只能靠人工盯 workspace 计数。 |
| 证据 | `Persistence/AiKnowledgeRepository.cs:668-681`（超限兜底置 `Failed` + `LastError="索引已达到最大重试次数"` + `VectorSyncStatus=Failed`）。 |
| 核验结论 | **部分成立，且比 v1.0 更严重。** ① 上限**可配**（`MaxIndexAttempts` 默认 3，`AiOptions.cs:515`，经 `Application/AiKnowledgeCommands.cs:391-392` 传入 `ClaimAsync`，`ConfigConsistencyValidator.cs:280` 校验 >0）；② 该兜底分支**连一条日志都没有**（`AiKnowledgeRepository.cs` 全文仅 `:706-708` 一条关键词回退 Warning）；③ 业务失败路径有日志（`AiKnowledgeIndexer.cs:203 Log.IndexFailed`、`Jobs/AiKnowledgeIndexJob.cs:68`）；④ 模块内确实零通知出口（全模块无 `IMessageService`/`IPushSessionManager`/领域事件发布）。 |
| 契约核对 | `IMessageService` 在 `framework/MudAdmin.Api.Contracts/Push/IPushSessionManager.cs:36-51`（命名空间 `MudAdmin.Api.Contracts.Push`，实现 `framework/MudAdmin.Application/System/SysMessageService.cs`），契约注释与 `backend/AGENTS.md`「推送与站内消息」均写明"禁止直写 sys_message"。模块 csproj 已引用 Api.Contracts，可直接注入。 |
| 修法 | ① 兜底分支补 `[LoggerMessage]` 警告；② 失败达上限时经 `IMessageService` 向知识库所有者/管理员发站内通知，内容含库名、文档名、LastError、重试入口；③ 通知发送失败不影响主流程（旁路，只记 Warning）。**落点修正**：通知不要在仓储层发（仓储职责是聚合加载/保存），应挂在 `AiKnowledgeIndexJob` 或 `AiKnowledgeIndexer` 的失败收口处，仓储只负责把终态写库。 |
| 验收 | 单元测试 spy `IMessageService` 断言调用参数；通知模板中文文案评审；通知失败时主流程不受影响。 |

### BUG-06（P1）引用越界断言滞后于上下文组装

| 项 | 内容 |
| --- | --- |
| 现象 | 库内问答链路先组装 context、后 `RemoveAll` 越界引用；若检索实现返回越界 chunk，其正文已进入 system prompt。 |
| 证据 | `framework/MudAdmin.Ai/Chat/MafAiChatClient.cs:982-986`（`retrieved.ContextMessages` 全量装配）→ `:999-1008`（`citations.RemoveAll(citation => citation.KnowledgeId != scope.ScopeId)`，埋点 `ScopeViolationCount` `:1005`，日志 `:1476`）；检索侧前置收窄 `Application/AiKnowledgeRetriever.cs:110-113`（`accessGuard.ApplyVisibilityAsync(ReadBit)` 在召回**之前**）。 |
| 核验结论 | **部分成立，且风险面比 v1.0 大。** ① 顺序成立；② 引用全被删时已返回 `BuildNoHitResult`（`:1010-1013`，context 置空），不外泄；真实残留风险只在"部分越界"；③ `AiCitationAccessChecker`（`Persistence/AiCitationAccessChecker.cs:10-15`）只服务**历史会话引用重放**（`framework/MudAdmin.Persistence.FreeSql/ReadModels/System/AiSessionQueryHandlers.cs:29`），不覆盖本轮 context；④ **v1.0 漏掉的更大缺口**：`:1000` 的断言仅在 `scope.Kind == AiChatScopeKinds.Knowledge` 生效，**智能体多库作用域（`AiChatScopeKinds.Agent`，`Api.Contracts/Ai/AiKnowledgeContracts.cs:338`）完全没有越界引用断言**。 |
| 修法 | 按 D5：把作用域断言提前到 context 构建之前（按 citation 白名单重建上下文）；**智能体多库作用域补同样的服务端断言（按快照绑定的库集合，而非单库 ID）**。 |
| 验收 | 用例：构造含越界 chunk 的检索结果，断言 prompt 中不出现越界正文（捕获发送给模型的选项核对）；分别覆盖 Knowledge 作用域与 Agent 多库作用域两条路径。 |

### BUG-07（P1）删除墓碑无限重试、无死信

| 项 | 内容 |
| --- | --- |
| 现象 | 墓碑消费失败置 `Pending`、`NextAttemptAt=now+30s` 且**不累加 Attempts**，无限重试；远端永久故障时每轮处理 20 条并长期驻留。 |
| 证据 | `Application/AiKnowledgeVectorSynchronizer.cs:118-130`（catch → Warning + `FailVectorDeleteCommand`）；`Application/AiKnowledgeCommands.cs:556-561`（`nextAttemptAt = now + VectorSyncRetrySeconds`，默认 30，`AiOptions.cs:518`，clamp 1–3600）；`Persistence/AiKnowledgeRepository.VectorSync.cs:437-459`（只置 Pending/NextAttemptAt/LastError）；`ClaimVectorDeleteAsync`（`:356-397`）候选 `Limit(20)`。 |
| 核验结论 | **成立。** `Domain/AiKnowledgeVectorDelete.cs:15,26,27` **已有** `Attempts`/`NextAttemptAt`/`LastError`，但 `Fail()`（`:65-74`）不累加 `Attempts`，且无 `DeadLetter`。批量 `Math.Clamp(VectorSyncBatchSize,1,100)`，默认 20（`AiOptions.cs:517`）。**对照差异**：outbox 失败置 `Failed` 终态（`VectorSync.cs:330-353`），墓碑却无限 `Pending`；唯一告警是 `Jobs/AiKnowledgeVectorDeleteJob.cs:36` 的批次 Information。 |
| 修法 | 按 D8：新增独立失败计数 `FailureCount`（**不得复用 `Attempts`**：`AiKnowledgeVectorDelete.Attempts` 是文档索引尝试次数的快照，`ValidateTarget` 以 `target.Attempts != document.Attempts` 判定墓碑失效，用作删除重试计数会误判）；失败上限 10 次后置 `DeadLetter` 状态 + `DeadLetteredAt`，并发通知（复用 BUG-05 通道）；死信可人工重置为 `Pending` 重投（新增命令 `POST /ai/knowledge/{id}/vector-deletes/{deleteId}/reset`，权限位 `ai:knowledge:document:reprocess` 同级）。`ClaimVectorDeleteAsync` 候选查询排除死信行。 |
| 验收 | 用例：连续失败 10 次进入死信并发通知；重置后可重投成功；死信行不被 Claim。 |

### BUG-08（P2）presentation 预设无单页大小软告警

| 项 | 内容 |
| --- | --- |
| 现象 | presentation 每 section/页一块，页内超目标由 Recursive 护栏切分，但**单页块数/字数无软告警**；异常庞大的页面会静默产出巨型块。 |
| 证据 | `Application/Chunking/KnowledgeChunker.cs:61-69`（命中 presentation 分支）、`ChunkPresentation`（`:188-224`，按 `SectionRegions.Build` 逐 region 成块，页内 `RecursiveChunkingStrategy` + `OverlapChars = 0` 护栏，无块数/字数统计、无日志）。 |
| 核验结论 | **成立。** 该类虽注入 `ILogger<KnowledgeChunker>?`（`:17`），但 `ChunkPresentation` 是 `static`，**无法打日志**；仅 `EnsureContract`（`:240-248`）做坐标契约校验。Chunking 目录唯一 Warning 是 `SemanticChunkingStrategy.cs:97-99`（句向量缺失退化），与 presentation 无关。文档级 `EnhanceNote`（`Domain/AiKnowledgeDocument.cs:16-17,55`）承载"不可读页/乱码页/增强失败"（`AiKnowledgeIndexer.cs:113,331-333`），**不承载分块密度告警**，复用需新增语义。 |
| 修法 | ① 把 `ChunkPresentation` 改为实例方法（或返回可聚合的诊断结构），使 `[LoggerMessage]` 可用；② 单页产出块总字符超过 `Ai:Rag:PageChunkSoftLimit`（默认 8,000，按 D12 只加 Options 属性）时记 Warning；③ 告警同时写入文档级注记并标注页码（新增 `EnhanceNote` 的分块密度语义，或独立字段）。 |
| 验收 | 用例覆盖告警路径；注记字段可读；静态方法改造后坐标契约用例仍绿。 |

---

## 四、功能完善设计

### 4.1 文档入库（F1）

**现状（v1.1 核验后修正）**：多文件上传已具备（前端 `documents-panel.vue:785-802` 控件带 `multiple`，队列在 `ai-knowledge/use-document-upload.ts:30-132`：串行 pump、失败保留可重试、成功/失败计数）；文档中心批量导入已具备（`POST document/batch/knowledge-import`，`Modules.DocumentLibrary/Controllers/DocumentController.cs:325-330`，≤100 篇）；批量重新索引/批量删除已具备（`documents-panel.vue:658-721`）。状态 `Pending/Processing/Ready/Failed`；**无进度、无取消、无通知**；解析参数全局配置，文档级 OCR 档仅能由重索引命令的 `enhancedOcr` 布尔派生。

**目标**：过程看得见、可中止、失败有人管、解析档位可按库配置。

#### 4.1.1 批量上传 API（**v1.1 删除**）

> **核验结论：重复建设 + 语义冲突，删除。**
> - 前端多文件队列已满足"一次选多个、逐个进度、失败保留可重试"的产品诉求；文档中心批量导入覆盖"从已有文档批量入库"。
> - v1.0 要求"任一字典校验失败整体拒绝"，与既有批量命令刻意采用的"**部分成功 + 逐条明细**"语义冲突（`Application/AiKnowledgeBatchCommands.cs:10-15` 注释明确不实现 `ITransactionalCommand`；需求基线 FR-2.18 亦要求"部分成功语义，不做静默吞错"）。新增语义相反的入口会制造两套口径。
> - 若后续确有"直传多文件一次提交"诉求，应在现有上传命令上扩展为多文件入参并沿用部分成功语义，不新开端点。

#### 4.1.2 索引进度与阶段

- `ai_knowledge_document` 新增：`IndexStage`（int，-1 失败 / 0 空闲 / 1 解析 / 2 分块 / 3 嵌入 / 4 同步 / 5 完成）、`IndexProgress`（0–100 int）、`CancelRequested`（bool，见 §4.1.3）。
- 写点（`AiKnowledgeIndexer`）：抢占成功后 `1/0`；解析完成 `2/ParseEnd`；分块完成 `2/ChunkEnd`；嵌入开始 `3/ChunkEnd`；每个嵌入批次按已完成批次插值写 `3/...`；外部存储模式在发布时由向量同步写 `4/SyncStart` 与 `5/100`，本地内置库在完成时直接写 `5/100`。
- **心跳语义（v1.2 实施定稿）**：进度写复用租约 CAS（`Status=Processing` + `IndexGeneration` + `LeaseUntil` 相等）但**不递增 `Version`、不更新 `UpdateTime`**——进度是心跳而非状态迁移，必须让位给完成命令的 Version 守卫；租约过期后进度写自然失效。
- 阶段与百分比分摊：四个独立 Options 属性 `Ai:Rag:IndexProgressParseWeight` / `IndexProgressChunkWeight` / `IndexProgressEmbedWeight` / `IndexProgressSyncWeight`（默认 15 / 25 / 55 / 5，按 D12 只加属性、不进 appsettings）；全零或负权重按 1:1:1:1 归一。
- **同步阶段为粗粒度（v1.2 修正）**：外部向量存储的 upsert 以"文档整批"为原子单位（`AiKnowledgeVectorSynchronizer.SynchronizeBatchAsync` 对单文档一次 `UpsertAsync`），没有块级进度可上报，故同步阶段只有 `4/SyncStart → 5/100` 两次写；块级同步进度列为后续优化，不阻塞本迭代。
- **实现约束**：
  - 索引跑在 JobWorker，写库必须跨进程可见（直接写 `ai_knowledge_document`，不走进程内缓存）；现有 workspace 摘要轮询（需求基线 FR-2.13，5s，仅在存在同步中文档时轮询）直接复用，**不新增轮询端点**。
  - 写库频率控制在"每阶段一次 + 嵌入按批"，避免与索引主链路争抢连接。
  - 接口面：文档列表 `AiKnowledgeDocumentVo` 携带 `IndexStage/IndexProgress/CancelRequested`；工作台摘要新增 `IndexingDocuments` 快照（最多 100 条、按 `UpdateTime` 升序），只含未取消的活跃文档（`Pending/Processing` 或向量 `Pending/Syncing`），供前端轮询时精确驱动行级进度刷新。
  - 前端：处理阶段列展示阶段 Tag + 进度条（`Processing` 或 `Ready+Syncing` 且未请求取消时）；轮询签名纳入 `id:stage:progress:cancelRequested`，仅进度变化也会刷新当前页。
- 验收：`AiKnowledgeDocumentProgressTests`（权重计划/状态机）、`AiKnowledgeRepositorySqliteTests`（进度写库与过期租约无效）、`AiKnowledgeDocumentWorkspaceTests`（快照口径）、前端 `documents-panel` / `documents-page` / `helpers` 用例。

#### 4.1.3 主动取消

- 用户侧：`POST /ai/knowledge/{id}/documents/{documentId}/cancel`（权限 `ai:knowledge:document:reprocess`，OperLog「取消知识文档索引」），命令 `RequestAiKnowledgeDocumentCancelCommand` 先过 `AiKnowledgeAccessGuard`（`EditBit`）：
  - `Pending` / `Failed` → 直接进入终态 `Cancelled`；
  - `Processing` → 只置 `CancelRequested=true`（幂等），不立即改状态：避免与完成命令的 CAS 抢写；
  - `Ready` 拒绝（"文档已完成索引，无需取消"），已取消幂等返回。前端入口只对 `Pending/Processing` 行展示。
- 索引器侧（协作式取消）：在每个批次边界检查标志（抢占后 / 解析后 / 分块后 / 嵌入前 / 每个嵌入批次 / 发布前），命中即抛模块内 `IndexCanceledException`，由 `FinalizeCancelAsync` 发送内部命令 `CancelAiKnowledgeIndexCommand` 收口：`Status=Cancelled`、清空租约、递增 `Version`。收口失败（并发冲突表示已被别处收口）吞掉并保留取消语义，不回写为索引失败。
- 完成命令让位：`CompleteAiKnowledgeIndexCommand` 处理时若 `CancelRequested=true`，直接转 `Cancelled` 并返回 `false`，不发布分段。
- **状态机**：`status` 新增终态 `Cancelled`；「取消中」是派生态（`Processing + CancelRequested`），**不落库**；`vector_sync_status` 状态机不变。
- **无需墓碑清理（v1.2 修正）**：分段只在 `Complete`（本地库）或 `PrepareExternal`（外部库）中以单事务原子写入，取消发生在发布之前时不会留下任何已写分段，因此**不调用 `CreateDeleteTombstonesAsync`**；外部库已发布（`vector_sync_status=Syncing`）的文档不接受取消，等待同步完成即可。
- 已取消文档不进入自动待索引扫描；显式重新索引（单条/批量）把状态置回 `Pending` 并清空进度。前端批量重索引候选集合同步纳入 `Cancelled`。
- 验收：`AiKnowledgeDocumentProgressTests`（状态机与非法取消）、`AiKnowledgeRepositorySqliteTests`（处理中只打标志、待处理直接终态、重新索引回 Pending）、`AiKnowledgeIndexerTests`（批次边界生效且丢弃已算向量、收口写库失败不升级为索引失败）、前端面板用例（取消入口 / 二次确认 / 取消中隐藏进度并退出取消入口）。

#### 4.1.4 失败通知（依赖 BUG-05）

- 达重试上限 → `Failed` + 通知；通知含直达链接 `ai/knowledge/{id}/documents`。
- **落点**：通知在 `AiKnowledgeIndexJob` / `AiKnowledgeIndexer` 的失败收口处发出，**不在仓储层**（仓储职责仅聚合加载/保存）；仓储只写终态。

#### 4.1.5 解析档位模型化（D1）

> **实施口径（v1.2 定稿）**：迭代 A 只交付 **Basic / Enhanced** 两档，`Vision` 档随视觉转录能力一起留到**迭代 B**（§4.3 同批交付）。档位名一期即改为最终名，二期只增枚举值与转录分支，避免二次改名。

- `AiKnowledgeOcrMode`（`Domain/AiKnowledgeDocument.cs` 的模块内静态类，含 `IsValid`/`Normalize`）由 `Standard/Thorough` 改为 `Basic/Enhanced`，默认 `Enhanced`；库级新增 `DefaultOcrMode`（上传未显式指定时继承），文档级可覆盖（上传 `ocrMode` 查询参数、单条/批量重跑命令 `OcrMode` 入参）。
- 两档参数：Basic = 沿用全局 `Ai:Rag:PdfOcrMaxPages` / `PdfOcrBudgetSeconds`（**不写死 20 页/30s**，随部署配置伸缩）；Enhanced = 300 页 / 300s / 300DPI（`EnhancedMaxOcrPages` / `EnhancedOcrBudgetSeconds` / `EnhancedRenderDpi`，页数取 `min(MaxPdfPages, 300)`）。
- 库级 `DefaultOcrMode` 只影响此后上传与显式重置，**不触发已有文档重建索引**（不进入 `needReindex` 判定）。
- **连带改造清单（v1.1 新增，缺一即编译失败或行为错乱）**：
  1. `Normalize()` 现把非 `Thorough` 一律折成 `Standard`（`AiKnowledgeIndexer.cs`），必须重写为"非 Basic 即 Enhanced"；
  2. 重索引命令的 `enhancedOcr` 布尔入参（`AiKnowledgeReprocessBo` 单条/批量）改为 `OcrMode` 字符串入参；前端同步改为三选一动作（默认档位 / 基础档位 / 增强档位）；
  3. 引用点：`Domain/AiKnowledgeDocument.cs`、`Application/AiKnowledgeIndexer.cs`、`Dtos/AiKnowledgeDtos.cs`、`Dtos/AiKnowledgeMapping.cs`、`Persistence/AiKnowledgeRepository.cs`、`Persistence/AiKnowledgeEntityMappings.cs`（`ocr_mode` StringLength(16)，两档足够）、导出列 `Controllers/AiKnowledgeController.cs`（表头「解析档位」）、测试 `AiKnowledgeDocumentDigestTests.cs`；
  4. **digest 影响**：`OcrMode` 已计入 `ComputeIndexDigest`，改名会使存量 `index_digest` 全部失效并触发全量重索引（未发布，可接受，但需在测试中确认）；
  5. 库级 `DefaultOcrMode` 是新字段：已配套领域 `ChangeDefaultOcrMode()`、Validator（仅 Basic/Enhanced 或空）、OpenAPI 基线更新（见 §5.2/§5.4）。

### 4.2 文档分块（F2）

**现状（v1.1 核验后修正）**：4 种策略（`Recursive` / `TokenAware` / `HierarchicalMerger` / `Semantic`，`AiOptions.cs:294-297`）+ 5 种预设（`paper/laws/table/presentation/one`，`Domain/AiKnowledgeChunkingPresets.cs:6-13`，由 `KnowledgeChunker.Resolve:226-237` 映射到既有策略，**不新增策略类**）；坐标契约严格（`ChunkCoordinateContract.Verify` 逐块校验区间合法 / `Text == Prefix + 区间切片` / 起始不回退，`ChunkCoordinateStrict` 默认 true）；父子分块默认关闭（`ParentChildEnabled`，`AiOptions.cs:329-333`），现模型为**子行冗余 `ParentContent`**（`Domain/AiKnowledgeChunk.cs:49`，列 `parent_content`）；库级可覆盖数值但不可覆盖策略（`ChunkSizingOverride.cs:5` 明确约定）。

**目标**：覆盖 FAQ / 强结构 / 演示 / 合同四类典型文档形态，参数可调。

#### 4.2.1 children 二次细分（**v1.1 删除**）

> **核验结论：完全重复，删除。** `RecursiveChunkingStrategy.cs:20` 的分隔符序列已是 `["\n\n","\n","。","！","？","；",". "," "]`，配 `NaiveChunkMerger.Group`（`:24-77`）贪心打包；父子模式下子块本来就是在父块正文内用当前策略再切（`KnowledgeChunker.cs:144`）。v1.0 描述的"父块按句号再切子块、子块不再二次 overlap"与现状能力等价，新增 `ChildrenDelimiters` 只会引入第二套切分语义。

#### 4.2.2 QA 分块（P1，转译 QAChunker）

- 新增预设 `qa`（按 D7 扩展 `ChunkingPreset` 取值，**不新增策略类、不新增 `chunking_strategy_override` 字段**）：纯规则，输入 `txt/csv/md`。
  - 分隔符探测：行内无 TAB → 逗号；否则按"两值无 TAB 行占多数"判定，解析失败回退 TAB；
  - 生成单块：`Content = "问题：{q}\t回答：{a}"`（英文档 `Question:/Answer:`）；真实问题写入**既有 `questions` 列**（text，每行一条）并参与关键词通道与 rerank term weighting；
  - 坏行并入上一答案；空问答对跳过并记 Warning。
- **字段方案修正（v1.1）**：**不新增 `question` 列**。`ai_knowledge_chunk.questions` 已存在（`Domain/AiKnowledgeChunk.cs:18,55`，映射 `AiKnowledgeEntityMappings.cs:128-129`），语义是"LLM 生成的假设问题"（`AutoQuestions` 开关，`Domain/AiKnowledge.cs:53-54`）。QA 分块写入的是"文档内真实问题"，二者同为"问题"语义、同样只进关键词通道（`AiKnowledgeKeywordSearch.cs:25,158,167`），因此复用同列；**语义区分靠来源标记**（块级标记 `ChunkSource=qa|auto`，或约定 QA 块 `keywords` 留空 + `questions` 存真实问题），需在 §5.2 明确落列方式。
- **与既有增强的互斥关系（v1.1 新增）**：`qa` 预设下 `AutoQuestions`（LLM 生成假设问题）应自动关闭（真实问题已在 `questions` 中，再生成只会稀释关键词通道）；`AutoKeywords` 可保留。
- 库级开关：预设选 `qa` 即启用（不再单设 `EnableQaChunking` 布尔，避免"预设 + 开关"双开关误配）；仅对 `txt/csv/md` 生效，其他类型自动回落 Recursive 并记 Warning。
- **digest**：`qa` 预设必须计入 `ComputeIndexDigest`（D11），否则重索引会复用旧分段。
- 验收：用例覆盖 TAB/CSV/MD 三形态、坏行合并、英文模板、非支持类型回落、与 `AutoQuestions` 的互斥。

#### 4.2.3 父子分块检索增强（P1，转译 MaterializeParentChunks + RetrievalByChildren）

- 数据结构（D4，**字段方案已修正**）：
  - `ai_knowledge_chunk` 新增 `ParentKey`（string，xxhash64(`knowledgeId\0documentId\0父文本`) 取 16 位十六进制）、`IsVisible`（bool，默认 true）；
  - **不新增 `ChunkOrderInt`**：父行占用正常 `chunk_no`（`uk_ai_knowledge_chunk_document_no(document_id, chunk_no, index_generation)`，`AiKnowledgeEntityMappings.cs:130` 要求每行有 `chunk_no`），层级由 `is_visible=false` + `parent_key` 表达；
  - 父行文本取父块正文本身（**不是**拼接子块）；`IsVisible=false` 使其默认不进候选。
- 索引侧：`KnowledgeChunker` 父子模式开启时（库级 `ParentChild` / 全局 `ParentChildEnabled`），除子块外物化父行；坐标契约对父块同样生效（父块来自 `Recursive` 按 section 切分，自带合法坐标）。
- 检索侧 `RetrievalByChildren`：按 `(ParentKey, DocumentId)` 分组命中子块 → 父相似度 = 子相似度均值 → 取父行（`IsVisible=false` 可查）→ 父缺失或出错时保留子块 → 结果按相似度降序。
- **替换范围（v1.1 明确）**：现"子块携带 `ParentText` 喂父块"的实现（索引期 `KnowledgeChunker.ChunkParentChild:113-165`、检索期 `AiKnowledgeRetriever.cs:339,344-350`、存储列 `parent_content`）**一步到位替换**，删除 `TextChunk.ParentText` 与 `parent_content` 列；需求基线 FR-10.3 的"父子模式下 `ParentText` 非空"验收同步修订（见 §5.6）。
- **digest**：父子模型变更必须计入 `ComputeIndexDigest`（D11）；`ParentChildEnabled` 已在摘要内（`AiKnowledgeIndexer.cs:281-300`），新增的"隐藏父行"模型版本号也需入摘要，避免复用旧的反范式分段。
- 验收：用例覆盖父块提升、父缺失回落、相似度均值、候选去重、`chunk_no` 唯一索引不冲突。

#### 4.2.4 文件名加权嵌入（P2，转译 filename_embd_weight）

- `merged[i] = w·titleVec[i] + (1-w)·contentVec[i]`，`titleVec = embed(文件名原文)`，`w` 库级可配（默认 0.1，取值 0–0.5）。
- 文件名向量按 `文件名 + 模型键` 缓存（复用 `IEmbeddingCache`），避免每块重复嵌入同一文件名。
- **约束（v1.1 新增）**：加权后的向量必须与库级 `EmbeddingModelKey` 维度一致；`w` 属**索引期**参数，必须计入 digest（D11）；`w=0` 时跳过文件名嵌入调用（避免无谓模型成本）。
- 验收：用例断言加权向量数值；缓存命中路径；`w=0` 零调用。

#### 4.2.5 手动分块（**v1.1 建议移除**）

> **核验结论：与三项既有不变量冲突，收益低，建议移除。**
> - **digest 复用**（需求基线 FR-13.1）：digest 命中会复用上一代分段，而手动块要求"重新索引时保留"，二者需要额外的"手动块版本"维度才能共存；
> - **坐标契约**：`ChunkCoordinateContract.Verify` 要求块文本必须是原文精确子串（`Text == Prefix + 区间切片`），手工编辑正文必然破坏契约，除非放宽严格模式（会连带削弱引用定位的可靠性）；
> - **自动重索引**：换模型、改分块参数、整库重索引都会重算分段，手动块的"保留"语义在这些路径上无法自洽。
>
> 若产品坚持保留，最小可行形态是**只允许编辑 `keywords`/`questions` 等增强字段，不改正文与坐标**（这样不破坏坐标契约，也不与 digest 复用冲突）。本方案默认移除该项。

#### 4.2.6 标题识别增强（P2，转译 TitleChunker 护栏）

- **落点修正（v1.1）**：不能改 `DocumentSection.Text`（`IDocumentTextExtractor.cs:6-8` 契约要求"Text 必须是原文精确子串"），因此标题增强落在**抽取侧**：
  1. 消费 YOLO 版面已识别但当前被丢弃的 `title` 标签（`Extraction/Layout/PdfLayoutAnalyzer.cs:43` 识别 7 类，现 `DocumentTextExtractor.cs:908` 只丢 `abandon/figure`）→ 写入 `DocumentSection.Heading/HeadingLevel`；
  2. Markdown/docx 既有标题来源（`DocumentTextExtractor.cs:54,219-225,292-320`）补护栏：标题长度护栏（>12 词或 ≥32 字无空格）、列表项排除（`notBullet`）、编号/中文数字/法律条文正则族；
  3. pptx 现为伪标题"第 N 页"（`:655`），保持不变或按同一护栏降级。
- `HierarchicalMergerChunkingStrategy.cs:43-50` 只消费 `HeadingLevel`，**无需改动**即可受益。
- 验收：用例覆盖护栏与正则族样例；YOLO `title` 标签消费前后对比（真模型用例按 `onnx/` 资产存在性 `Skip.If`）。

### 4.3 PDF / 图片处理（F3）

**现状（v1.1 核验后修正）**：四级识别阶梯（文字层+乱码检测 → 内嵌位图 OCR → 整页渲染 OCR → 不可读页，`Extraction/DocumentTextExtractor.cs:30-35,690-851`）+ ONNX 版面/TSR（`Extraction/Layout/*`、`Extraction/Tables/*`，**仅对文字层页生效**，OCR 页跳过重排）+ PaddleOCR（`Extraction/PaddleOcrEngine.cs:47-101`）；视觉转录仅服务于对话附件（`MudAdmin.Ai/Chat/AiAttachmentContentLoader.cs:125-160`），**索引链路对 `UnreadablePages` 只记日志**（`AiKnowledgeIndexer.cs:111-114`）；表格 Markdown 输出；`DocumentSection(Text, Heading, HeadingLevel, Page)` **无 Html 形态、无坐标框**；`OcrRecognitionResult(string? Text, FailureKind)` **无任何 box 数据**。

**目标**：扫描件与图表不再"白跑"；图表语义进入索引；为原文页内定位打基础。

#### 4.3.1 视觉转录进入索引（P0 级，依赖 D1/D2）

- `OcrMode=Vision` 时，`UnreadablePages` 逐页经视觉转录器转录：渲染页图 → 系统视觉模型（库级 `VisualModelKey`，缺省用全局默认）→ 输出按页拼接进 `Text`，并在 `Sections` 标注来源为视觉转录。
- **端口方案修正（v1.1，阻断级）**：**不新建 `IVisualPageTranscriber`**。既有端口 `IPdfPageVisionTranscriber`（`framework/MudAdmin.Application/Ai/Ports/IPdfPageVisionTranscriber.cs:34-46`，实现 `MudAdmin.Ai/Chat/PdfPageVisionTranscriber.cs:21-78`，注册 `AiServiceCollectionExtensions.cs:47`）签名用 `AiModelDescriptor`（定义在同目录 `IAiModelRegistry.cs:31`）。v1.0 建议把新端口放 `Api.Contracts/Ai`，但 `LayeringTests.cs:70` 禁止 Contracts 依赖 Application —— 沿用 `AiModelDescriptor` 参数必红。**做法**：复用既有端口，把模型参数下沉为 Contracts 内类型或模型键字符串（`IAiModelCatalog.FindAsync(modelKey)` 已是"按模型键取模型"，`Api.Contracts/Ai/IAiModelCatalog.cs:21-31`），索引器按库级 `VisualModelKey` 取模型后调用；会话版实现保持不变。
- **执行端装配（v1.1，阻断级）**：索引跑在 JobWorker，而 `MudAdmin.JobWorker/Program.cs:59` 只调 `AddMudAdminAiEmbedding`（`AiServiceCollectionExtensions.cs:95-116`，注册 Embedding/配额预留/块增强/元数据抽取/重排），**不注册** `IPdfPageVisionTranscriber`（仅 `AddMudAdminAi:47` 注册，Web 宿主专用）。必须把转录器注册进执行端最小装配（`AddMudAdminAiEmbedding`），否则 Vision 档索引在执行端解析失败。**同时**索引器对端口不可解析/模型未配置/调用失败一律降级为"保留 `UnreadablePages` + 记 Warning"，不阻断索引（沿用"不整篇否决"原则）。
- 预算约束：视觉转录页数 ≤ `Ai:Rag:VisionMaxPages`（默认 50）、时长 ≤ `Ai:Rag:VisionBudgetSeconds`（默认 120s）；超预算页保留 `UnreadablePages` 并记 Warning。Vision 转录总开关 `Ai:Rag:VisionTranscriptionEnabled` 属**部署决策项**，落 `appsettings.Shared.json` 并登记 manifest（D12）。
- 成本：视觉转录的模型调用计入 AI 用量通道（复用既有配额预留端口，执行端已注册）。
- 验收：用例覆盖 Vision 档转录、超预算止损、转录失败页降级、端口不可解析降级；spy 视觉客户端断言调用次数。

#### 4.3.2 图注 / 表注合并（P2）

- 解析侧：检测到的图片块按距离与标签（"图 n"/"Figure n"/"表 n"/"Table n"）关联最近图注，合并为 `图片文本 + 图注` 段落。
- **约束**：合并后 `DocumentSection.Text` 仍必须是原文精确子串（`IDocumentTextExtractor.cs:6-8`），因此"图片文本 + 图注"只有在二者相邻且顺序不变时才能作为单一 section；否则用两个相邻 section + `Heading` 关联表达。
- 验收：用例基于构造 PDF（含图 + 图注）断言合并结果。

#### 4.3.3 跨页元素合并（P2）

- 解析侧：跨页表格按表头相似度续接；跨页段落按断词/标点续接。产出连续块。
- **约束**：同上，跨页续接会跨越 `Page` 边界，`DocumentSection.Page` 只能取起始页；坐标契约按全文偏移校验不受影响。
- 验收：构造跨页表格 PDF 用例。

#### 4.3.4 表格 HTML 还原（P2）

- TSR 输出由 Markdown 升级为 HTML：`<table>[<caption>]<tr><td colspan rowspan>`；被合并格省略。
- **契约前置（v1.1 新增）**：`DocumentSection` 当前只有 `(Text, Heading, HeadingLevel, Page)`（`Api.Contracts/Documents/IDocumentTextExtractor.cs:11-15`），需先扩契约新增可空 `Html`（或独立 `DocumentTableSection`），再改造 `Extraction/Tables/TableMarkdownWriter`；`Html` 不参与坐标契约校验（仅 `Text` 参与）。
- 验收：HTML 结构用例（colspan/rowspan/caption）；`Text` 坐标契约不受影响。

#### 4.3.5 页内坐标对齐（P2，依赖 D10 二期）

- OCR 识别框与原生字符做 `matchCharsToBoxes` 对齐，chunk 落 `Top/Left`（可空）；为原文页内高亮铺路。
- **契约前置（v1.1 新增，工作量大于 v1.0 预估）**：`OcrRecognitionResult` 只有 `(string? Text, FailureKind)`，**OCR 无任何 box 数据**；文字层的 `PdfTextWord(Text,Left,Top,Right,Bottom)`（`Extraction/Layout/PdfTextLines.cs:8-16`）与 `YoloBox`（`YoloVision.cs:6`）均为 `internal`，未上契约。要做对齐必须：① 扩 `Api.Contracts/Documents` 的 OCR 返回结构携带字符框；② 改造 `PaddleOcrEngine` 输出框；③ 文字层路径把 `PdfTextWord` 上契约。
- **字段**：chunk 已有 `Page`（int?），新增 `Top`/`Left`（可空 double）；**不新增 `page_no`**（与 `page` 重复）。
- 验收：构造扫描页用例断言坐标落库；文字层与 OCR 两条路径各一例。

### 4.4 知识召回（F4）

**现状（v1.1 核验后修正）**：向量 + 关键词双通道，RRF k=60（`Application/AiVectorRrf.cs:10`，分数 `1/(k+rank)` 累加后按 `Score/maximum` 归一化，`:11-12` 注释明确"跨通道原始分数不可比"）；rerank 可选（送排只用 `Row.Content`，`AiKnowledgeRetriever.cs:561-564`）；RedundancyFilter → MMR → ContextBudget → LostInTheMiddle 后处理链（`ApplyPostRetrievalAsync:645-744`）；权限检索前收窄（`:110-117`）；空结果降级已存在（`:258-291`，开关/系数 `AiOptions.cs:416-423`）；元数据过滤已存在（`:133-159`）；trace 收集器 `Retrieval/RetrievalTraceCollector.cs`。

**目标**：融合权重可调、纯向量可表达、父子提升、rank feature 与 term weighting 落地、降级策略对齐。

#### 4.4.1 加权融合（P1，D3）

- 新增 `AiVectorWeightedFusion`：`sim = (1-vw)·tsim + vw·vsim`；`vw` 来源：库级 `VectorSimilarityWeight`（缺省全局 `Ai:Rag:VectorSimilarityWeight`，默认 0.3）。
- **通道分数口径（v1.1 修正，勿新造）**：
  - `tsim` **直接复用** `AiKnowledgeKeywordSearch.Rank`（`:144-181`）已输出的 0..1 归一化分（`:179`），该分数已按 `KeywordChannelWeight`（默认 0.8，正文恒 1）对 `content`/`keywords`/`questions` 加权；
  - `vsim` 为余弦相似度截断到 0..1；
  - **必须显式推翻 `AiVectorRrf.cs:11-12` 的"跨通道分数不可比"前提**，在代码注释与本文档中说明：可比性建立在"两侧都已归一化到 0..1"之上，若未来任一通道改口径需同步复核。
- `AiVectorRrf` 保留但仅 `FusionMode=Rrf` 时启用；默认 `WeightedSum`。
- **实现约束**：融合保持为**独立纯函数/静态类**（便于纯单测，参考 `AiVectorProviderTests.cs:175,195` 直测 `AiVectorRrf.Fuse` 的范式），不要把公式埋进 `AiKnowledgeRetriever`（9 个必需依赖，无法纯单测）。
- 验收：用例断言公式数值、权重边界（vw=0/1）、RRF 回退路径、`tsim` 复用口径（与关键词通道单独打分一致）。
- **实施记录（迭代 C 落地）**：`AiVectorWeightedFusion.Fuse` 为纯静态类，按库取 `vw`（库级覆盖 ?? 全局，截断 0..1），同分段跨通道取最高分不累加；检索器 trace 阶段由 `rrf` 改为 `fusion`，注记给出实际算法。离线召回评测（`MUDADMIN_RECALL_EVAL=1`）因默认口径变更重新基线化：Recall@1/3/5 = 0.8333/0.8889/0.8889、MRR = 0.8565（旧 RRF 基线 0.8333/0.8889/0.9167/0.8667，单条查询跌出 Top5）；新增 `RRF回退路径应保持改造前的召回指标` 用例，要求 `FusionMode=Rrf` 不低于同一基线。`FusionMode` 与 `VectorSimilarityWeight` 为类默认调优参数，不落配置文件；`ConfigConsistencyValidator` 校验取值域。

#### 4.4.2 VectorOnly（P1）

- 库级 `VectorOnly`（默认 false）：关键词通道不参与融合与候选；语义显式化，避免"关掉关键词"靠隐式配置（现状只有全局 `HybridSearchEnabled`，`AiOptions.cs:444`）。
- 验收：用例断言关键词通道零调用。
- **实施记录（迭代 C 落地）**：`vector_only=true` 的库在检索前从关键词目标集合剔除，全部可见库均为纯向量时 trace 关键词通道注记「可见知识库均为纯向量模式」；纯向量库融合权重强制为 1（域层同时拒绝「纯向量 + 非 1 权重」组合），避免向量分被无谓缩放。总开关 `HybridSearchEnabled=false` 仍全局生效。两个字段变更都不触发重建索引，`UpdateAsync` 已同步持久化全部库级覆盖字段（含 B 迭代遗留的预设/重叠百分比/问题开关/父子/解析档位/视觉模型）。

#### 4.4.3 按子块提升父块（P1）

- 见 4.2.3；检索侧实现 `RetrievalByChildren`，在 RRF/融合之后的候选聚合阶段执行。
- **与现状关系（v1.1 明确）**：现状检索期是**上下文喂养去重**（`AiKnowledgeRetriever.cs:339,344-350`，把 `ParentText` 喂给模型），不是候选聚合。新实现**替换**该段逻辑，不是叠加。
- 同样保持为独立可单测单元（`RetrievalByChildren.Promote(...)`）。
- 验收：用例覆盖父块注入、均值相似度、父缺失回落、候选去重。
- **实施记录（迭代 C 落地）**：`RetrievalByChildren.Promote` 为纯函数，在融合与后处理（去重/MMR/重排之后）执行，取最高分子块作引用、父块正文作上下文、组内子块均值作相似度，并按新分数重排、再走同一条预算裁剪；无 `parent_key` 的候选原样透传，父行缺失回落子块正文。父行通过新端口 `IAiKnowledgeRepository.ListParentContentsAsync` 按 `(document_id, parent_key)` + 当前代次 + `is_visible=false` 读取，读取异常时整体回落子块正文并记 trace `retrieval_by_children` 注记。用例：`RetrievalByChildrenTests`（分组/均值/缺失回落/无键透传/跨文档同键不合并/均值重排）与 sqlite 集成用例「父子命中的子块应去重并喂父块正文」。

#### 4.4.4 Rank Feature 与 Term Weighting（P1/P2）

- **Term weighting（P1）**：rerank token 拼接顺序 `content + title×2 + importantKeyword×5 + question×6`；`question` 字段来自 QA 分块（4.2.2，写入既有 `questions` 列）。仅在启用 rerank 时生效。
  - **前置依赖（v1.1 新增）**：rerank 送排现在只有 `Row.Content`（`AiKnowledgeRetriever.cs:561-564`）；`AiKnowledgeCitationRow`（`Application/Ports/IAiKnowledgeRepository.cs:113-128`）**没有** `Title`/`ImportantKeyword`，且检索期**不回表** `keywords`/`questions`（`AiKnowledgeKeywordChunk` `:130-136` 有这些字段但不在引用行投影里）。必须先扩 DTO + 仓储投影（`ListReadyCitationRowsAsync`），否则加权位无数据可拼。
- **Rank feature（P2）**：`final = fused + 10·tagScore + pagerank`；
  - `pagerank` 简化为块重要性：文档首页块 +0.5、标题块 +0.3、手动块 +0.5（手动块已随 4.2.5 移除，改为"QA 块 +0.3"或直接去掉该档）；可配 `Ai:Rag:RankFeatureWeights`；
  - `tagScore = (Σ w_q[t]·sc[t]) / sqrt(Σ sc[t]²·Σ w_q[t]²)`，查询侧标签权重来自元数据 schema 的 `important` 字段命中；
  - **前置依赖（v1.1 新增）**：`AiMetadataField`（`Domain/AiKnowledgeMetadataSchema.cs`）**没有 `important` 字段**，需先扩 schema 模型（并同步前端 schema 编辑器与 OpenAPI 基线）；
  - 仅 `RankFeatureEnabled=true`（库级，默认 false）启用。
- 验收：公式单测（含分母为 0 退化）；端到端用例断言排序变化。

#### 4.4.5 空结果降级（P2）

- 对齐 RagFlow 三级：首轮（关键词 minHits=默认、阈值=请求阈值）→ 为空则放宽（阈值 ×0.8、TopK ×2，minHits 减半）→ 仍空且非 VectorOnly 时纯向量兜底。
- 现有"放宽阈值 ×0.6 / TopK ×2 重试一次"（`AiKnowledgeRetriever.cs:258-291`）一步到位替换为三级策略。
- **连带改造清单（v1.1 新增，缺一即门禁红或行为错乱）**：
  1. `AiRagOptions.EmptyRetryEnabled/EmptyRetryThresholdFactor/EmptyRetryTopKFactor`（`AiOptions.cs:416-423`）语义与默认值；
  2. `ConfigConsistencyValidator.cs:433-443` 的跨键校验；
  3. `backend/config.manifest.json:20` 的 `Rag:EmptyRetryEnabled` 登记（该键是**部署决策项**，落文件，需保持登记一致）；
  4. trace 的 `degraded_retry:` 前缀常量（`AiKnowledgeRetriever.cs:42`）与 `AiKnowledgePreviewTrace` 字段（`Dtos/AiKnowledgeDtos.cs:121-129`）——三级需要能区分"放宽轮"与"纯向量兜底轮"；
  5. 埋点 `Api.Contracts/Ai/AiKnowledgeMetrics.cs:65`；
  6. 需求基线 FR-12.1 与其验收（见 §5.6）。
- 验收：用例覆盖三级触发顺序；trace 能区分三轮；查询向量只计算一次复用（不因重试重复调用 embedding）。

#### 4.4.6 关键词通道术语一致性（P1，合并 BUG-03）

- 见 BUG-03；统一 `FullTextTerms` 来源，并在关键词通道输出 `tsim` 归一化分数（**复用既有 `AiKnowledgeKeywordSearch.Rank`，不新造**，供 4.4.1 融合消费）。

### 4.5 知识检索与展示（F5）

**现状（v1.1 核验后修正）**：preview 双模式 + trace 面板 + 引用卡片/弹窗（snippet + 下载）；分段抽屉已有 chunk 级定位高亮（`knowledge-chunks-drawer.vue`，`locateChunkHint`/`clearLocate`，`:219-221`）；位置字段已四处贯通（chunk `StartPosition/EndPosition/Heading/Page` → `AiKnowledgeCitationRow` → `AiKnowledgePreviewItem` → 前端 `model.d.ts`）；**但 `AiChatCitation`（`Api.Contracts/Ai/AiDtos.cs:140-149`）无任何位置字段**，引用弹窗无法定位；元数据过滤**后端已是结构化条件**（`AiMetadataFilterCondition` + `AiMetadataOperators` 14 个操作符，`Api.Contracts/Ai/AiKnowledgeContracts.cs:260-297`），只有前端 `verify-panel.vue:98,187-191,344-348` 是手写 JSON；引用为生成后断言（`MafAiChatClient.cs:999-1008`）；**prompt 中无任何引用格式约束**。

**目标**：答案可核查（引用闭环）、结果可定位（原文高亮）、调参可自助（可视化过滤 + 校验）。

#### 4.5.1 引用规范与 provenance 绑定（P0，D5）

- **提示词**：新增引用规范（参照 RagFlow citation_prompt 的"必须引用清单"）：数字/时间/因果/比较/定义/引语/预测/争议必须引用；列举逐项引用；每句至多 4 个；引用格式 `[ID:n]`，n 为注入片段的 1 基序号；禁止引用注入集合之外的内容。现状 context 只有 `<knowledge_context>` 包裹 + `[引用n]` 前缀（`AiKnowledgeRetriever.cs:336,351,376`），需替换为带序号的片段 + `[ID:n]` 规范。
- **绑定服务**：新增 `AiCitationBinder`（应用层，Contracts 暴露 `IAiCitationBinder`；Contracts 已有 `IAiCitationAccessChecker` 等 22 个 AI 契约文件，新增端口不触发门禁）：
  1. `ExtractCitedIds(answer)`：正则抽 `[ID:n]`，按首次出现去重；
  2. `ResolveAsync(ids)`：查库校验 chunk 存在、所属文档 `Ready`、库 `Enabled`、当前用户可见（复用 `ApplyVisibilityAsync` / `AiCitationAccessChecker` 口径）；
  3. `RewriteAnswer(answer, citations)`：marker 替换为正式引用标记（前端渲染锚点），越界 marker 直接删除（不还原为文本）；输出 `Citation` 列表（ChunkId、KnowledgeId、Snippet、Score、位置）。
- **链路改造**：`MafAiChatClient` 组装 context 时注入"片段 + 序号"；返回前调用 Binder 绑定；移除现有"生成后 RemoveAll"兜底（保留为防御性断言，见 BUG-06）。
- **历史会话**：`AiCitationAccessChecker.FilterAsync` 口径不变，继续复核历史引用可见性。
- **位置字段（v1.1 新增）**：`AiChatCitation` 加位置字段会变更 `AiCitationJson` 落库格式（`Api.Contracts/Ai/AiDtos.cs:152+`）与前端去重键 `aiChatCitationKey`（`frontend/packages/core/src/ai/chat-citation.ts`）—— 三处必须同步改（未发布，可一步到位）。
- **token 预算**：注入片段总量受 `Ai:Rag:CitationContextTokenBudget`（默认 4000 token，按 D12 只加 Options 属性）约束，超预算从低分片段裁剪。
- 验收：用例覆盖合法绑定、越界删除、可见性过滤、预算裁剪、历史复核、Agent 多库作用域；prompt 规范经一次人工评审。

#### 4.5.2 原文定位与高亮查看器（P1，D10 一期）

- **字段现状（v1.1 修正）**：chunk 已有 `StartPosition/EndPosition/Heading/Page`（`Domain/AiKnowledgeChunk.cs:36-45`），检索行/预览 DTO/分段 VO/前端类型均已贯通。**不需要"补充 PageNo"**（会与既有 `Page` 重复命名）。真实缺口是：① `AiChatCitation` 无位置字段（引用弹窗无法定位）；② 无字符区间级高亮（现有抽屉只做行级高亮）；③ 无 PDF 页码跳转。
- 前端（管理端）：
  - 分段抽屉升级为"原文视图"：txt/md/csv 直接文本高亮命中区间；docx 复用文档中心预览并尝试按段落定位；PDF 渲染并跳转到 `Page` 对应页（一期不要求页内精确高亮）；
  - 引用弹窗内"查看原文"跳转到同一视图并高亮对应 chunk 区间。
- **依赖取舍（v1.1 新增）**：admin 已依赖 `@vue-office/pdf`（catalog 2.0.10），`frontend/pnpm-workspace.yaml` catalog **无 `pdfjs-dist`**。先评估 `@vue-office/pdf` 能否满足"跳页 + 区间高亮"；不能满足再引入 `pdfjs-dist`（走 catalog、动态 import 懒加载）并在方案中说明取舍理由。
- 验收：手工验收清单（三种格式跳转高亮）；**纯函数单测**覆盖区间计算与页码换算（参考现有 `__tests__/knowledge-chunks-drawer.test.ts` 范式），不把验收全压在手工上。

#### 4.5.3 元数据过滤校验与可视化（P1）

- **范围修正（v1.1）**：后端**早已是结构化条件**（`AiMetadataFilterCondition(Key, Op, Value)` + `AiMetadataOperators` 14 个操作符 + `MetadataFilterEvaluator` 193 行，含数值优先比较 `:169-192`），不需要"从手写 JSON 升级"。
- **真实后端缺口**：preview 控制器（`Controllers/AiKnowledgeController.cs:49-81`）只校验库数/问题长度/TopK/rerankKey 长度，**完全不校验 `metadataFilter` 的 key 是否属于库级 schema、op 是否合法**；`Application/AiKnowledgeValidators.cs` 中零命中；当前仅靠 `MetadataFilterEvaluator` 静默忽略未知 op（`:121-125` 返回 false）与 `MetadataKeys` 白名单（`:29-35`）。
- 修法：① 后端补 schema 校验（key 必须属于库级 `metadataSchema`，op 必须在 `AiMetadataOperators` 内，非法即 400 明确文案，不静默忽略）；② 前端 `verify-panel.vue` 把 `previewMetadataFilterJson` + `JSON.parse` 换成条件构造器（字段下拉来自 schema、操作符下拉、值输入）。
- 验收：用例覆盖非法字段拒绝、操作符矩阵、枚举字段取值校验；前端组件单测。

#### 4.5.4 预览结果导出（P2）

- **范围收敛（v1.1）**：与 §1.3 非目标统一——**只做导出，不做评测集与命中率报表**。
- `POST ai/knowledge/{id}/preview/export`：导出预览结果为 Excel/CSV（问题、命中 chunk、分数、引用证据）；复用既有 `IExcelExporter` / `IExportNaming`（控制器已注入，`Controllers/AiKnowledgeController.cs:34-35`）。
- 召回质量回归由既有 `tests/MudAdmin.Modules.AiKnowledge.Tests/Fixtures/recall-baseline.json` + `recall-dataset.csv` 评测用例承担（当前需 `MUDADMIN_RECALL_EVAL=1` 才跑，非门禁）——**本方案要求把它纳入交付门禁**（见 §5.5）。
- 验收：导出用例；权限复用 `ai:knowledge:query`。

---

## 五、架构落点与工程规范

### 5.1 分层落点

| 变更 | 程序集 | 落点 |
| --- | --- | --- |
| QA 预设 / 父子隐藏父行 / 标题护栏 | Modules.AiKnowledge | `Application/Chunking/*`（`KnowledgeChunker` 扩展预设映射）；`Domain/AiKnowledgeChunkingPresets` 扩展取值；标题护栏在 `MudAdmin.Documents/Extraction` |
| 融合 / rank feature / 降级 | Modules.AiKnowledge | **新建** `Application/AiVectorWeightedFusion.cs`、`Application/Retrieval/RetrievalByChildren.cs`（保持纯函数/独立类以便单测）；`Application/AiVectorRrf.cs` 保留可选；降级改造在 `Application/AiKnowledgeRetriever.cs` |
| 父子检索提升 | Modules.AiKnowledge | `Application/AiKnowledgeRetriever.cs` 候选聚合阶段（替换 `:339,344-350` 上下文喂养逻辑）+ `Application/Retrieval/RetrievalByChildren.cs` |
| 引用绑定 | Modules.AiKnowledge（编排）+ MudAdmin.Ai（调用） | 端口 `IAiCitationBinder` 定义于 `Api.Contracts/Ai`（同目录已有 `IAiCitationAccessChecker` 等 22 个契约，新增不触发门禁），实现在模块 `Application/`；prompt 规范常量在 `MudAdmin.Ai/Chat` |
| 视觉转录 | **复用既有** `IPdfPageVisionTranscriber`（`framework/MudAdmin.Application/Ai/Ports`） | 实现 `MudAdmin.Ai/Chat/PdfPageVisionTranscriber.cs` 保持；**必须在 `AddMudAdminAiEmbedding`（执行端最小装配）补注册**，索引器按库级模型键经 `IAiModelCatalog` 取模型 |
| OCR 档位 / 解析参数 | Modules.AiKnowledge（档位定义）+ MudAdmin.Documents（抽取参数） | `Domain/AiKnowledgeDocument.cs:291-300`（`AiKnowledgeOcrMode` 静态类）+ 10 处引用点（见 §4.1.5）；`Extraction/DocumentTextExtractor` 按档位取预算 |
| 索引状态/进度/取消 | Modules.AiKnowledge | `Application/AiKnowledgeIndexer.cs`、`Jobs/AiKnowledgeIndexJob.cs`、`Domain/AiKnowledgeDocument` |
| 死信与告警 | Modules.AiKnowledge | `Application/AiKnowledgeVectorSynchronizer.cs`、`Domain/AiKnowledgeVectorDelete.cs`（复用既有 `Attempts`，新增 `DeadLetter`/`DeadLetteredAt`）；通知在 Job/Indexer 收口处经 `IMessageService` 发出 |
| 配置 | SharedKernel | `AiOptions`（`AiRagOptions`，`:273-520`，现有约 60 个属性）新增属性；按 D12 区分"调优参数"与"部署决策项" |
| 前端 | frontend/admin | `views/system/ai-knowledge/**`（进度、取消、原文视图、过滤构造器、导出） |

> 硬约束：模块只引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions（`ArchTests/InfrastructureBoundaryTests.cs:89-113` 硬编码白名单）；端口与适配器职责不得对调；新增 API 落入既有 OpenAPI 分组；日志走 `[LoggerMessage]`；时间用 `TimeProvider`；中文文案。**不新增任何程序集引用**（新增即门禁红，白名单是测试源码里的硬编码常量，需改测试代码）。

### 5.2 数据模型变更（CodeFirst 自动同步，无迁移脚本）

| 表 | 新增列 | 用途 |
| --- | --- | --- |
| `ai_knowledge` | `default_ocr_mode`、`vector_similarity_weight`、`fusion_mode`、`vector_only`、`parent_child`、`rank_feature_enabled`、`visual_model_key`、`filename_embed_weight` | 库级调参（D1/D3/D4） |
| `ai_knowledge_document` | `index_stage`、`index_progress`、`cancel_requested` | 进度与取消 |
| `ai_knowledge_chunk` | `parent_key`、`is_visible`、`top`、`left`（**复用既有 `questions` / `page`，不新增 `question` / `page_no` / `chunk_order_int`**） | 父子 / 页内坐标 |
| `ai_knowledge_chunk`（删除） | `parent_content` | 随 D4 隐藏父行模型下线（`TextChunk.ParentText` 同步删除） |
| `ai_knowledge_vector_delete` | `dead_letter`、`dead_lettered_at`（**`attempts` 已存在**，`Domain/AiKnowledgeVectorDelete.cs:15`） | 死信（D8） |
| `ai_knowledge_index_outbox`（现有） | 无 | BUG-01 撤销，无改动 |

索引：`ai_knowledge_chunk(parent_key)`、`ai_knowledge_chunk(is_visible)`、`ai_knowledge_document(cancel_requested)` 由实体映射声明，CodeFirst 自动建。**注意** `uk_ai_knowledge_chunk_document_no(document_id, chunk_no, index_generation)`（`AiKnowledgeEntityMappings.cs:130`）要求父行也占 `chunk_no`。

**库级新字段配套（v1.1 新增，缺一即门禁红或并发错乱）**：`AiKnowledge` 是 `ConcurrencyEntity`，每个新字段需配套：① 领域 `ChangeXxx()` 方法（不变量写在领域行为，Handler 禁止逐字段装配）；② `Application/AiKnowledgeValidators.cs` 校验；③ OpenAPI 基线更新；④ 若是权限相关则同步权限目录与模块安装种子。**digest 归属**：`parent_child` / `default_ocr_mode` / `filename_embed_weight` / `qa` 预设计入 `ComputeIndexDigest`（D11）；`vector_similarity_weight` / `fusion_mode` / `vector_only` / `rank_feature_enabled` / `visual_model_key` 属查询期或运行期参数，**不计入**（对齐 `RerankModelKey` 既有约定）。

### 5.3 配置清单（按 D12 区分两类）

**A. 调优参数 —— 只加 `AiRagOptions` 属性，默认值写在类里，不落 `appsettings.Shared.json`、不登记 `config.manifest.json`**（`appsettings.Shared.json:101` 已确立"Rag 全部算法调优参数不再落文件"，且 `ConfigManifestArchitectureTests` G-2 要求登记的键必须真实存在）：

| 配置键 | 默认 | 消费方 |
| --- | --- | --- |
| `Ai:Rag:VectorSimilarityWeight` | 0.3 | AiVectorWeightedFusion |
| `Ai:Rag:FusionMode` | WeightedSum | Retriever |
| `Ai:Rag:VisionMaxPages` | 50 | Vision 预算 |
| `Ai:Rag:VisionBudgetSeconds` | 120 | Vision 预算 |
| `Ai:Rag:OneChunkSoftLimit` | 200000 | one 预设护栏 |
| `Ai:Rag:PageChunkSoftLimit` | 8000 | presentation 告警 |
| `Ai:Rag:CitationContextTokenBudget` | 4000 | 引用注入预算 |
| `Ai:Rag:RankFeatureWeights` | 首页0.5/标题0.3/QA0.3 | rank feature |
| `Ai:Rag:IndexProgressParseWeight` / `ChunkWeight` / `EmbedWeight` / `SyncWeight` | 15/25/55/5 | 进度展示 |

**B. 部署决策项 —— 落 `appsettings.Shared.json` 并登记 `config.manifest.json`（`{section, consumer, keys[], dynamic?}`，键是相对 section 的路径）**：

| 配置键 | 默认 | 消费方 |
| --- | --- | --- |
| `Ai:Rag:VisionTranscriptionEnabled` | false | 视觉转录总开关（关闭时 Vision 档降级为 Enhanced） |

跨键组合校验加进 `ConfigConsistencyValidator`（`framework/MudAdmin.Infrastructure/Configuration/ConfigConsistencyValidator.cs`，范式参考 `:285-297` overlap/target、`:366-372` ParentChild、`:339-343` rerank 体积、`:433-443` 空结果降级）：`VectorOnly=true` 时 `VectorSimilarityWeight` 必须为 1；`VisionTranscriptionEnabled=false` 时库级 `VisualModelKey` 无效（只告警）。

### 5.4 契约与 OpenAPI

- 新增 DTO 只增不改：`CancelIndexCommand`、`AiKnowledgeDocumentProgressVo`、`CitationBoundResult`、`MetadataFilterConditionDto` 等；`AiKnowledgePreviewItem` 扩展字段（一步到位允许变更，同步更新 ContractTests 黄金报文基线）。**删除** v1.0 的 `BatchUploadDocumentsCommand`（对应能力已撤销）与 `RetrievalEvalCaseDto`（评测收敛为仅导出）。
- **OpenAPI 分组修正（v1.1）**：只有 auth / system / resource / workflow / tool 五组（`hosts/MudAdmin.Api/OpenApi/OpenApiGroupExtensions.cs:20-29`），`/ai` 前缀归入 **resource** 组（`:23-24`）。新增 action 无需改分组，但 `OpenApiGroupContractTests` 会对未归组路径直接红。
- 写操作按规范加 `[OperLog]` 与 `[RequirePermission]` 资源位（范例：`Controllers/AiKnowledgeController.cs:195-201` 的 `BatchReprocess`：`[HttpPost("{id:long}/documents/batch-reprocess")]` + `[RequirePermission("ai:knowledge:document:reprocess")]` + `[OperLog("批量重新索引知识文档", BusinessType.Update, Action="批量重新索引", Target="知识文档")]`）。新增权限码必须同步权限目录与模块安装种子。
- 读侧实现必须在 `ReadModels/AiKnowledgeQueryHandlers.cs`（Application 内禁止查询实现与 FreeSql 签名）。
- 长整型对外字符串化等既有 JSON 约定不变。

### 5.5 测试门禁

- `tests/MudAdmin.Modules.AiKnowledge.Tests`（xunit + **NSubstitute** + `Xunit.SkippableFact` + FreeSql SqliteCore）：每个 BUG 与新能力至少 1 个用例。重点单测：融合公式（纯函数，参考 `AiVectorProviderTests.cs:175,195`）、QA 规则、父子提升（`RetrievalByChildren.Promote` 纯函数）、引用绑定、术语构造、容量前置校验（spy `IEmbeddingClient` 断言 `DidNotReceive`，参考 `AiKnowledgeIndexerTests.cs:31,93-94`）。
- **可单测性约束**：`AiKnowledgeRetriever` 有 9 个必需依赖（`:29-39`），现有覆盖全走 sqlite（`AiKnowledgeRetrievalSqliteTests.cs`、`MetadataRetrievalSqliteTests.cs`）。**新增的融合、父子提升、三级降级必须保持为独立纯函数/独立类**，否则只能做 sqlite 集成级用例。
- **PG 用例**：现有 Trait 只有 `Requires=Redis|MySQL|S3|Qdrant|Docker`，**无 PG 标记**；`PgVectorVectorStoreTests.cs` 是离线 SQL 构造断言。真连 PG 需新增 `Requires=Postgres` Trait + `Skip.If`（`Requires` 值不受门禁约束，可自由新增；`Category` 仅对 `tests/MudAdmin.IntegrationTests` 强制）。
- **召回回归必须入门禁**：现有 `Fixtures/recall-baseline.json` + `recall-dataset.csv` 需 `MUDADMIN_RECALL_EVAL=1` 才跑（非门禁）。加权融合、父子提升、三级降级都会改变召回行为，**交付时必须跑该评测并把结果写入交付说明**。
- **真模型/资产用例**：版面/TSR/OCR 依赖 `onnx/` 资产、视觉转录依赖模型端点，必须 `Skip.If(...)` 显式跳过，禁止 `if (!ready) return;` 冒充通过。
- `tests/MudAdmin.ArchTests`：20 个测试类（Layering / Dependency / InfrastructureBoundary / SeedData / ConfigManifest / ConfigConsumption / TestSuiteManifest / AiOrchestration / Authorization / BrandNaming / DateTime / DirectoryLayout / IdentifierNaming / JsonSerialization / MenuI18nSeed / OperLogDeclaration / SchedulingConfig / Transaction / Translation / WorkflowNaming / WorkflowStructure）。新增端口到 `Api.Contracts/Ai` 不触发失败；**新增任何程序集引用立即红**。
- `tests/MudAdmin.ContractTests`：基线在 `Baselines/{openapi.baseline.json, golden-payloads.json, permissions.baseline.json}`；更新流程是 **`backend/tools/contract-gate.ps1 -UpdateBaseline`**（内部置 `MUDADMIN_CONTRACT_UPDATE=1`），**不是** `dotnet test` 的参数；语义为"只允许新增，禁止变更/缺失"。
- 离线集成（`Category=Component`）：索引→检索→引用全链路用例（sqlite 通道），外部 store 用例维持 `Skip.If`。
- 收尾 `backend/tools/gate.ps1`（Fast）全绿；发布前 `-Profile Full`（追加 `Category=E2E` + 覆盖率阈值 + 代码生成冒烟）。**注意**：`gate.ps1` 自动发现 `tests/**/*.csproj` 并逐个 `dotnet test --no-build`（不加 filter），Fast 下模块测试工程不过滤，`QdrantLiveTests`（`Category=E2E`）也会跑、靠 `Skip.If` 跳过；`gate.ps1` **不调用** `contract-gate.ps1`，契约基线需单独跑。

### 5.6 连带修订（v1.1 新增，v1.0 完全遗漏）

| # | 事项 | 说明 | 优先级 |
| --- | --- | --- | --- |
| C1 | **索引 digest 维度扩展** | `AiKnowledgeIndexer.ComputeIndexDigest`（`:281-300`）已含分块配置、策略/预设、增强开关、元数据 schema、Embedding 模型键、OCR 模式。必须新增：`qa` 预设、父子隐藏父行模型版本、文件名加权 `w`；否则重索引会命中旧摘要并**复用旧分段**，新能力静默失效。 | **P0（迭代 A）** |
| C2 | **执行端（JobWorker）端口装配** | `Program.cs:59` 只调 `AddMudAdminAiEmbedding`；视觉转录端口必须在执行端最小装配中注册，否则 Vision 档索引不可用（见 §4.3.1）。 | **P0（迭代 B 前置）** |
| C3 | **需求基线同步** | 修订 `docs/需求说明-06-AI知识库.md`：FR-10.3（父子 `ParentText` 验收 → 改为隐藏父行模型）、FR-12.1（空结果降级三级 + trace 口径）、FR-9.9（`ocrMode` 档位 + `enhancedOcr` 布尔入参改造）、FR-11.1（`questions` 字段新增 QA 来源语义）、FR-2.4/FR-2.5（文档状态新增 `Cancelled`；「取消中」为派生态不落库）、FR-2.13（摘要携带索引进度快照，进度变化也刷新）、FR-2.18（批量重索引纳入 `Cancelled`）、新增 FR-2.22（索引进度）/ FR-2.23（主动取消）、FR-3.2（融合由 RRF 改加权求和）、FR-4.1（引用新增位置字段）。 | P1（随对应迭代） |
| C4 | **库级字段配套** | 领域 `ChangeXxx()` + Validator + OpenAPI 基线 + 权限目录/安装种子（见 §5.2）。 | 随字段落地 |
| C5 | **配置治理口径** | 调优参数不落文件、不登记 manifest（见 §5.3），避免 `ConfigManifestArchitectureTests` G-2 红。 | 随配置落地 |
| C6 | **复用而非新建** | 视觉端口复用 `IPdfPageVisionTranscriber`；`tsim` 复用 `AiKnowledgeKeywordSearch.Rank`；导出复用 `IExcelExporter`；位置字段复用 chunk 既有 `Page`/`StartPosition`/`EndPosition`。 | 全程 |

---

## 六、任务拆解与里程碑

| 迭代 | 范围 | 交付物 | 依赖 |
| --- | --- | --- | --- |
| **A：修复与地基** | BUG-02 / BUG-03 / BUG-04 / BUG-05 / BUG-07；C1 digest 维度扩展；F1.2 进度、F1.3 取消、F1.4 通知、F1.5 OCR 档位（D1）；C4/C5 字段与配置配套 | 缺陷清零；入库过程可见、可中止、失败有人管；OCR 档上线；digest 不再成为新能力的静默失效点 | — |
| **B：文档理解增强** | BUG-08；C2 执行端端口装配；F3.1 视觉转录（D2）；F2.2 QA 分块（D6/D7）、F2.3 父子隐藏父行（D4）、F2.6 标题护栏 | 扫描件/FAQ/强结构文档召回质量跃升 | A（OCR 档 + digest） |
| **C：检索增强与引用闭环** | BUG-06（含 Agent 多库作用域）；F4.1 加权融合（D3）、F4.2 VectorOnly、F4.3 RetrievalByChildren、F4.4 term weighting（含 DTO 前置扩展）、F4.5 三级降级、F4.6 术语一致性；F5.1 引用绑定（D5）、F5.2 原文视图（D10 一期）、F5.3 过滤校验与构造器 | 可调参的召回；答案可核查；结果可定位 | B（父子/QA 字段） |
| **D：体验与 P2 收口** | F2.4 文件名加权、F3.2 图注合并、F3.3 跨页合并、F3.4 表格 HTML（含契约扩展）、F3.5 页内坐标（含 OCR box 契约扩展）、F4.4 rank feature（含 schema `important` 字段）、F5.4 预览导出 | 全量能力对齐；差异化亮点 | C |

**已从范围移除（v1.1）**：BUG-01（不成立）、F1.1 批量上传 API（重复）、F2.1 children 二次细分（重复）、F2.5 手动分块（与 digest/坐标契约/自动重索引冲突）、F5.4 评测集与命中率报表（与非目标矛盾）。

迭代内并行建议：A 中 BUG-02/03/04 集中在索引器与关键词通道，可并行；C 中 F4.x 与 F5.1 可并行（前者改候选、后者改 prompt/绑定），但 F4.4 的 DTO 前置扩展需先落地。

**每迭代收尾**：`backend/tools/gate.ps1`（Fast）全绿 + `backend/tools/contract-gate.ps1` 契约基线审查提交 + 召回评测（`MUDADMIN_RECALL_EVAL=1`，C/D 迭代必跑）。

---

## 七、风险与对策

| 风险 | 等级 | 对策 |
| --- | --- | --- |
| **digest 未扩展导致新能力静默失效**（v1.1 新增） | 高 | C1 列入迭代 A 并先于 B/C 落地；用例断言"改 `qa` 预设/父子模型后 digest 变化且不复用旧分段"。 |
| **视觉转录在执行端端口不可解析**（v1.1 新增） | 高 | C2 列入迭代 B 前置；索引器对端口不可解析一律降级为保留 `UnreadablePages` + Warning，不阻断索引。 |
| 视觉转录带来模型调用成本与延迟 | 高 | 页数/时长双预算 + 部署级总开关默认关；成本计入 AI 用量通道（复用既有配额预留，执行端已注册）；超预算降级不阻断索引。 |
| 父子分块模型替换引发检索行为变化 | 中 | 一步到位切换（不留双模型）；灰度手段 = 库级 `ParentChild` 开关默认 false，验证后推全；回归用例覆盖旧场景；**召回评测必须跑**。 |
| 加权融合替换 RRF 后分数口径变化 | 中 | 融合公式单测固化；`FusionMode` 可回退 RRF；`tsim` 复用既有归一化口径不新造；ContractTests 观察检索 DTO score 语义说明同步更新。 |
| 引用格式改造影响既有对话体验 | 中 | prompt 规范 + Binder 双保险；保留旧断言为防御层；黄金报文用例先行；`AiChatCitation` 加位置字段牵动 `AiCitationJson` 与前端去重键，三处同步改。 |
| pg_trgm 修复涉及 PG 专属集成 | 中 | 新增 `Requires=Postgres` Trait + `Skip.If`，缺环境显式跳过；本机验证用 Docker 一次性库；离线先做术语构造单测。 |
| 前端 PDF 渲染引入体积/构建风险 | 低 | 先评估既有 `@vue-office/pdf`；确需 `pdfjs-dist` 则动态 import + 懒加载、catalog 统一版本、边界检查脚本通过。 |
| 大文档索引超时（Job 单批时长） | 低 | 进度写入点即心跳点；租约时长与索引批次解耦（沿用现有 `IndexLeaseMinutes`，必要时按库配置）。 |
| 库级字段增多导致并发与基线维护成本上升（v1.1 新增） | 中 | 每个字段配套领域方法 + Validator + OpenAPI 基线；查询期参数与索引期参数分表管理（是否入 digest），避免"改一个查询参数触发全量重索引"。 |

---

## 八、验收总览

| 类别 | 条目 | 验收方式 |
| --- | --- | --- |
| 缺陷 | BUG-02 ~ BUG-08（BUG-01 已撤销） | 对应用例全绿；BUG-02 断言零 embedding 调用；BUG-07 断言死信与通知 |
| 入库 | 进度 / 取消 / 通知 / OCR 档 | 单测 + 手工验收清单；取消后远端无残留向量、租约立即释放 |
| 分块 | QA / 父子隐藏父行 / 文件名加权 / 标题护栏 | 预设单测 + 块分布对比报告（固定语料）；`chunk_no` 唯一索引不冲突 |
| 解析 | 视觉转录 / 图注 / 跨页 / HTML / 坐标 | 构造样本用例（样本入库为测试夹具，不入库生产种子）；真模型用例按资产 `Skip.If` |
| 召回 | 加权融合 / VectorOnly / RetrievalByChildren / rank feature / 三级降级 / 术语一致 | 公式纯单测 + 端到端召回评测（`Fixtures/recall-baseline.json` + `recall-dataset.csv`，**纳入交付门禁**） |
| 展示 | 引用绑定 / 原文视图 / 过滤校验与构造器 / 导出 | 单测 + 手工验收（三端：admin/home/app 按既有形态）；区间计算等纯函数单测 |
| 连带 | digest 维度 / 执行端装配 / 需求基线同步 / 库级字段配套 | digest 变化用例；JobWorker 装配冒烟；`docs/需求说明-06` 修订 PR 一并提交 |
| 门禁 | `backend/tools/gate.ps1` Fast 全绿；`contract-gate.ps1` 基线审查；Full 抽检 | 本地脚本（仓库无 CI） |

> 本方案中所有行号引用基于 2026-12-09 工作区状态；实施时以类名/方法名为准进行定位。
>
> **v1.1 评审留痕**：本版所有"核验结论"均来自对工作区代码的只读核验（6 组并行），证据为文件路径 + 行号。若后续代码变动导致行号漂移，以类名/方法名为准；结论本身（如同事务、端口层级、分组归属）需重新核验后再引用。
