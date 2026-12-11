# RAG 知识库对标 RagFlow 差距收尾方案（第二轮）

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v1.1（含 2026-12-11 四视角评审修订） |
| 编制日期 | 2026-12-11 |
| 评审状态 | 已通过产品/架构/高级程序员/QA 四视角评审，结论见 §十 |
| 文档定位 | 基于《RagFlow vs MudAdminNet RAG 能力对比分析（2026-12-11，Go 原生重写版 main）》的**增量**修复与完善方案；不重复 PRD-20 v1.1 已立项条目，只覆盖其未触及的差距 |
| 适用阶段 | 项目未发布；无历史数据兼容负担，允许一步到位重构，不保留过渡代码 |
| 目标读者 | 产品经理、后端、前端、测试、架构评审 |
| 关联基线 | `backend/AGENTS.md`、`docs/需求说明-06-AI知识库.md`、`docs/PRD/PRD-20-RAG知识库缺陷修复与能力完善方案-v1.0.md`（含 v1.1/v1.2 实施定稿）、`docs/PRD/PRD-24-文档OCR能力缺陷修复与能力完善方案-v1.0.md`、RagFlow（`D:\Repos\ragflow`） |

* * *

## 摘要

第一轮（PRD-20 v1.1）已把工程底盘与大部分对标差距立了项，且多数已落地（QA 预设、隐藏父行、加权融合、VectorOnly、父子提升、rank feature、视觉转录、引用绑定、元数据过滤 UI、位置字段贯通等）。本轮审查（2026-12-11）在**最新代码**上复核后，剩余的差距收敛为三类：

- **缺陷（3 项）**：图表区域零产出导致图内信息不可检索（P0）；表格切块缺行粒度（P1）；候选规模配置被静默截断（P2）。
- **能力完善（6 项）**：图表语义进入索引（区域级视觉描述，P0/P1）、表格行粒度切块（P1）、版式增强（TOC/双栏/跨页表体，P2）、查询理解能力下沉到预览链路（P1）、rerank 分数归一化与候选上限收口（P2）、展示闭环（命中高亮 / 原文定位 / 三路相似度，P2）。
- **评审修正**：「推荐问」经复核**已具备**（`AiQuestionRecommender` + `MafAiChatClient` 已生成并下发），不重复建设，仅纳入回归验证；「运行缓存按库/代次失效」（原 G7）无对应设计与任务，裁定**移出本轮**列入 backlog（见 §十裁定 5）。
- **工程治理（随能力项一并交付）**：任何影响分段结果的变更必须同步进索引 digest；需求基线 `docs/需求说明-06` 同步修订；新增配置区分「调优参数」与「部署决策项」。

**转译策略**：RagFlow 的算法按本报告给出的口径直接转译为 C#，不引入其运行时依赖；改动收敛在 `MudAdmin.Modules.AiKnowledge`、`MudAdmin.Documents`、`MudAdmin.Ai`、`MudAdmin.Api.Contracts` 四个既有程序集内，不新增架构层。

**交付节奏**：迭代 E（缺陷收口）→ 迭代 F（图表语义）→ 迭代 G（表格粒度 + 查询理解 + rerank 收口）→ 迭代 H（版式与展示体验）。

---

## 一、背景与目标

### 1.1 背景

对照 RagFlow（Go 原生重写版）五个功能域复核后，结论与第一轮一致并进一步收敛：

1. **入库**：当前项目的租约 + 代次 + digest 复用 + 失败分类已优于 RagFlow 的 NATS 状态机路线；剩余差距只在「运行缓存生命周期治理」「重解析版本历史」「格式覆盖面」三项，均为 P2/P3，不阻塞。
2. **分块**：策略面已对齐（预设 + 递归 + 语义 + 标题树 + 隐藏父行），差距在**表格行粒度**与**块级摘要**两个参数化能力。
3. **PDF / 图片**：四级识别阶梯、印章、乱码、展平、诊断、预算分级已领先；**唯一实质性差距是「图形区域本身不产生产物」**——纯图（无文字层或文字未识别）在索引中完全不存在。
4. **召回**：后处理链（去重 / MMR / 预算 / LITM / trace）领先；差距在**查询理解只在智能体链路可用**（预览与工作台拿不到），以及 rerank 分数量纲未归一化。
5. **展示**：引用卡片、位置字段、trace、导出已具备；差距在**命中词高亮、原文内定位、推荐问**三件"最后一公里"体验。

### 1.2 本轮目标

1. 修复 3 项缺陷（见第三章），其中 BUG-01 为"数据丢失型"能力缺陷，优先级最高。
2. 补齐 6 项能力（见第四章），让图内信息可检索、表格切块可控、预览链路具备查询增强、答案可目视核查。
3. 所有分段语义变化同步扩展 `ComputeIndexDigest`，保证重索引真实生效。
4. 同步修订 `docs/需求说明-06-AI知识库.md` 与 OpenAPI / 权限 / 配置清单基线。

### 1.3 非目标

- 不做语料级评测平台（沿用 PRD-20 §1.3：仅导出 + 人工标注对比）。
- 不引入外部文档解析服务（mineru / docling 等），保持自研 DeepDoc 等价链路（ONNX 版面 + PaddleOCR）。
- 不做多模态以图搜图（向量仅存文本表征）。
- 不做文档版本历史与 diff（列入后续 backlog，见 §4.7）。
- 不改动既有事务边界、权限模型与分层约束。

---

## 二、现状核验基线（本轮代码复核结论）

> 本节事实均已在当前工作区代码上核验，作为方案依据。

### 2.1 已具备（PRD-20 / PRD-24 落地成果，本轮不再重复立项）

| 能力 | 证据 |
| --- | --- |
| 索引进度 / 取消 / 失败通知 / OCR 档位（Basic/Enhanced/Vision） | `Domain/AiKnowledgeDocument.cs`、`Jobs/AiKnowledgeIndexJob.cs`、`AiKnowledgeValidators.cs:20` |
| 视觉转录进入索引（不可读页逐页转录） | `Application/Indexing/AiKnowledgeIndexer.cs:446`（`ApplyVisionTranscriptionAsync`）、`Api.Contracts/Ai/IAiKnowledgeVisionTranscriber.cs`、`MudAdmin.Ai/Retrieval/KnowledgeVisionTranscriber.cs` |
| QA 预设 | `Domain/AiKnowledgeChunkingPresets.cs`（`Qa`） |
| 隐藏父行 + 按子块提升父块 | `Domain/AiKnowledgeChunk.cs:57-66`（`ParentKey`/`IsVisible`）、`Retrieval/RetrievalByChildren.cs` |
| 加权融合 / VectorOnly / rank feature / term weighting | `Retrieval/AiVectorWeightedFusion.cs`、`AiRerankTermWeighting.cs`、`RankFeature.cs` |
| 引用规范与 provenance 绑定 | `Retrieval/AiCitationBinder.cs` |
| 位置字段贯通（页码 + 字符区间 + 页内坐标） | `AiKnowledgeChunk.cs:39-55`（`StartPosition/EndPosition/Page/Top/Left`）、`Api.Contracts/Documents/IDocumentTextExtractor.cs`（`OcrTextLine` 行框） |
| 表格还原（Markdown / HTML）与跨页表格续接 | `Extraction/Tables/*`、`Extraction/CrossPageSectionMerger.cs`（表头一致即续接） |
| 引用卡片 / 弹窗 / 召回工作台 / 导出 | `packages/ai/src/views/components/chat-citations.vue`、`admin/src/views/ai-knowledge/components/recall-workbench.vue` |

### 2.2 真缺口（本方案范围）

| # | 缺口 | 证据 |
| --- | --- | --- |
| G1 | 纯图形区域零产出：Figure 区域仅在区域文字非空时产出 section | `Extraction/DocumentTextExtractor.cs:1148-1156`（`if (text.Length > 0)` 才 `sections.Add`）；同类：Table `:1139-1147`、Seal `:1157-1163` |
| G2 | 表格切块无行粒度：整表为一个 section，随后由通用策略切块；无"每块行数上限 + 表头复制" | `Extraction/DocumentTextExtractor.cs:1139-1147`（Table 降级）、`Tables/TableMarkdownWriter`；`Chunking/KnowledgeChunker.cs:396`（`Table => RecursiveChunkingStrategy`）；既有 `RecursiveChunkingStrategy.TrySplitTable`（`:151-250`）只识别 Markdown 管道表，区域表格文本不命中；`KnowledgeChunker.cs:93` 的 B3 短路还会让小表整篇成块 |
| G3 | 目录页 / 双栏阅读顺序无可识别信号 | 全仓无 TOC 检测（`grep toc` 零命中）；`Layout/RegionOrderer.cs` 仅有"同一落点先左后上"注释，无显式分栏 |
| G4 | 查询增强只在智能体链路可达：`AlternativeQueries` 仅由 `MafAiChatClient.ExpandQueriesAsync` 填充，preview 请求永远为空 | `Api.Contracts/Ai/AiKnowledgeContracts.cs:318-326`；`MudAdmin.Ai/Chat/MafAiChatClient.cs:1302-1318` |
| G5 | rerank 分数量纲未归一化；候选上限硬钳 1..100 且无告警 | `Retrieval/AiKnowledgeRetriever.cs:147,262,343`（`Math.Clamp(..., 1, 100)`）；**同类钳制还有 `:296,:297`（空结果重试 TopK/关键词候选）与 `:650`（关键词通道 limitOverride）**，BUG-03 需一并收口 |
| G6 | 展示无命中高亮、无原文内定位 | `packages/ai/src/views/components/chat-citations.vue:50-52`、`chat-citation-modal.vue:109-113`、`admin/.../knowledge-chunks-drawer.vue:293-295` 均纯文本 snippet；前端 chunk 模型（`admin/src/api/ai/knowledge/model.d.ts:239-258`）与后端 `AiKnowledgePreviewItem` 均缺 `Top/Left`，已有字段未用于视图定位。**「推荐问」不属缺口**：`AiQuestionRecommender` 已在对话主链路生成并经 SSE `recommendations` 下发，前端 `chat-message-list.vue:268-276` 已渲染（复核修正，见 §4.6.3） |
| G7 | ~~运行缓存无"按库 / 按代次"失效语义~~（**已裁定移出本轮**） | `MudAdmin.Ai/Caching/DistributedEmbeddingCache.cs` 仅 TTL 语义；无对应设计章节与迭代任务，为避免范围失控列 backlog（§十裁定 5） |

---

## 三、缺陷修复清单

> 优先级：**P0** = 功能不可用 / 数据丢失；**P1** = 明确能力或健壮性缺口；**P2** = 优化项。

### BUG-01（P0）纯图形区域零产出，图内信息不可检索

| 项 | 内容 |
| --- | --- |
| 现象 | 版面识别出的 Figure 区域，若区域文字为空（纯示意图、截图、无文字图表、文字未被 OCR 命中的扫描图），**完全不产出 section**，只累加 `Diagnostics.FigureCount`。结果：图形里的信息在索引中不存在，任何检索都召不回；用户只有"文档已索引成功"的假象。 |
| 证据 | `backend/framework/MudAdmin.Documents/Extraction/DocumentTextExtractor.cs:1150-1158`：`case DocumentRegionKind.Figure: if (text.Length > 0) { run.FigureCount++; sections.Add(...) } continue;`。同类问题：Seal 区域文字为空时同样跳过（`:1160-1168`，但印章另有识别路径，影响小）。 |
| 影响面 | 所有含图的 PDF / PPTX / DOCX（图纸、报表截图、产品手册、学术论文插图），是知识库"文档理解深度"的直接短板，也是与 RagFlow `vision_enhancement` 的核心差距。 |
| 修法 | 见 §4.1（区域级视觉描述）：Figure/Table 区域即使无文字也产出带语义描述的 section，并把描述送入**关键词通道与摘要**（不进正文、不作为可引用主体，守住坐标契约与引用可核查性）。 |
| 验收 | 构造含纯图形页的 PDF：① 产出 Figure section 且 `SemanticDescription` 非空；② 该描述可被关键词通道召回；③ 图注配对与 `FigureCount` 诊断不受影响。真模型用例按 `onnx/` 资产存在性 `Skip.If(...)`。 |

### BUG-02（P1）表格切块无行粒度，表头信息无法复用

| 项 | 内容 |
| --- | --- |
| 现象 | 表格无论大小都作为一个整体 section 进入通用分块：小表浪费块预算、大表被 `Recursive` 硬切后**每片丢失表头语义**；且 Excel 宽表 / 长表没有"按行打包"的可控参数。RagFlow `TableChunker.rows_per_chunk`（每块 N 行 + 复制表头/caption）正是此能力的成熟形态。 |
| 证据 | `Extraction/DocumentTextExtractor.cs:1138-1146`（无结构网格 → 整块区域文本）；`Tables/TableMarkdownWriter` 输出整表；`Chunking/KnowledgeChunker.cs` 与 `AiKnowledgeChunkingPresets.Table` 无行数维度。 |
| 修法 | 见 §4.2：库级 `TableRowsPerChunk` + `table` 预设按行切片，表头写入 `PrefixText`（`Content == PrefixText + 区间切片` 不变量天然支持，引用高亮不错位）。 |
| 验收 | 用例覆盖：行数阈值上下界、表头复制、caption 入 `Heading`、跨页续接表仍按整表处理（不与行切冲突）、坐标契约逐块校验通过。 |

### BUG-03（P2）候选规模配置静默截断，无告警

| 项 | 内容 |
| --- | --- |
| 现象 | `TopK`、`RerankCandidateLimit`、关键词候选上限全部被 `Math.Clamp(..., 1, 100)` 硬钳。运维把 `Ai:Rag:RerankCandidateLimit` 配成 200（期望更大重排候选）时**不报错、不告警、不生效**，属于"配置写了等于没写"的静默失败，与仓库"静默失败比缺失更危险"的基调相悖。 |
| 证据 | `Retrieval/AiKnowledgeRetriever.cs:147`（TopK）、`:262`（关键词候选）、`:343`（重排候选）；默认值 `AiOptions.cs:573`（`HybridSearchCandidateLimit=20`）、`:619`（`RerankCandidateLimit=20`）。 |
| 修法 | ① 上限提为命名常量 `MaxRetrievalCandidates`（默认 100，与产品口径一致并在注释 / 需求基线写明）；② `ConfigConsistencyValidator` 增校验：配置值 > 常量时**拒绝启动**并给出中文文案（"该值超出系统上限 N，请调整或联系管理员"）；③ **全部 6 处 `Math.Clamp(..., 1, 100)`（`:147/:262/:296/:297/:343/:650`）统一改走常量与显式告警**，不得只改其中 3 处留下同名静默钳制；④ 若确有超大库诉求，走独立的容量评估后再抬常量，不允许"悄悄钳住"。 |
| 验收 | 启动期校验用例（超限拒绝 / 边界放行）；检索用例断言实际候选数与配置一致。 |

---

## 四、功能完善设计

### 4.1 图表语义进入索引（P0，修复 BUG-01）

**目标**：图形区域"有地方可检索、有出处可回链"，同时不破坏既有坐标契约与引用可核查性。

#### 4.1.1 契约扩展（`MudAdmin.Api.Contracts/Documents`）

- `DocumentSection` 新增可空属性 `SemanticDescription`（string?）与 `RegionLabel`（string?，原始版面标签如 `figure`/`table`）：
  - `Text` 仍必须是原文精确子串（可为空串占位），**不变量不动**；
  - `SemanticDescription` 是机器生成的区域语义，**不参与坐标契约校验、不作为可引用正文**。
- 新增端口 `IDocumentRegionDescriber`（放 `Api.Contracts/Documents`，与 `IDocumentTextExtractor` 同目录）：
  ```csharp
  public interface IDocumentRegionDescriber
  {
      // 对给定区域裁剪图生成语义描述；模型未配置 / 不支持视觉 / 调用失败一律返回 null（不抛业务异常）
      Task<string?> DescribeAsync(ReadOnlyMemory<byte> regionImage, string modelKey,
          string? hint = null, CancellationToken ct = default);
  }
  ```
  参数刻意用 `modelKey` 字符串而非 `AiModelDescriptor`：`AiModelDescriptor` 定义在 `MudAdmin.Application/Ai/Ports`，而 `Api.Contracts` 禁止反向依赖（`LayeringTests` 会红）。实现侧（`MudAdmin.Ai`）用既有的模型目录契约按 key 解析。

#### 4.1.2 抽取侧改造（`MudAdmin.Documents`）

- Figure / Table 区域处理：**只要区域被识别就产出 section**（`Text` 允许为空串），携带 `Kind`、`Page`、`Top/Left`、`RegionLabel`。
- 区域裁剪：复用既有 `PdfPageRenderer`（抽取器已注入，`DocumentTextExtractor` 已用于整页渲染与 Vision 档），按 `region.Left/Top/Right/Bottom` 裁剪；Office 格式的图片形状直接用原始图片字节。
- 调用 `IDocumentRegionDescriber`：
  - 仅对 **Figure / Table / Seal** 三类区域调用（Body 不调用，成本可控）；
  - 预算：单文件区域描述数 ≤ `Ai:Rag:RegionDescribeMaxCount`（默认 20）、时长 ≤ `Ai:Rag:RegionDescribeBudgetSeconds`（默认 30s），超预算跳过并记 `DegradedReasons`；
  - 总开关 `Ai:Rag:RegionDescriptionEnabled` 属**部署决策项**（落 `appsettings.Shared.json` 并登记 `config.manifest.json`）。
- 描述落到 `SemanticDescription`；若区域同时有文字，`Text` 保留原文（引用优先用原文）。
- **诊断**：`DocumentExtractionDiagnostics` 增 `DescribedRegionCount` / `SkippedRegionCount`（只进日志与索引注记，不落库）。

#### 4.1.3 索引侧消费（`MudAdmin.Modules.AiKnowledge`）

- `KnowledgeChunker` 在组装块时，把 section 的 `SemanticDescription` 注入该块的 **`Keywords`**（英文逗号分隔前做分词清洗）与**新增的块级 `Summary`**（见 §4.2.3）。
- **引用口径**：含 `SemanticDescription` 的块仍是可见块，但其 `Content` 若为空则不允许被引用。
  - **领域不变量需同步放宽（评审新增）**：现 `AiKnowledgeChunk.Create`（`Domain/AiKnowledgeChunk.cs:87-90`）强制「正文不能为空」，与「纯图区域 `Text` 为空但需建块」直接冲突。裁定：仅当 `Keywords`/`Summary` 非空时允许 `Content` 为空，并记 `SemanticSource=region_description`；其余情况仍拒绝。
  - **向量文本回退（评审新增）**：`Content` 为空的语义块不得对空串调用 embedding；向量化文本取 `Summary + "\n" + Keywords`（摘要优先，无摘要用关键词），否则内置向量库扫描会因空向量跳过该行（`AiKnowledgeChunk.cs:95-100` 注释已指出该行为）。
  - **引用侧双道拦截（评审新增）**：`AiCitationBinder.ResolveVisiblePositionsAsync`（`Retrieval/AiCitationBinder.cs:122-144`）的可见性查询增 `!string.IsNullOrEmpty(chunk.Content)` 条件；检索侧构建引用时同样跳过空正文行。即"图内信息可搜到，但答案不能把模型描述当作原文引用"。
  - **空 `Text` section 下游影响面（评审新增，实施前必须逐项确认）**：`DocumentSection.Text` 改为可为空后，`CachedDocumentTextExtractor`、`CrossPageSectionMerger.HeaderEquals`、`QaChunkParser.Supports/Chunk`、附件路径（对话附件只用 `Text`）与 `SectionRegions.Build` 均假定 section 有文字。实施前先列出消费者清单并逐一回归，抽取侧不得让空 section 静默进入附件/QA 链路。
- **执行端装配（阻断级）**：`IDocumentRegionDescriber` 的实现放 `MudAdmin.Ai`（与 `KnowledgeVisionTranscriber` 同风格），必须在 `AddMudAdminAiEmbedding`（JobWorker 执行端最小装配）注册，否则索引链路解析失败；同时索引器对端口不可解析 / 模型未配置 / 调用失败一律降级为"保留区域 section + 记 Warning"，不阻断索引。
- **digest**：`DocumentExtractionPipeline.Version` 递增（语义变化）+ `RegionDescriptionEnabled` / 预算参数计入 `ComputeIndexDigest`，否则重建索引会复用旧分段导致新能力静默不生效。
  - **实施口径（评审修正）**：现 digest 已通过 `Extraction = BuildExtractionLimits(...)`（`AiKnowledgeIndexer.cs:606`）整体序列化 `DocumentExtractionLimits`，因此新增预算字段时**扩展该 record 与 `DocumentExtractionLimitsFactory`**即可自动进 digest；不要手写第二套字段列表（避免漂移）。

#### 4.1.4 安全与合规

- 视觉模型调用计入 AI 用量通道（复用既有配额预留端口，与 `KnowledgeVisionTranscriber` 一致）。
- 描述文本不得作为原文展示：前端“原文视图”中区域描述以独立样式（斜体 + “AI 描述”标签，文案注明“机器生成，非原文”）呈现，避免与原文混淆；**无任何正文的占位块**额外显示“无正文”占位文案。
- **展示与引用解耦**：描述经 `SemanticDescription`/`SemanticSource` 随分段 VO 透出（管理端「分段查看」抽屉），但引用装配（当轮 `AiCitationBinder` 与历史 `AiCitationAccessChecker`）以及检索上下文装配三处同口径排除空正文行，描述文本不会出现在答案引用里。

#### 4.1.5 验收

- 单元/集成：纯图区域产出 section 且描述非空；描述进入关键词通道后可被命中；引用断言拒绝空正文块；超预算跳过；端口缺失降级；坐标契约回归绿。
- 真模型用例按资产/端点可用性 `Skip.If(...)`（对齐 `backend/AGENTS.md` 约定）。

### 4.2 表格行粒度切块（P1，修复 BUG-02）

#### 4.2.1 参数与落点

- 库级新增 `TableRowsPerChunk`（int?，默认 null = 自动，沿用现状整表）；仅 `table` 预设生效。
- 领域方法 `ChangeTableRowsPerChunk()` + Validator（0 或 null 表示关闭，1–1000 合法）+ OpenAPI 基线更新。
- 落点：`KnowledgeChunker` 的 `table` 分支前置一个"表格行切片器"：对 `Kind=Table` 的 section，解析其 Markdown/HTML 行，每 N 个数据行一片。

#### 4.2.2 实现口径（严守坐标契约）

- 每片 **数据行区间**取连续原文切片 → `StartPosition/EndPosition` 精确；
- **表头行 + caption** 写入 `PrefixText`（`Content == PrefixText + 切片`），使引用高亮仍只覆盖数据行；
- `Heading` 记录 caption；`Page` 取起始页；
- 与 `CrossPageSectionMerger` 的关系：跨页续接后的整表再按行切片，避免两种粒度叠加。

#### 4.2.3 块级摘要（P2，独立子项）

> 评审裁定：本项依赖 `IAiKnowledgeChunkEnhancer` 契约扩展（新增 `Summary` 出参）与 embedding 文本拼接改造，工作量大于"顺手"，列为**迭代 G 的独立子项**，不与表格行切片捆绑验收。

- `AiKnowledgeChunk` 新增 `Summary`（可空，列宽 512）：索引期由块增强器（既有 `IAiKnowledgeChunkEnhancer` 管线）对超长块生成一句话摘要；
- 摘要进**向量拼接**（`Summary + "\n" + Content` 作为 embedding 文本，需在 digest 中体现）与**关键词通道**；
- 引用仍以 `Content` 为准，摘要不单独成引用。

#### 4.2.4 验收

- 行数边界、表头复制、坐标契约、`CrossPageSectionMerger` 组合、摘要进向量/关键词通道；`Summary` 长度护栏。

### 4.3 版式增强（P2，暂缓项）

> 收益集中在特定版式（论文 / 报告 / 标书），实现前需真模型资产，故列为 P2 并可整批延后，不阻塞迭代 E–G。

- **TOC 目录页识别**：基于"点线引导 + 页码右对齐 + 多行同构"启发式识别目录页，目录行不进入正文索引（或仅进关键词通道），避免目录噪声稀释召回。
- **双栏阅读顺序**：`RegionOrderer` 增显式分栏判定（按页面中线 + 栏内连通性），修正跨栏图/表与文字的排序。
- **跨页表体合并增强**：现 `CrossPageSectionMerger` 要求表头完全一致才续接（阈值 1.0，偏保守），可对"表头缺失的续页"按列数与首行数据类型做放宽匹配（保留人工抽检入口）。

> **实施裁定（2026-12-11）**：本节三项**整批延后**，本轮不新增 TOC 识别、双栏阅读顺序与跨页表体合并代码，作为交付 backlog 登记在 §十一。理由：收益集中于论文 / 报告 / 标书等特定版式，且需要真模型资产与人工抽检入口才能定阈值；本轮 E–H 的 P0 / P1 缺陷与展示闭环已全绿，延后不阻塞验收。既有 `PdfLayoutTests.内置版面模型应把双栏页面重排为左栏在前` 继续按环境显式 Skip，不以 `if (!ready) return;` 冒充通过。

### 4.4 查询理解能力下沉到预览链路（P1）

**目标**：让"改写 / 多查询扩展"从智能体私有能力变成知识模块的显式端口，消除 `AlternativeQueries` 的死字段状态。

- **契约**：`Api.Contracts/Ai` 新增 `IAiKnowledgeQueryExpander`：
  ```csharp
  public interface IAiKnowledgeQueryExpander
  {
      // 返回检索用变体（含原问题）；模型未配置/失败一律返回仅含原问题的列表（不抛）
      Task<IReadOnlyList<string>> ExpandAsync(string question, string modelKey, CancellationToken ct = default);
  }
  ```
  > 评审裁定（去冗余）：既有 `IQueryExpander` 定义在 `MudAdmin.Application/Ai/Ports/IQueryExpander.cs`（实现 `LlmQueryExpander`），知识模块受分层门禁不能引用 Application，故**保留本 Contracts 端口**；但 `MudAdmin.Ai` 的实现必须是 **`LlmQueryExpander` 内部指令的委托/抽取**，不得复制第二套 prompt（实施时先抽共享指令函数，再由两个端口共用）。命名上明确「知识模块专用端口」与「应用层端口」的分工，避免后续维护者误建第三套。
- **实现**：放 `MudAdmin.Ai/Retrieval`，复用既有 `LlmQueryCondenser`（多轮改写）与 `ExpandQueriesAsync`（多查询）的内部指令；模型键由库级 `QueryExpansionModelKey` 决定（缺省全局默认文本模型，不使用会话模型——预览无会话语义）。
- **消费**：
  - preview / 召回工作台请求新增可选 `EnableQueryExpansion`（默认 false，库级开关 `QueryExpansionEnabled` 控制是否出现该选项）；开启时由预览端调用端口生成变体并填入既有 `AlternativeQueries`，检索器无需改动；
  - **预览身份修复（评审新增，阻断级）**：`PreviewAsync` 当前固定传 `userId=0`（`AiKnowledgeRetriever.cs:54-62`），而查询增强要按用户计费/审计，必须改为透传真实登录用户 id；否则配额预扣无法归属、用量记录失真。
  - 智能体链路维持现状（继续由 `MafAiChatClient` 生成），两条链路共用同一实现，消除"字段只在一条链路有效"的不对称。
- **成本**：一次预览多一次文本模型调用，计入用量；开关默认关闭，避免"手一抖多花钱"。
- **验收**：端口单测（失败降级为原问题）；preview 用例断言变体经 `AlternativeQueries` 生效；开关关闭时零模型调用。

### 4.5 rerank 归一化与候选上限收口（P2）

- **归一化**：新增纯函数 `AiRerankScoreNormalizer`：把 reranker 原始分映射到与融合分同尺度（默认 min-max 到 [0,1]；单候选退化场景保持原分兜底），保证"换 rerank 模型不改变排序口径"。落点独立类，便于纯单测（对齐 `AiVectorWeightedFusion` 的既有约定）。
- **候选上限**：见 BUG-03，`ConfigConsistencyValidator` 显式校验，杜绝静默钳制（**含 `:296/:297/:650` 三处同类钳制**）。
- **验收**：归一化公式用例（含常数序列、单条候选）；候选上限启动校验用例。

### 4.6 展示闭环（P2）

#### 4.6.1 命中词高亮

- 后端：预览与引用 DTO 增 `HighlightRanges`（`IReadOnlyList<HighlightRange{Start,End}>`，UTF-16 下标区间，已按 snippet 合并去重）；由关键词通道命中 token 在 snippet 文本上计算（纯函数 `AiSnippetHighlighter`）。
- 脱敏口径：无原文权限时 snippet 为脱敏片段，区间基于**脱敏后文本**计算，避免越权泄露原文片段位置之外的信息。
- 前端：`chat-citation-modal.vue` 与工作台分段抽屉统一高亮渲染组件；区间计算/合并抽纯函数进 `__tests__/` 单测（参考 `knowledge-chunks-drawer.test.ts` 范式）。
  - **单一实现约束（评审新增）**：区间只在后端计算，前端只按 `HighlightRanges` 渲染，**禁止前端再实现一套分词/命中切分**（现成可复用的只有 admin 的展示层纯函数 `admin/src/views/ai-knowledge/utils/source-view.ts:46` `buildHighlightSegments`）；否则两次升级必然漂移。

#### 4.6.2 原文内定位查看器（在 PRD-20 §4.5.2 基础上收尾）

- 现状：后端 `Top/Left/Page` 已贯通到 DTO 边界，但**前端模型未声明 `Top/Left`**（`admin/src/api/ai/knowledge/model.d.ts:239-258` 仅有 page/start/end），抽屉只做行级高亮；`pdfjs-dist` 已在 catalog（5.7.284），可直接承担 PDF 页内渲染 + 按坐标画框。实施时先补前后端类型与查询投影，再接视图。
- 方案：PDF 走 `pdfjs-dist`（动态 import 懒加载，避免主包膨胀），按 `Page + Top/Left` 定位并在页内画高亮框；txt/md/docx 维持文本区间高亮。`@vue-office/pdf` 仅作降级预览，不作坐标绘制主力。

#### 4.6.3 推荐问与三路相似度（体验项）

- ~~推荐问~~（**复核修正：已具备，不重复建设**）：`IAiQuestionRecommender`/`AiQuestionRecommender` 已在回答后生成推荐问并经 SSE `recommendations` 下发（`MafAiChatClient.cs:249/486`），前端 `chat-message-list.vue:268-276` 已渲染。本项降级为**回归验证**（生成失败静默降级、不阻断回答），不新增代码。
- 三路相似度：`AiKnowledgePreviewItem` 增 `SimilarityBreakdown`（term / vector / hybrid，仅测试模式返回），工作台分列展示，帮助定位"为什么这块被召回"。

### 4.7 工程治理（随能力项交付）

- **digest 维度**：§4.1（流水线版本 + 开关 + 预算）、§4.2（`TableRowsPerChunk`、摘要开关）必须进 `ComputeIndexDigest`；查询期参数（查询增强、归一化开关）**不得**进 digest（对齐 `RerankModelKey` 既有约定）。实施上经 `DocumentExtractionLimitsFactory` 与库级字段扩展自动生效，不手写第二份清单。
- **需求基线**：`docs/需求说明-06-AI知识库.md` 同步修订：图形描述与摘要的语义与验收、`TableRowsPerChunk`、查询增强开关、命中高亮字段、候选上限口径。
- **配置两类**：`RegionDescriptionEnabled` / `VisionTranscriptionEnabled` 等部署决策项落文件并登记 manifest；行数、预算比例等纯调优参数只加 `AiRagOptions` 属性（不落文件、不登记），遵守 `ConfigManifestArchitectureTests`。
- **文档版本历史（backlog）**：重解析 diff 与历史版本查看成本高、收益集中在治理场景，本轮不做；若后续需要，最小形态是"分段快照表 + 按代次只读视图"。

---

## 五、架构落点与工程规范

### 5.1 分层落点

| 变更 | 程序集 | 落点 |
| --- | --- | --- |
| 区域描述端口 / 契约字段 | `MudAdmin.Api.Contracts` | `Documents/IDocumentTextExtractor.cs`（`DocumentSection` 扩字段）、新增 `Documents/IDocumentRegionDescriber.cs`、`Ai/IAiKnowledgeQueryExpander.cs` |
| 区域描述实现 | `MudAdmin.Ai` | `Retrieval/DocumentRegionDescriber.cs`（复用 `KnowledgeVisionTranscriber` 的模型解析与降级口径），并在 `AddMudAdminAiEmbedding` 注册 |
| 抽取侧 | `MudAdmin.Documents` | `Extraction/DocumentTextExtractor.cs`（Figure/Table 必产出 + 裁剪）、`Extraction/Layout/RegionOrderer.cs`（§4.3） |
| 分块 / 索引 | `MudAdmin.Modules.AiKnowledge` | `Chunking/KnowledgeChunker.cs`、`Domain/AiKnowledge.cs`（库级字段）、`Domain/AiKnowledgeChunk.cs`（`Summary`）、`AiKnowledgeIndexer.cs`（digest / 注记） |
| 检索 / 预览 | `MudAdmin.Modules.AiKnowledge` | `Retrieval/AiRerankScoreNormalizer.cs`、`AiSnippetHighlighter.cs`、`Dtos/*`、`Controllers/AiKnowledgeController.cs` |
| 前端 | `frontend/packages/ai`、`frontend/admin` | 高亮组件、pdfjs-dist 查看器、工作台相似度分列 |

> 模块仍只引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions；新端口一律定义在 Contracts，实现在 `MudAdmin.Ai`，避免 `LayeringTests` / `InfrastructureBoundaryTests` 变红。

### 5.2 数据模型变更（CodeFirst 自动同步，无手写 DDL）

- `ai_knowledge_chunk`：新增 `summary`（可空，512）、`semantic_source`（可空，**32**，标记描述来源，仅诊断用）、`semantic_description`（可空，**2048**，机器生成的区域语义原文）；
  - 实施修正：`semantic_source` 列宽由 16 提到 32——内置值 `region_description`（19 字符）在 16 下会被静默截断，常量比较失配；同时**持久化 `semantic_description`**，否则管理端“分段查看”只能展示一个抽象标记而无法向用户呈现 AI 描述（不额外增加对外接口，随既有 VO 透出）。
- `ai_knowledge`：新增 `table_rows_per_chunk`（可空 int）、`query_expansion_enabled`（bool）、`query_expansion_model_key`（可空）；
- 字段必须配套：领域 `ChangeXxx()`、Validator、`AiKnowledgeEntityMappings` 显式映射、OpenAPI 基线更新；新增权限码（若为区域描述单独设权限，默认复用 `ai:knowledge:edit`）需同步权限目录与模块安装种子。

### 5.3 配置清单

| 键 | 类别 | 落点 |
| --- | --- | --- |
| `Ai:Rag:RegionDescriptionEnabled` | 部署决策项 | `appsettings.Shared.json` + `config.manifest.json` |
| `Ai:Rag:RegionDescribeMaxCount` / `RegionDescribeBudgetSeconds` | 调优参数 | 仅 `AiRagOptions` |
| `Ai:Rag:TableRowsPerChunkDefault` | 调优参数 | 仅 `AiRagOptions` |
| `Ai:Rag:MaxRetrievalCandidates`（常量） | 校验口径 | 代码常量 + `ConfigConsistencyValidator` |
| `Ai:Rag:SnippetHighlightMaxTerms` | 调优参数 | 仅 `AiRagOptions` |

### 5.4 测试与门禁

- **单测**：区域描述降级与预算、表格行切片与表头前缀、摘要长度护栏、归一化公式、高亮区间合并、查询增强降级。
- **集成**：sqlite 检索链路（沿用 `AiKnowledgeRetrievalSqliteTests` 范式）；PG 相关断言按 `Requires=Postgres` 新增 Trait + `Skip.If`。
- **真模型用例**：一律 `Skip.If(...)` 显式跳过，禁止 `if (!ready) return;` 冒充通过。
- **回归评测**：`tests/MudAdmin.Modules.AiKnowledge.Tests/Fixtures/recall-baseline.json` 在本轮分段语义变更后**必须重新基线化并纳入交付门禁**（PRD-20 §5.5 已提出，本轮继续执行）。
- **交付门禁**：后端 `./tools/gate.ps1`（动了构建产物/依赖再 `-Profile Full`）；前端 `pnpm lint && pnpm typecheck && pnpm test:unit`，涉及 pdfjs-dist 动态加载再跑 `pnpm gate`。

---

## 六、任务拆解与里程碑

| 迭代 | 内容 | 出口标准 |
| --- | --- | --- |
| E 缺陷收口 | BUG-01 前置契约（`DocumentSection` 扩字段 + 空 Text 下游影响面回归）与抽取必产出（不含视觉调用）；BUG-02 行切片骨架（共享 `TableRowGrouper`，消除与 `TrySplitTable` 的双实现）；BUG-03 上限常量 + 6 处钳制收口 + 启动校验；digest 维度同步 | 缺陷用例全绿；坐标契约回归绿；权限/OpenAPI/GoldenPayload 基线已更新 |
| F 图表语义 | 区域描述端口 + `MudAdmin.Ai` 实现 + `AddMudAdminAiEmbedding` 装配 + 关键词/摘要通道（含空正文块不变量放宽与向量回退）+ 前端"AI 描述"样式 | 含图 PDF 可被图内信息召回；真模型用例可跳；引用不含描述文本 |
| G 检索与查询 | 查询增强端口与 preview 开关（含预览 userId 修复）、rerank 归一化、候选上限收口收尾、`TableRowsPerChunk` 库级参数化完成、块级摘要（独立子项） | 召回评测重新基线化并纳入门禁；preview 开关关闭时零模型调用 |
| H 版式与展示 | 命中高亮（后端算区间）、pdfjs-dist 定位查看器、三路相似度；TOC/双栏/跨页表体（P2，可整批延后，若延后需在交付说明中列明 backlog） | 前端门禁全绿；手工验收清单过 |

---

## 七、风险与对策

| 风险 | 对策 |
| --- | --- |
| 视觉描述带来模型成本与延迟 | 默认关闭 + 页数/区域数/时长三重预算；只对 Figure/Table/Seal 调用；计入用量与配额 |
| 描述文本混入正文污染引用 | `SemanticDescription` 不参与坐标契约、不作为可引用正文（`AiCitationBinder` 断言空正文块不入引用清单） |
| 执行端未装配新端口导致索引失败 | 端口不可解析一律降级为"保留 section + Warning"；注册进 `AddMudAdminAiEmbedding`（JobWorker） |
| 表格行切片破坏坐标契约 | 表头/题注写 `PrefixText`、只对连续数据行取切片；逐块跑 `ChunkCoordinateContract.Verify` |
| 分块语义变更导致重索引复用旧分段 | 所有分段相关变更强制进 `ComputeIndexDigest`（纳入迭代 E 出口检查） |
| pdfjs-dist 增大前端产物 | 动态 import 懒加载 + 体积门禁（`pnpm gate`）；`@vue-office/pdf` 作降级路径 |

---

## 八、验收总览

1. 含纯图形的 PDF 索引后，图内信息可被检索命中，且答案引用不包含模型描述文本。
2. 表格预设下行粒度可配，表头随每片复制，引用高亮只覆盖数据行区间。
3. 候选规模配置超限在启动期被明确拒绝；检索候选数与配置一致。
4. 预览/召回工作台可按库开启查询增强，变体真实生效；关闭时零额外模型调用。
5. 换用不同 rerank 模型，候选排序口径一致（归一化生效）。
6. 检索结果与引用弹窗支持命中词高亮；PDF 引用可跳转到对应页并在页内画出命中框。
7. 全部新增字段/配置/权限/契约基线同步，门禁全绿；需求基线文档同步修订。

---

## 九、待确认项（已裁定）

1. **区域描述是否默认开启**：默认关闭（成本优先），库级可开；后续按用量数据决定是否转默认开启。
2. **块级摘要是否参与向量**：参与（`Summary + 正文`），但需在 digest 中体现并参与召回评测重新基线化。
3. **TOC/双栏/跨页表体是否本轮交付**：列为 P2，已在迭代 H 裁定为**整批延后**，不阻塞 E–G；backlog 明细见 §十一。
4. **推荐问是否进入对话主链路**：进入（复用既有追问指令），失败静默降级。
5. **候选上限是否抬高**：不抬高；先做显式校验，容量诉求走独立评估。

---

## 附录 A：审查差异 → 本方案条目映射

| 审查发现（RagFlow 对照） | 处置 |
| --- | --- |
| 图形区域零产出，图内信息不可检索 | BUG-01 + §4.1 |
| TableChunker `rows_per_chunk`（行粒度 + 表头复制） | BUG-02 + §4.2 |
| `ChunkDoc.summary` 字段 | §4.2.3 |
| TOC 页识别 / 双栏阅读顺序 / 跨页表体合并 | §4.3（P2） |
| 查询理解（FullQuestion / 关键词抽取 / 元数据过滤） | §4.4（preview 链路补全；元数据过滤 UI 已由 PRD-20 §4.5.3 交付） |
| rerank 分数归一化 / 候选上限 1024 | §4.5 + BUG-03（上限不抬，先校验） |
| 命中高亮 `<em>` / 原文定位 `positions` | §4.6.1 / §4.6.2 |
| 推荐问 `related_question` / 三路相似度 | §4.6.3 |
| 运行缓存清单式 Purge | **裁定移出本轮**，列 backlog（§十裁定 5） |
| 已覆盖项（进度/取消/通知/OCR 档位、QA 预设、隐藏父行、融合/VectorOnly/父子提升/rank feature、引用绑定、元数据过滤 UI、视觉转录） | 不在本轮重复立项，见 §2.1 |

---

## 十、评审记录（2026-12-11，四视角）

> 本节为评审原始结论与裁定；正文对应条目已按裁定修订。评审基线：当前工作区代码 + `docs/需求说明-06`。

### 10.1 事实核验结果（逐条）

| 论断 | 结论 | 修正/补充 |
| --- | --- | --- |
| G1 Figure 空文字零产出 | **属实** | 实际行号 `:1148-1156`；同类 Table `:1139-1147`、Seal `:1157-1163` |
| G2 表格无行粒度 | **属实** | 补充：`KnowledgeChunker.cs:396` 直接映射 Recursive；既有 `TrySplitTable`（`RecursiveChunkingStrategy.cs:151-250`）仅支持 Markdown 管道表，区域表格文本不命中；`:93` B3 短路使小表整篇成块 |
| G3 TOC/双栏/跨页表体 | **属实** | `RegionOrderer.cs:51` 仅注释级"先左后上"；`CrossPageSectionMerger.cs:21` 阈值 1.0 |
| G4 查询增强只在智能体链路 | **属实** | `MafAiChatClient.cs:1303/1308` 填充并消费；预览入参 `AiKnowledgePreviewBo` 无字段；检索器 `BuildQueries`（`AiKnowledgeRetriever.cs:523-542`）已能消费 |
| G5 rerank 未归一化 + Clamp 静默 | **属实但不全** | 同类钳制实为 **6 处**：`:147/:262/:296/:297/:343/:650`，BUG-03 必须一并收口 |
| G6 展示三缺 | **部分失实** | 高亮缺失✅、原文定位缺失✅；**推荐问已具备**（不属缺口） |
| G7 缓存失效语义 | **范围不一致** | 无设计章节、无迭代任务，仅在附录 A 出现一次 → 裁定移出本轮 |
| digest 已含抽取维度 | **PRD 表述需修正** | `Extraction = BuildExtractionLimits(...)`（`AiKnowledgeIndexer.cs:606`）已整体序列化 limits；新增字段经 `DocumentExtractionLimitsFactory` 自动进 digest |

### 10.2 产品经理视角

1. **问题真实性**：BUG-01 为数据丢失型缺陷，P0 定级成立——纯图页既不产生产物也不在索引中留痕，用户只看到"索引成功"。BUG-02 使表头语义无法复用，属真实能力缺口。BUG-03 是"配置写了等于没写"，与仓库基调冲突，成立。
2. **方案必要性**：在现有资产（ONNX 版面 + PaddleOCR + 视觉模型）下，区域级视觉描述是成本最低、可落地的图解语义方案，优于引入 mineru/docling。候选上限改启动期拒绝是正确的强硬口径。
3. **业务完整性风险**：§4.1.3 的"可搜到但不可引用"会造成用户感知落差——搜到了点不进原文。裁定：命中块在前端必须以"AI 描述"样式显式区分并提示不可引用（写入验收）。
4. **范围收口**：G7 无设计无任务，若默认纳入会稀释交付；推荐问重复建设属于浪费。两项均已在正文裁定。
5. **最优性判断**：在当前能力下，E→F→G→H 的顺序（先止损、再补语义、再修检索口径、后体验）是最优解；不建议把 §4.3 版式项提前。

### 10.3 系统架构师视角

1. **闭环性**：契约（Contracts）→ 抽取（Documents）→ 索引（Modules.AiKnowledge）→ 检索/预览（同模块）→ DTO → 前端，五段落点完整，端口均在 Contracts、实现在 Ai，满足分层门禁。方案整体闭环成立。
2. **阻断级风险**：
   - `DocumentSection.Text` 允许为空会冲击既有消费者假设（`CachedDocumentTextExtractor`、`CrossPageSectionMerger`、`QaChunkParser`、附件路径、`SectionRegions.Build`）。已要求实施前出消费者清单并回归，且空 section 不得进入附件/QA 链路。
   - `AiKnowledgeChunk.Create` 的"正文非空"不变量必须定向放宽（仅语义块），否则纯图块根本建不出来。
   - `PreviewAsync` 固定 `userId=0` 与查询增强的计费/审计冲突，必须透传真实用户。
   - 执行端注册必须落 `AddMudAdminAiEmbedding`，否则 JobWorker 在 `ValidateOnBuild` 下直接构建失败。
3. **兼容性**：新端口与 `IQueryExpander`（Application 层）语义重叠但层级不同，保留 Contracts 端口、实现委托既有指令，可接受；需在命名与注释上防止第三套 prompt 出现。
4. **digest**：表述已修正为"扩展 record + 工厂"，避免第二份字段清单漂移。

### 10.4 高级程序员视角（重复与冗余）

1. **推荐问重复**：`AiQuestionRecommender` 已实现并接线，删除重建任务，降为回归验证。
2. **查询增强端口重叠**：见 §10.3.3，保留但强制复用内部指令。
3. **表格行切片双实现风险**：既有 `RecursiveChunkingStrategy.TrySplitTable` 与新增区域表格切片若各写一套，必然漂移。裁定：抽共享 `TableRowGrouper`（按行区间分组 + 前缀复用），Markdown 分支与区域分支共用。
4. **高亮双实现风险**：区间只允许后端计算，前端仅渲染。
5. **代码冗余总体评估**：除上述三项外，未发现其他重复建设；新增类均为独立职责（归一化、高亮、区域描述），无冗余。

### 10.5 质量保障视角

1. **可落地性**：单测点具体、真模型用例已有 `Skip.If` 约定，符合仓库门禁。
2. **验收缺口与补充**：
   - BUG-03「检索候选数与配置一致」需要 >100 候选环境，裁定用 sqlite + 假向量源构造（沿用 `AiKnowledgeRetrievalSqliteTests` 范式），并加 `Requires=Postgres` Trait 处理 PG 断言。
   - §4.1 真模型用例需给出可判定的跳过条件样例（`onnx/` 资产或端点环境变量缺失即跳）。
   - §4.2 需明确"先跨页合并、后行切片"的顺序用例。
   - §4.6 前端需列出组件/文件清单并纳入 `__tests__/`。
3. **基线治理**：改动 DTO/权限/配置会触发 `OpenApiContractTests`、`GoldenPayloadTests`、`permissions.baseline.json` 与 `recall-baseline.json`；交付前必须逐项重新基线化并在 PR 说明中列明差异，否则门禁必红。
4. **测试方案结论**：整体可落地，上述补充项已并入迭代出口标准。

### 10.6 裁定汇总

| # | 裁定 | 影响 |
| --- | --- | --- |
| 1 | BUG-01 采用"语义占位块"：放宽 `Content` 非空不变量（仅 Keywords/Summary 非空时允许），向量文本回退为 `Summary+Keywords` | §4.1.3 |
| 2 | 引用侧双道拦截空正文块（检索构建 + `AiCitationBinder`） | §4.1.3 |
| 3 | 空 `Text` section 需先出下游影响面清单，禁止进入附件/QA 链路 | §4.1.3 |
| 4 | 预览查询增强必须透传真实 userId（现为 0） | §4.4 |
| 5 | 原 G7（缓存按库/代次失效）移出本轮，列 backlog | §2.2 / 摘要 |
| 6 | 推荐问降为回归验证，不新增代码 | §4.6.3 |
| 7 | 查询增强保留 Contracts 端口，但实现强制复用 `LlmQueryExpander` 指令 | §4.4 |
| 8 | 表格行切片抽共享 `TableRowGrouper`，消除双实现 | §4.2 / 迭代 E |
| 9 | BUG-03 收口全部 6 处 `Math.Clamp(...,1,100)` | BUG-03 / §4.5 |
| 10 | 块级摘要列为迭代 G 独立子项 | §4.2.3 / §六 |

---

## 十一、实施记录（滚动，随迭代追加）

> 只记录**与上文设计不一致的实现修正**及原因；不重复设计内容。

| 迭代 | 修正 | 原因 |
| --- | --- | --- |
| F | `semantic_source` 列宽 16 → 32 | 内置标记 `region_description`（19 字符）在 16 下被静默截断，常量比较失配（由新增单测暴露） |
| F | `ai_knowledge_chunk` 增持久化 `semantic_description`（可空，2048） | §5.2 原只列标记位，管理端「分段查看」无法向用户呈现 AI 描述；随既有 VO 透出，不新增对外接口 |
| F | `DocumentTextExtractor` 经 `IServiceScopeFactory` 解析区域描述器 | 抽取器为 Singleton，描述器/配额预扣为 Scoped；直接构造注入会触发 DI 校验失败（`ContractTests` 实测），口径与 `AiModelRegistry`/`McpClientToolSource` 一致 |
| F | 区域预算校验允许 `RegionDescribeBudgetSeconds = 0` | `AiRagOptions` 口径中 0 = 不限时长（抽取器按 `> 0` 才装定时器），校验不应把合法值判错 |
| E | 空正文语义只允许「区域语义占位块」这一种；其余零长区间仍视为坐标契约破坏 | BUG-01 必须让纯图形区域可检索，但若无条件放宽零长区间会掩盖真实切块错误，故用显式占位语义收敛豁免面 |
| E | BUG-02 切片骨架抽共享 `TableRowGrouper`，删除 `TrySplitTable` 第二实现 | 评审「高级程序员」视角指出两套表格切分逻辑必然漂移；统一后表头前缀与数据行坐标共用同一出处 |
| E | BUG-03 提 `AiRagOptions.MaxRetrievalCandidates` 命名常量，TopK/关键词/重排三处候选上限统一 `Math.Clamp(...,1,常量)`；超限配置由 `ConfigConsistencyValidator` 启动拒绝 | 原文只写"常量 + 6 处钳制收口"，实际同类静默钳制共 3 处运行期 + 3 处配置校验；不改语义为「配置超上限直接拒启、用户 TopK 超上限收敛并告警」 |
| G1 | 查询增强端口放 `Api.Contracts/Ai/IAiKnowledgeQueryExpander`，`MudAdmin.Ai` 新增 `KnowledgeQueryExpander` 委托 `LlmQueryExpander` 内部指令 | 模块层不得引用 Application 端口；两端口共用同一 prompt 指令，避免出现第三套改写逻辑 |
| G1 | `PreviewAsync` 固定 `userId=0` 修正为透传当前登录用户 | 查询增强要按用户计费/审计，否则配额预扣无法归属、用量失真（评审新增阻断级问题） |
| G1 | 前端开关仅在所选库至少一个开启库级开关时出现，默认关闭；换库自动复位 | 关闭时必须零模型调用；未授权库级开关时根本不给用户「手一抖多花钱」的入口 |
| G2 | rerank 原始分归一到 [0,1] 采用 min-max，单候选/常数序列用原分兜底 | 与融合分同尺度，换 rerank 模型不改变排序口径；纯函数便于边界用例 |
| G3 | `TableRowsPerChunk` 合法域定为 1–1000，`0` 与留空同义（自动整表） | 0 是用户关闭行粒度最自然的输入，单独区分会制造无意义状态；变更进 digest 触发整库重建 |
| G4 | 摘要拼接口径固定为 `Summary + "\n" + Content`，引用仍以 `Content` 为准 | 向量通道需要摘要语义，但引用/坐标契约不能被摘要污染；digest 增 `AutoSummary`/`TableRowsPerChunk` 防旧分段复用 |
| H | 命中区间后端 `AiSnippetHighlighter` 计算，前端 `buildHighlightSegments` 只做排序/越界收敛/去重叠/相邻合并，禁止再实现分词切分 | 评审「单一实现约束」：两套切分升级必然漂移；相邻命中合并是原实现缺口，会导致 `bcd` 被拆成两段高亮 |
| H | PDF 坐标换算抽 `resolvePdfMarkerStyle(pageHeight, scale, point)` 纯函数并单测；绘制公式 `(pageHeight - top) * scale` | OCR 坐标为左上原点 y 向下、PDF 用户空间左下原点 y 向上；纯函数可同时覆盖负坐标收敛与最小框尺寸 |
| H | 三路相似度 `SimilarityBreakdown` 仅在 `IncludeTrace=true` 返回，且 term/vector/hybrid 均断言在 [0,1] | 调试字段泄漏到生产响应会增加序列化面与暴露风险；测试模式才有分量数据 |
| H | 补上重排模型列表加载失败的告警降级（`ModelSelect` `error` 事件此前无人接收） | 既有 `verify-panel` 用例已声明该行为，但组件侧漏了监听，属实现欠账而非设计变更 |
| H | §4.3 TOC / 双栏 / 跨页表体**整批延后** | 见 §4.3 实施裁定；列入 backlog，不阻塞本轮验收 |
| 交付 | 仓库既有 3 个未改动文件（`admin/src/views/ai/agent/agent-draft-modal.vue`、`packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai/common.json`）仅做 Prettier 格式化 | 本轮 lint 门禁要求 0 error，未改动的既有格式欠账会挡住交付；功能与文案均未变 |
| H / 交付 | `scripts/check-artifacts.mjs` 允许 `.mjs` 扩展名 | pdfjs-dist worker 以 `.mjs` 输出到产物目录，未登记扩展名会被判为「未登记的部署产物」；这是本轮 PDF 查看器引入的合法资产 |

### 11.1 门禁结论（2026-12-11）

- **后端**：构建 0 error；ArchTests 97、ContractTests 148、AiKnowledge 609 通过 / 3 跳过、Demo 27、DocumentLibrary 128、Workflow 989、UnitTests 1883 通过 / 3 跳过、IntegrationTests（Component）449 通过 / 1 跳过，全部 0 失败。`tools/gate.ps1` 因单次工具调用 10 分钟上限被截断，按同一命令与参数拆分执行完毕；ContractTests 契约门禁为「允许新增、禁止回退」，新增可选属性无需重写基线即通过。
- **前端**：`pnpm test:unit`（check + gates + 各包单测）`EXIT=0`，其中 admin 113 文件 / 756 用例全过，@mud/ai 10 文件 / 50 用例全过；`pnpm typecheck` 全仓 Done（`EXIT=0`）；`pnpm lint` 0 error / 150 warnings（`EXIT=0`，warnings 为既有基线，含上述 3 个既有文件的格式化修复）。`pnpm build:admin`、`build:biz`、`build:app:h5` 均构建成功（`EXIT=0`）。
- **前端体积/产物门禁未转绿（非本轮回归，如实记录）**：`pnpm check:artifacts` 在补 `.mjs` 白名单后仍报 home/app 产物含既有跨端内容/路径字面量（如 `system/menu/index`、`tool/gen`、`/admin/`）；`pnpm check:size` 与 `scripts/size-baseline.json`（2026-11-27 基线）偏差过大（admin total 6344.9 KiB / 2852.6 KiB = 222.4%，home 516.4%，app 1368.3%）。这些失败来自共享包字面量与陈旧基线，不是 E–H 改动引入；本轮不更新体积基线、不顺手改共享路由裁剪，保持 diff 聚焦。完整 `pnpm gate` 因上述既有漂移未作为交付结论。
- **需求基线**：`docs/需求说明-06-AI知识库.md` 已同步区域语义描述、表格行粒度、块级摘要、查询增强、命中高亮/PDF 定位、rerank 归一化与候选上限口径。

### 11.2 遗留 backlog（不在本轮验收范围）

1. TOC 目录页识别（点线引导 + 页码右对齐启发式，目录行不进正文索引）。
2. 双栏阅读顺序增强（`RegionOrderer` 显式分栏判定，修正跨栏图表排序）。
3. 跨页表体合并放宽（表头缺失续页按列数与首行类型匹配，保留人工抽检）。
4. 文档版本历史 diff 与历史版本查看（§4.7 已列，维持不做）。
