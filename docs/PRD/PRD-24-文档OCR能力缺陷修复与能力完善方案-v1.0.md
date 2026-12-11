# 文档 OCR 能力缺陷修复与能力完善方案

| 项目 | 内容 |
| --- | --- |
| 文档版本 | v1.1（四视角复审后定稿） |
| 编制日期 | 2026-12-10 |
| 复审日期 | 2026-12-10（v1.0 → v1.1：逐条核对代码证据、实测 PdfPig 旋转语义、核对模型包可用版本、核对分块消费方） |
| 文档定位 | 基于 SimdPaddleOCR 3.0 升级后的能力复核，对 PDF/图片文本抽取链路做缺陷修复与一步到位重构（产品经理 + 系统架构师双视角），已经过产品经理 / 系统架构师 / 高级程序员 / 质量保障四视角复审并就地修订 |
| 适用阶段 | 项目未发布；不兼容旧缓存与旧语义，不保留过渡端口、过渡配置与双实现，允许一次性推翻重写 |
| 目标读者 | 产品经理、后端、测试、架构评审、运维 |
| 关联基线 | `AGENTS.md`、`backend/AGENTS.md`、`docs/需求说明-05-AI.md`、`docs/需求说明-06-AI知识库.md`、`docs/PRD/PRD-20-RAG知识库缺陷修复与能力完善方案-v1.0.md`、`docs/PRD/PRD-23-AI知识库一级化与运维能力重构方案-v1.0.md` |

---

## 摘要

- **一句话结论**：当前抽取链路把「有文字层的 PDF」和「扫描/转曲页」当成两条互不相干的路：前者有版面、表格、阅读顺序，后者只有整页 OCR 纯文本。本方案把两者合并为**统一页面结构流水线**：每页最多渲染一次 → 方向/展平归一 → 版面分析（PP-DocLayoutV4，含阅读顺序 `Order`、区域类型与四边形）→ 文本源选择（PDF 单词或 OCR 行框）→ 区域组合 → 表格/图形/印章/公式 → 跨页合并。
- **14 项缺陷全部有代码证据**，其中 5 项为能力级缺口：扫描页无版面（B1）、扫描页表格不可还原（B5）、图形文字被丢弃（B6）、图片输入无结构理解（B12）、旋转页整体跳过（B3）。
- **B3 的成因在复审中被推翻**：实测 `/Rotate 90` 的 PDF，PdfPig 返回 `page.Width=842 / Height=595`（已按旋转交换）且字母坐标落在 842×595 的显示空间内，渲染 PNG 为 1755×1240（= 842×595@150DPI）。即**文字层页的坐标本来就是显示坐标**，“旋转页写完坐标与渲染不共线”是不成立的假设，`PdfTextLines`/`PdfLayoutAnalyzer` 里的旋转跳过是**多余的防御**而非必要的规避。结论：文字层页不需要任何旋转矩阵变换（删掉本方案 v1.0 §4.2 的手工正向/逆映射公式），旋转页从此与竖版页同构；只有**我们自己**对光栅做方向校正时才需要逆映射，且该映射统一由 `PaddleOcrDocumentRotation.ToSource` 提供。
- **扫描/转曲页首次获得完整页面结构**：标题层级、双栏阅读顺序、表格 Markdown/HTML、图注、图形内文字、印章、页内坐标（`Top`/`Left`）全部可用；数字 PDF 的标题层级也从「页级 heading」升级为「区域级 heading」。
- **3.0 能力补齐 5 项**：版面阅读顺序 `Order`、区域四边形 + `PaddleOcrLayoutRectifier`、整页方向分类（`PaddleOcrDocumentOrientationClassifier`）、表格有线/无线分类（`PaddleOcrTableClassifier`）、UVDoc 文档展平（默认关闭，按需开启）。公式仍无 LaTeX 模型，仅保留区域语义与原文。
- **性能方向**：删除版面分析器内部的 144 DPI 二次渲染与第三次打开 PDF；每页渲染 1 次、OCR 至多 1 次；OCR 改取行框（库内 `PaddleOcrLine.Box` 已是行级四边形）后不再需要 CTC 字符对齐。整页扫描件按内嵌位图原生分辨率抬高渲染 DPI（上限 300），避免基础档 150 DPI 造成识别质量回退。
- **成本边界（复审新增硬约束）**：版面推理与印章整页检测**必须计入同一时间预算**（`OcrBudgetSeconds`）——原方案只约束 OCR，50 个扫描页各跑 1–2 s 版面等于 100 s 无护栏；整页印章检测仅在“该页无版面结构”时执行且每页至多 1 次。
- **一致性方向**：抽取流水线版本号、OCR 模型规格、版面/方向/展平/印章开关全部进入索引 digest 与进程内缓存键。升级模型或切换开关后，重索引不再静默复用旧分段/旧缓存。
- **一步到位**：删除 `IPdfLayoutAnalyzer`、`OcrCharBoxMatcher`、`OcrTextBox`、`DocumentPageImage` 的旧构造语义、`DocumentTextExtractor.ReadPageSizes`（第三次打开 PDF）、引擎内「印章追加到整页文本末尾」以及三级 OCR 阶梯中的「内嵌位图优先」路径；不写兼容层，不做双跑。
- **下游必须同步一处（复审新增）**：区域级 section 会让标题区域单独成段，`HierarchicalMergerChunkingStrategy` 目前对每个 section 都切块，会把每条标题切成一个只有标题的碎片块。必须在 `KnowledgeChunker`/分层策略里跳过 `Kind=Title`（及只有标题的 `FigureCaption`）的成块，只让它进标题栈。这不是“改分块算法”，是消费方适配，属本期范围。
- **明确不做**：公式→LaTeX、PaddleOCR-VL/MinerU 等 VLM 版面解析、远程视觉模型图形描述、新增 doc/html/epub/email/音频格式、前端高亮 UI、新分块预设。

---

## 评审结论（四视角复审，v1.0 → v1.1）

> 复审方式：逐条打开 `DocumentTextExtractor.cs`（1497 行）、`PdfLayoutAnalyzer.cs`、`PaddleOcrEngine.cs`、`PdfPageRenderer.cs`、`CachedDocumentTextExtractor.cs`、`AiKnowledgeIndexer.cs`、`KnowledgeChunker.cs` 核对证据；用一次性探针实测 PdfPig 的 `/Rotate` 语义；用 nuget 索引核对 5 个模型包的真实可用版本；用 3.0 程序集元数据核对断言到的全部 API 是否存在。

### 1. 产品经理视角

- **问题真实性：14 项缺陷全部成立**（逐条证据已核对，行号与文件一致），B1/B5/B6 是用户可直接感知的内容损失（扫描合同丢表格、说明书丢图注、票据丢印章文字），不是内部质量问题。
- **方案边界正确**：本期只做「本地结构理解」，不把整页发给第三方 VLM；后者涉及合规、成本与延迟，属独立产品决策。
- **复审推翻一处（P1）**：B3「旋转页」被写成“坐标不共线，只能跳过”，实测不成立（见摘要）。产品口径应改成**“旋转扫描页与竖版页同等对待，不再有‘横向页质量差’这一类投诉”**，而不是“我们为旋转页做了逆映射”。
- **复审补充三条产品约束**：
  1. **页码丢弃必须带形状守卫（P2）**：只丢弃“纯页码行”（`^\d{1,4}$`、`^[-–—]\s*\d{1,4}\s*[-–—]$`、罗马数字、`第 N 页`），长度 ≤ 16 字符。版面把表格里的短数字（如单价 `1`）误标成 `number` 时**不得**丢正文——丢掉一行表格数据的代价远高于留一行页码。
  2. **标题不单独成块（P3）**：区域级 section 后每条标题都是一个 section，若不处理，一篇 200 页手册会多出上千个“只有标题”的碎片块：embedding 成本上升、召回里全是同质化标题、`TopK` 被标题挤占。必须由分块器吃掉（见 §5.9）。
  3. **印章不做无边界检测（P4）**：整页印章检测只在“该页拿不到版面结构”时跑，每页 ≤1 次且计入同一时间预算。否则每个扫描页都多一次全页检测推理，用户感知是“索引变慢了一倍”。
- **不新增前端页面**成立：`DocumentSection.Kind` 与诊断只服务索引、日志与后续高亮。

### 2. 系统架构师视角

- **流水线归并成立**：扫描页缺的不是 OCR 而是「页面结构」；把版面从“只服务文字层重排”提升为“所有页面的结构事实源”，是唯一能同时修掉 B1/B5/B6/B12 的切法。
- **端口拆两个（R1）成立**：`LayoutAnalysisEnabled=false` 是部署可选项，但方向校正对 OCR 仍有价值；方向/展平属「页面归一化」，版面属「结构识别」，拆 `IDocumentPageNormalizer` 与 `IDocumentLayoutAnalyzer`，开关与失败互不绑架。
- **复审修正坐标契约（A1）**：v1.0 让“文字层单词按 `/Rotate` 矩阵变换”“OCR 行框逆映射”两套公式并存，且有写错风险。实测后统一为**单一坐标系**：`DocumentPageImage.PageWidth/PageHeight` 即渲染页显示尺寸（PDF 侧直接取 `page.Width/Height`，PdfPig 已按 `/Rotate` 交换，实测证据见摘要）；文字层单词只需 `y = PageHeight - box.Top`（现状代码已正确，删掉旋转跳过即可）；OCR 侧逆映射**只允许**调用归一化器暴露的 `ToSource`（内部用 `PaddleOcrDocumentRotation.ToSource`），禁止在版面/表格/抽取器各写一份公式。
- **表格填充单一实现（R4）成立**：`PaddleOcrTableRecognition.Merge` 只吃 `PaddleOcrLine`，文字层页是 PDF 单词；为复用它会引出第二套填充器。统一 `TextSpan` 填充器，`Merge` 仅作冒烟对照。
- **渲染改流式（R9）成立**：200 页一次性 PNG 列表会持有上百 MB；`RenderPagesAsync` 逐页产出、逐页释放。视觉转录仍只需 ≤4 页，保留 `RenderAsync` 作为便利方法（不是兼容层）。
- **复审新增两条架构约束**：
  - **A2 预算必须覆盖结构推理**：`OcrBudget` 现状只卡 OCR。OCR 页现在还要跑 DocLayoutV4（约 1–2 s/页）+ 表结构 + 印章，50 页 = 100 s 无护栏。要求：版面/表结构/印章推理全部落在同一个 `OcrBudget` 时间窗内，且**每页处理前复查** `IsTimeExhausted`；耗尽后剩余页直接进 `UnreadablePages`（与现有 OCR 预算语义一致，不抛超时）。
  - **A3 解码次数不是硬约束**：`Api.Contracts` 不依赖 SkiaSharp，`IDocumentLayoutAnalyzer.AnalyzeAsync` 只能吃字节，同一页 PNG 会被版面、表格裁剪、OCR 各解码一次。**硬约束只有“渲染 1 次、OCR ≤1 次”**；解码次数进诊断（`Note` 计数）而非验收断言，避免为省 2 次解码把 Skia 类型塞进契约层。
- **digest 生效值必须单点映射（A4）**：`BuildExtractionLimits`（索引侧）在 Basic 档**不传 RenderDpi**（吃默认 150），附件侧用 `AiAttachmentOptions.PdfRenderDpi`。两处生效值可能不同却共用同一组 digest 维度。要求把“档位 → 生效 limits”抽成 `DefaultExtractionLimits.Resolve(attachment, rag, ocrMode)` 单一函数，附件、索引、缓存装饰器三处共用；digest 与缓存键序列化的是它的输出。
- **配置登记**：新增 4 个 `Rag:*` 键，必须同步 `appsettings.Shared.json` 与 `config.manifest.json`，由 `ConfigManifestArchitectureTests` 双向校验。

### 3. 高级程序员视角（复用与落地）

- **能复用的全部复用**：`GroupLines`、`TableGridText`、`TableMarkdownWriter`、`TableHtmlWriter`、`TableGridBuilder`、`CrossPageSectionMerger`、`HeadingGuards`、`PdfReadingOrder` 全部保留，只把输入类型从 `PdfTextWord` 收敛到内部 `TextSpan`。
- **复审确认的 3.0 API 全部存在**（程序集元数据核对）：`PaddleOcrLayoutRegion.Order/Polygon`、`PaddleOcrLayoutResult.Deformation`、`PaddleOcrLayoutRectifier.Crop/Homography/QuarterTurns`、`PaddleOcrDocumentOrientationClassifier` + `PaddleOcrDocumentOrientationResult.OrientationDegrees`、`PaddleOcrDocumentRotation.ToSource/RotatedSize`、`PaddleOcrDocumentUnwarper.Unwarp`、`PaddleOcrTableClassifier.Classify` + `PaddleOcrTableClassification.Type`、`PaddleOcrLine.Box`、`PaddleOcrTableRecognition.Merge/CellBoxes`。**方案不建立在猜测的 API 上。**
- **删除比新增更重要**：`OcrCharBoxMatcher`、`OcrTextBox`、`AppendSealText`、`PdfLayoutAnalyzer` 内部渲染、`ReadPageSizes`、内嵌位图优先分支，删除后链路少一层分支、少一次渲染、少两次 PDF 打开。
- **复审新增三条去重点（C1–C3）**：
  - **C1** `ToOpaqueBgra`（`PdfLayoutAnalyzer`）与 `PaddleOcrEngine` 的 SKBitmap 转换、`PdfPageRenderer` 的编码是同一类位图样板；归一化器加入后会变成第四份。抽 `Layout/BitmapOps.cs`（转不透明 BGRA / 旋转 / 裁切）单实现。
  - **C2** `TableGridText` 的“单元格内取词→聚行”与 `ReorderByLayout` 的“桶内聚行”是两套同样的聚行调用；`TextSpan` 收敛后共用 `GroupLines`，禁止各写一份。
  - **C3** 测试里 `NoopPageRenderer` 被 4 个测试文件各自内联一份（`DocumentTextExtractorTests`、`DocumentTextExtractorOcrLadderTests`、`AiAttachmentContentLoaderTests`、`PdfParsingEnhancementTests`）；新增流式方法意味着改 4 处。收敛到 `TestDoubles/` 单一份。
- **`CrossPageSectionMerger` 必须按 `Kind` 收窄**：现状 `TryMergeFollowingParagraph` 只看“是否页首段 + 无 Html + 断词形态”，区域级 section 后会把 `Title`/`Figure`/`Seal` 也当成可续接段落。只让 `Body` 参与段落续接、`Table` 参与表头续接。
- **`TextSpan` 边界**：`TextSpan` 是 `MudAdmin.Documents` 的 internal 类型（`Extraction/Layout/TextSpan.cs`），**不进 Contracts**；Contracts 只新增 `OcrTextLine`/`DocumentSectionKind`/`DocumentExtractionDiagnostics`。否则“PDF 单词”概念泄漏到契约层。
- **`Documents` 程序集边界不变**：新端口落在 `MudAdmin.Api.Contracts.Documents`，适配器只引用 SharedKernel + Contracts。

### 4. 质量保障视角

- **必须有的夹具**（放 `tests/fixtures/ocr/`，附 `README.md` 说明来源与授权，二进制夹具 ≤2 MB/个）：旋转 90° 扫描页、双栏扫描页、带表格扫描页、无线表格、带图注扫描页、带印章合同页、手机拍照（弯曲）页、文字层表格页、乱码文字层页、`/Rotate 90` 文字层页（**新增**：锁死“PdfPig 已归一到显示坐标”这一事实）。
- **必须断言的行为**：文字层页 OCR 调用 0 次；同一页渲染 1 次；OCR 页表格有行列且单元格有文字；图形内文字出现在结果中；印章不重复；页眉/页脚/页码不出现；**`PageNumber` 误判不丢正文（新增）**；`Text == string.Join("\n", Sections.Select(s => s.Text))` 恒成立；坐标落在 `[0, PageWidth] × [0, PageHeight]`；**标题区域不入分块（新增）**；**版面耗时计入 OCR 预算（新增）**。
- **缓存/digest 失效矩阵**：流水线版本、`OcrModelSize`、`LayoutAnalysisEnabled`、`OrientationCorrectionEnabled`、`UnwarpEnabled`、`SealRecognitionEnabled`、`RenderDpi` 任一变化都必须改变缓存键与索引 digest。
- **真实模型用例一律 `Skip.If`**：`MUDADMIN_LAYOUT_MODEL_SMOKE=1` 时才跑，复用既有 `MUDADMIN_OCR_IMAGE` 的写法；没有环境不得用 `if (!ready) return;` 冒充通过（AGENTS §8）。
- **门禁顺序**：先单元测试（离线、假引擎/假模型）→ `MUDADMIN_LAYOUT_MODEL_SMOKE=1` 冒烟 → `./tools/gate.ps1`（自动发现 `tests/**/*.csproj`，新增测试工程无需改门禁脚本）。模型冒烟失败不得靠删断言变绿。

### 5. 本次修订清单（v1.0 → v1.1）

| # | 修订 | 位置 |
| --- | --- | --- |
| R1 | 方向/展平从版面分析器拆出为 `IDocumentPageNormalizer` | §4.3 / §5.1 / §6.3 |
| R2 | **推翻**：坐标统一为「渲染页显示坐标」，文字层不需要旋转矩阵（PdfPig 已归一，实测证据）；OCR 侧逆映射统一由归一化器 `ToSource` 提供 | §4.2 / §5.1 |
| R3 | 图形内文字无条件保留，不再依赖图注配对 | §5.5 |
| R4 | 表格填充统一为 `TextSpan` 单实现，不复用 `Merge` 到生产路径 | §5.4 |
| R5 | 整页内嵌位图按原生 DPI 抬高渲染分辨率，避免基础档质量回退 | §5.3 |
| R6 | 流水线版本 + 全部抽取开关进入 digest 与缓存键；生效值由 `DefaultExtractionLimits.Resolve` 单点映射（A4） | §7 |
| R7 | PDF 结构化粒度由「页」改为「区域」，标题层级真正可被分块消费 | §5.9 |
| R8 | 页码/页眉/页脚不进入正文；印章独立且去重；**页码丢弃加形状守卫**（P2） | §5.6 / §5.7 |
| R9 | 渲染增加流式 `RenderPagesAsync`；批量 `RenderAsync` 仅服务视觉转录小集合 | §6.2 |
| R10 | 数字页表格空单元格不做裁剪补 OCR，改为「表格降级为区域文本」 | §5.4 |
| **R11** | **删除 B3 的旋转规避**：`PdfTextLines`/版面分析器不再按 `/Rotate` 跳过，旋转页与竖版页同构（实测证据） | §1.2 / §4.2 |
| **R12** | **分块器消费 `Kind=Title`**：标题区域只入标题栈、不单独成块，避免标题碎片块 | §5.9 |
| **R13** | **结构推理计入 OCR 时间预算**：版面/表结构/印章都落同一 `OcrBudget` 时间窗，每页前置复查 | §5.2 / §7 |
| **R14** | **印章整页检测限定条件**：仅“无版面结构”的页执行，每页 ≤1 次 | §5.6 |
| **R15** | **模型包版本按可用最新取**（`TableClassification`/`DocumentUnwarping` 为 1.0.1，其余 1.0.0），不强行统一 | §7.1 |
| **R16** | **删除清单补 `ReadPageSizes`；位图样板抽 `BitmapOps`；测试替身收敛到 `TestDoubles/`** | §8.2 / §9.1 |

---

## 一、现状与缺陷清单

### 1.1 现状流水线

```
PDF
 ├─ 文字层可用且不乱码 ──→ 版面分析（仅这些页）──→ 自研 XY-cut 重排 ──→ 表格/图注块 ──→ 页级 Section
 ├─ 文字层乱码 ──────────→ 清空文字 → 走 OCR
 ├─ 无文字层 ────────────→ ① 内嵌位图 OCR（原生像素）
 │                          ② 整页渲染 OCR（150/300 DPI）
 │                          ③ 视觉模型兜底（另层）
 └─ OCR 页 ──────────────→ 纯文本 + 首字符坐标，不参与版面、不还原表格

图片 ──→ 整页 OCR ──→ 单段文本（无方向、无线条、无表格）
```

### 1.2 缺陷清单

| ID | 级别 | 现象 | 代码证据 | 影响 |
| --- | --- | --- | --- | --- |
| B1 | 严重 | 扫描/转曲页不做版面分析，也不参与重排 | `DocumentTextExtractor.cs:767-773` 只取 `FromTextLayer` 页；`:786-789` OCR 页跳过 `ReorderByLayout` | 扫描件没有标题层级、阅读顺序、表格、图注，全部退化为流水文本 |
| B2 | 高 | 版面模型返回的阅读顺序 `Order` 被丢弃 | `PdfLayoutAnalyzer.cs:145` 构造 `PdfLayoutRegion` 时未带 `Order`；契约 `IPdfLayoutAnalyzer.cs:40` 无该字段 | 双栏/侧栏/图注穿插场景依赖启发式 XY-cut，顺序易错 |
| B3 | 高 | `/Rotate != 0` 的页面被版面与文字单词双重跳过（**多余防御，成因已在复审中推翻**） | `PdfLayoutAnalyzer.cs:122`；`PdfTextLines.cs:36-41`；实测 PdfPig 已把 letter 坐标与 `page.Width/Height` 归一为显示坐标（`/Rotate 90` → `W=842 H=595`，字母落在 842×595 内，渲染 PNG 1755×1240 = 842×595@150DPI） | 横向扫描页/横向文字层页无重排、无坐标、无表格；OCR 结果只能整页拼接。**修复方式为直接删除跳过判断，不需要旋转矩阵** |
| B4 | 中 | 同一页被渲染两次、PDF 被打开三次 | 版面分析内部 `RenderDpi=144`（`PdfLayoutAnalyzer.cs:39,83`）；OCR 渲染器 150/300 DPI（`PdfPageRenderer.cs`）；抽取器再开一次取页面尺寸 | CPU/内存浪费，两套 DPI 让坐标换算分散 |
| B5 | 严重 | 扫描页表格无法还原 | 表格网格只随文字层页产生；`FillByRenderedPagesAsync`（`:1283-1322`）只回填整页文本与首坐标 | 扫描合同/发票/报表的表格变成一串单元格文字，行列关系丢失 |
| B6 | 高 | 图形区域文字被丢弃 | `DocumentTextExtractor.cs:935` 把 `figure` 与 `abandon` 一起标记 `dropped`；`:998` 只在图注配对成功时输出 | 流程图、截图、票据字段中的文字整体消失 |
| B7 | 中 | 印章拼在整页文本末尾，且被映射为普通文本 | `PaddleOcrEngine.cs:171,189` 的 `AppendSealText`；`PdfLayoutAnalyzer.cs:224` 的 `MapLabel` 默认分支 | 印章文字顺序错、可能与正文重复；无法按印章语义标注 |
| B8 | 中 | 公式、竖排、脚注、参考文献语义被压平；页码混入正文 | `MapLabel`（`:224`）除少数标签外全部落 `plain text` | 分块与检索拿不到结构信号；页码成为噪音 |
| B9 | 高 | OCR 只产出整页文本 + 字符框，没有行结构/置信度 | `IDocumentTextExtractor.cs:143-156` 的 `OcrTextBox`；`PaddleOcrEngine` 的 CTC 对齐 | 无法做区域归属、表格行映射、阅读顺序；CTC 对齐还有额外开销 |
| B10 | 中 | OCR 模型固定 `ChineseV6Small`，无型号配置与诊断 | `PaddleOcrEngine.cs:274` | 密集小字/印章无法升到 Medium；无法按部署成本选型 |
| B11 | 高 | 索引 digest 与抽取缓存不覆盖流水线版本/模型/开关 | `AiKnowledgeIndexer.cs:548-593` 只含分块与 OCR 模式；`CachedDocumentTextExtractor.cs:71-76` 只含 limits 的 5 个数值 | 升级模型或切换版面/方向/印章开关后，重索引静默复用旧分段/旧缓存 |
| B12 | 高 | 图片输入只做整页 OCR，无方向、展平、版面、表格 | `DocumentTextExtractor.cs:1434-1447` | 手机拍文档旋转/弯曲时识别质量差，表格与标题全丢 |
| B13 | 中 | 3.0 的表格有线/无线分类器未接线 | `Directory.Packages.props` 未引入 `TableClassification`；分析器只用 SLANet_plus | 无线表格与有线表格无法区分降级策略，诊断缺失 |
| B14 | 中 | 抽取诊断只有 `LayoutApplied` 布尔 | `IDocumentTextExtractor.cs` 的 `DocumentTextResult` | 无法回答“哪几页做了结构、几张表、方向校正了几页、模型是什么” |

---

## 二、目标与非目标

### 2.1 目标

1. **统一流水线**：PDF 文字层页、扫描页、转曲页、图片输入走同一套页面结构流程，不再按“有没有文字层”分叉出两套结果质量。
2. **扫描页结构完整**：阅读顺序、标题、表格（Markdown/HTML）、图注、图形内文字、印章、公式/竖排区域类型、页内坐标全部可得。
3. **正确优先于取巧**：模型 `Order` 作为阅读顺序主脊，启发式只做回退；方向/展平归一后逆映射回原始页面坐标。
4. **成本可控**：每页渲染 1 次、OCR 至多 1 次；无文字层页之外不额外跑方向模型；文件开启展平与 Medium 才付对应成本。
5. **可追溯**：模型规格、开关、流水线版本进入缓存键、索引 digest 与诊断；任何变化都会触发重建。
6. **一步到位**：删除旧端口、旧类型、旧分支，不留双实现/兼容配置。

### 2.2 非目标

- 公式 → LaTeX、手写体专项优化、表格跨页复杂合并算法升级（保留现有表头续接）。
- 远程 VLM 版面解析（PaddleOCR-VL、MinerU、Docling 等）与视觉模型图形描述；`VisionTranscriptionEnabled` 保持现状，仅作为“本地仍无文本”的最后兜底。
- 新增 doc/html/epub/email/音频等格式解析。
- 管理端/业务端 UI 改动；`Kind` 本期只服务索引与日志。
- GPU/Vulkan 后端选型；仍用 CPU 推理。
- 新分块策略预设；只让现有标题感知分块吃到更细的 section。

---

## 三、产品决策

| 编号 | 决策 | 理由 |
| --- | --- | --- |
| D1 | 扫描页与文字层页产出同构的 `DocumentSection`，仅 `Kind` 与文本来源不同 | 消费者（分块、检索、引用）不应感知“这页是不是扫描件” |
| D2 | 版面分析对所有页面生效；关闭时仍保留方向校正与 OCR | 版面是结构来源，不是 OCR 前置条件 |
| D3 | 阅读顺序以模型 `Order` 为主脊，未参与排序的区域按纵向锚点插入 | 标题/正文/公式有 `Order`；表格/图片/图注没有，需要稳定落点 |
| D4 | 图形区域文字无条件保留 | 没配到图注不等于没信息 |
| D5 | 页码、页眉、页脚不进入正文 | 检索噪音；与现有页眉页脚策略一致 |
| D6 | 印章独立成段并去重，使用 Medium 识别模型（懒加载） | 印章是法律/业务证据，不能当页尾杂文本 |
| D7 | OCR 模型默认 Small，可配置 Tiny/Medium；增强档渲染 300 DPI | 成本与质量折中；密集小字部署可自行升级 |
| D8 | 展平默认关闭；开启后只作用于需要 OCR 的页 | UVDoc 30MB 模型 + 全尺寸推理，默认开启会把常规扫描件成本翻倍 |
| D9 | 表格空/退化时降级为区域文本，不丢内容 | 宁可少一个 HTML 表格，也不能让整块文字消失 |
| D10 | PDF 结构化粒度改为区域级 | 让 Hierarchical 分块拿到真实标题树；页级 heading 只是现状妥协 |

---

## 四、目标架构

### 4.1 统一页面结构流水线

```
输入（PDF / 图片）
  │
  ├─ 1. 页面清单与文本层判定（PdfPig 只读 text / 乱码）
  │     产出：每页 TextSource = TextLayer | Ocr；截断页；OCR 候选页
  │
  ├─ 2. 逐页光栅（Skia，流式，每页 1 次）
  │     产出：DocumentPageImage { Png, 像素宽高, 显示页宽高(pt), Page }
  │     规则：整页内嵌位图按原生分辨率抬高 DPI（上限 300）
  │
  ├─ 3. 页面归一化（仅 OCR 页；方向默认开、展平默认关）
  │     产出：正向光栅 + OrientationDegrees + 逆映射所需的原始几何
  │
  ├─ 4. 版面分析（结构开启时所有页；结构关闭时跳过）
  │     产出：区域（Kind / RawLabel / 四边形 / Order / Score）+ 表格网格
  │
  ├─ 5. 文本获取（每页只选一个主来源）
  │     TextLayer：PDF 单词（已是显示坐标，y 向下翻转即可）
  │     Ocr：OCR 行框（归一化）→ `ToSource` 逆映射到显示坐标
  │     渲染失败兜底：整页位图 OCR（无结构，纯文本）
  │
  ├─ 6. 区域归属与顺序
  │     文本行/单词按中心点归属区域；模型 Order 排序 + 未排序区域纵向插入
  │
  ├─ 7. 组合
  │     标题 / 正文 / 表格 / 图形 / 图注 / 公式 / 竖排 / 印章 / 脚注 / 参考文献
  │     表注/图注吸附；表格填充；印章去重；页眉页脚页码丢弃
  │
  └─ 8. 跨页合并（Kind 收窄）→ DocumentTextResult + Diagnostics
```

### 4.2 坐标约定（强制）

- 所有对外坐标（`DocumentSection.Top/Left`、区域、表格、单元格）统一为**渲染页显示坐标系**：单位 pt、左上原点、y 向下，宽高等于 `DocumentPageImage.PageWidth/PageHeight`。
- `PageWidth/PageHeight` 取 PDF 页的显示尺寸：PdfPig 的 `page.Width/Height` **已按 `/Rotate` 交换**（实测：A4 竖版 `/Rotate 90` → `842×595`），渲染 PNG 的像素尺寸 = 显示尺寸 × `dpi/72`。三者自洽，不需要调用方再做一次旋转换算。
- **文字层页：不做任何旋转矩阵**。`PdfTextLines.ExtractWords` 现有 `y = PageHeight - BoundingBox.Top` 已经正确（字母坐标同样来自显示空间），只需删除 `page.Rotation.Value != 0 → return []` 的跳过。
- **方向分类只作用于“我们要自己转的光栅”**：`OrientationDegrees` 表示“为转正所做的顺时针角度”，只改变推理输入。OCR 行框/表格单元格/版面区域在输出前必须经归一化器逆映射回显示坐标；逆映射**只允许**调用 `DocumentNormalizedPage.ToSource(...)`（内部用库内 `PaddleOcrDocumentRotation.ToSource` + `RotatedSize`），禁止在版面、表格、抽取器各写一份三角公式。
- 图片输入的“pt”等价于像素（`PageWidth = PixelWidth`），不做物理尺寸假设。
- 展平（UVDoc）输出与输入同尺寸，但像素是非线性重采样；该页的 `Top/Left` 视为近似值并在诊断中注记，不影响文本与结构。
- 断言方式：`0 ≤ Left ≤ PageWidth`、`0 ≤ Top ≤ PageHeight` 对 0/90/180/270 四角度均成立（`/Rotate` 用例走文字层，方向分类用例走 OCR 光栅）。

### 4.3 端口与职责

| 端口 | 职责 | 关键变化 |
| --- | --- | --- |
| `IDocumentPageRenderer` | PDF 页 → 光栅 + 几何 | 新增流式 `RenderPagesAsync`；`DocumentPageImage` 增加像素/页面几何；整页位图 DPI 抬高；几何直接取 PdfPig 的旋转后尺寸 |
| `IDocumentPageNormalizer`（新） | 方向分类 + 可选展平 + 逆映射 | 独立开关；返回正向光栅、旋转角度与 `ToSource` 逆映射方法（唯一坐标换算出口） |
| `IDocumentLayoutAnalyzer`（原 `IPdfLayoutAnalyzer`） | 正向光栅 → 区域 + 表格 | 不再接收 PDF、不自行渲染、不打开 PdfPig；输出 `Order/Kind/Polygon`；用 `PaddleOcrLayoutRectifier` 裁剪 |
| `IDocumentOcrEngine` | 光栅 → 文本 + 行框；印章识别 | 字符框改行框；删除 CTC 对齐与引擎内印章追加；新增 `RecognizeSealAsync`；模型规格可配 |
| `IDocumentTextExtractor` | 编排上述端口 | 重写 PDF 分支与图片分支；区域级 sections；诊断；预算统管（含结构推理） |

> 端口拆分原则：归一化解决“看得正”，版面解决“看得懂”，OCR 解决“读得出”，三者开关与失败互不绑架。

---

## 五、能力设计

### 5.1 方向校正与文档展平

- **方向分类**：所有需要 OCR 的页在版面分析前调用 `PaddleOcrDocumentOrientationClassifier`（500×500 约 3 ms）。输出 `OrientationDegrees` 表示“为转正所做的顺时针角度”；同时返回 `PaddleOcrDocumentRotation`（`ToSource` / `RotatedSize`）作为唯一逆映射出口。
  - 文字层页跳过：`/Rotate` 已由 PdfPig 折算进 `page.Width/Height` 与字母坐标（实测见 §4.2），文字层不需要 OCR 也就不需要猜方向。
  - 图片页与扫描页默认启用；`Rag:OrientationCorrectionEnabled=false` 时关闭。
- **展平**：`PaddleOcrDocumentUnwarper`（UVDoc）默认关闭；`Rag:UnwarpEnabled=true` 时对需要 OCR 的页在方向校正后执行。超过 `MaxImagePixels` 的页跳过并注记。
- **倾斜/透视**：不额外接入去畸变模型；页面内区域裁剪统一走 `PaddleOcrLayoutRectifier`（V4 的 `Deformation` 提供旋转/剪切/透视估计），表格裁剪因此对轻度歪斜更稳。
- **失败降级**：方向模型加载/推理失败 → 按 0° 继续，注记 `orientation-unavailable`；展平失败 → 用原光栅继续，注记 `unwarp-failed`。均不阻断抽取。
- **预算**：方向分类（~3 ms）不计页预算、不占时长窗口；展平与版面/表结构/印章推理**计入** `OcrBudgetSeconds`（见 §5.2）。

### 5.2 版面、阅读顺序与区域类型

- **标签到语义**（`RawLabel` 保留原值供诊断）：

| 模型标签 | Kind | 处理 |
| --- | --- | --- |
| `doc_title` / `paragraph_title` | `Title` | 独立标题段；`doc_title` 层级 1，`paragraph_title` 按文本推断、缺省 2 |
| `text` / `content` / `abstract` / `algorithm` / `aside_text` | `Body` | 正文 |
| `table` | `Table` | 表格裁剪 + 结构识别 |
| `image` / `chart` / `header_image` / `footer_image` | `Figure` | 保留区域内文字；图注可吸附 |
| `figure_title` | `FigureCaption` | 距表格更近时改判 `TableCaption`（沿用现有距离规则） |
| `display_formula` / `inline_formula` / `formula_number` | `Formula` | 保留原文，不承诺 LaTeX；`formula_number` 仅作为公式区语义 |
| `vertical_text` | `VerticalText` | 保留原文与类型 |
| `seal` | `Seal` | 印章独立识别与去重 |
| `footnote` / `vision_footnote` | `Footnote` | 保留 |
| `reference` / `reference_content` | `Reference` | 保留 |
| `number` | `PageNumber` | 丢弃 |
| `header` / `footer` | `HeaderFooter` | 丢弃 |
| 其它 | `Body` | 保守回退 |

- **阅读顺序**：
  1. 有 `Order` 的区域按 `Order` 升序形成主脊（标题、正文、公式、竖排、参考文献均有 `Order`）。
  2. 无 `Order` 的区域（表格、图片、图注、脚注、侧栏）按“主脊中 Top 小于本区域 Top 的区域数量”作为插入下标；同下标按 `Left`、`Top` 排序。这样表格/图片不会跨过正文流，也不会被硬塞到页首。
  3. 若整页没有任何 `Order`（模型降级/旧模型），整页回退到现有 `PdfReadingOrder.Order`（XY-cut），保证行为可预测。`PdfReadingOrder` 在新架构里**只作回退路径**，新代码不得另写第四套几何排序。
- **区域几何**：契约同时保留轴对齐包围盒与四角 `Polygon`；裁剪与单元格映射用四边形，输出坐标用逆变换后的包围盒。
- **成本与预算（R13）**：版面推理只在“结构开启 + 该页需要处理”时发生；**OCR 页的版面/表结构/印章推理全部落在同一个 `OcrBudget` 时间窗内**，抽取器在每个页开始前复查 `IsTimeExhausted`，耗尽则剩余页直接进 `UnreadablePages` 并注记，不抛超时。文字层页的版面成本与现状一致（现状已对所有文字层页做版面）。

### 5.3 文本来源选择

| 页面情况 | 主来源 | 说明 |
| --- | --- | --- |
| 有文字层且未乱码 | PDF 单词 | 坐标精确、零 OCR 成本；`/Rotate` 页已由 PdfPig 归一到显示坐标，无需额外变换 |
| 无文字层 / 转曲 / 乱码且可 OCR | 渲染光栅 OCR | 先归一化、再版面、再 OCR；行框逆映射 |
| 无文字层、渲染失败但存在整页可解位图 | 位图 OCR（兜底） | 无结构，纯文本 section；不消费结构预算 |
| 以上都不行 | 视觉模型兜底（现有） | 不在本方案范围 |

- **DPI 规则**：`limits.RenderDpi` 为基础（附件 150 / 增强 300）。若页面被单个内嵌位图覆盖 ≥80% 面积，渲染 DPI 抬到 `min(原生 DPI, 300)` 且不低于基础值——这就是删除“内嵌位图优先 OCR”分支后仍不丢细节的保证。
- **OCR 契约**：一次调用返回整页文本 + 行框 + 分数；行框为归一化坐标（左上原点、y 向下）。不再要求字符框，删除 `ReturnCtcAlignment`。
- **行框用途**：区域归属、表格单元格填充、section 首坐标、阅读顺序与诊断；不再把首字符框当唯一坐标来源。

### 5.4 表格还原（扫描页与文字层页同构）

1. 版面给出 `Table` 区域与四边形；用 `PaddleOcrLayoutRectifier` 裁剪（含形变矫正），按面积取前 8 张/页。
2. `PaddleOcrTableClassifier` 分类有线/无线（用于诊断与退化判定）。
3. `PaddleOcrTableStructureRecognizer`（SLANet_plus）产出 HTML 结构 token 与单元格框；`TableGridBuilder` 映射回页面 pt。
4. **填充**：`TableGridText` 的输入统一为 `TextSpan`。文字层页传 PDF 单词，OCR 页传 OCR 行；按“中心点落在单元格内”归属，`GroupLines` 聚行。合并单元格只在起点输出文字（现有语义）。
5. **降级**：
   - 结构识别失败，或 `RowCount/ColumnCount ≤ 1`（退化网格）→ 不产出 Markdown/HTML，把该区域按 `Table` 区域文本输出，内容不丢。
   - 全表无文字 → 同样降级为区域文本（若区域也无文本则自然为空）。
6. **不做**：数字页空单元格的裁剪补 OCR（成本高、收益低）；跨页表格仍由 `CrossPageSectionMerger` 按表头完全一致续接。

### 5.5 图形与图注

- `Figure` 区域内的文字（文字层单词或 OCR 行）**无条件**形成 `Figure` section，不再以“图注配对成功”为前置条件。
- 图注吸附：`FigureCaption` 与最近的 `Figure` 若相邻，合并为一个 `Figure` section（`Heading` 取图注首行，文本 = 图内文字 + 图注），与现有行为一致；不相邻时各自成段。
- `TableCaption` 吸附加到最近的 `Table`，进入 `<caption>`（沿用 `ResolveTableCaption` 的距离与消费语义）。
- 没有文字的图片不产出空 section；本期不生成视觉描述。

### 5.6 印章

- 版面中的 `Seal` 区域触发印章识别。
- **整页检测的触发条件（R14）**：只有“**该 OCR 页拿不到版面结构**”（`LayoutAnalysisEnabled=false`，或 `AnalyzeAsync` 返回 `null`）且 `SealRecognitionEnabled=true` 时，才对整页跑一次印章检测；每页至多 1 次，计入同一时间预算。结构可用时不做整页检测——版面已经给出 `Seal` 区域，再检测一遍是纯成本。
  - **文字层页不做整页检测**：该路径没有识别预算，300 页数字文档会因此白跑 300 次检测推理；而印章几乎只出现在扫描/盖章文档上，它们本来就走 OCR 路径。
  - 去重：印章文字若已被同页正文完整包含（忽略空白）则不产出 `Seal` 片段，避免 `Text` 重复。
- 识别器使用 **Medium 识别模型 + `PaddleOcrSealDetector`**，懒加载；主 OCR 已是 Medium 时复用其识别模型，避免重复加载。
- 输出独立 `Seal` section，坐标为印章框位置。去重规则：
  1. 印章识别文本（去空白、小写）若已被同页其它 section 完整包含 → 不产出 `Seal`，避免 `Text` 重复。
  2. 印章区域内的整页 OCR 行被印章识别结果替换，不再同时进入正文。
  - 执行顺序固定：先完成该页所有 OCR 行归属 → 再判定印章区域是否被已有 section 覆盖 → 再决定替换或新增。不允许“先加 Seal 再回头删行”，否则 `Text == join(Sections)` 难保。
- `Rag:SealRecognitionEnabled=false` 时完全跳过印章检测与识别，版面中的 `Seal` 区域按 `Body` 文本处理（不丢文字）。

### 5.7 公式、竖排、脚注、参考文献、页码

- `Formula` / `VerticalText` / `Footnote` / `Reference` 均保留原文并带 `Kind`，参与阅读顺序；分块可据此做后续增强（本期不改分块算法）。
- `HeaderFooter` 一律不产出 section。
- `PageNumber` 丢弃**必须带形状 + 位置双守卫（R8/P2）**：文本满足 `^\d{1,4}$`、`^[-\u2013\u2014]\s*\d{1,4}\s*[-\u2013\u2014]$`、罗马数字（`^[ivxlcdm]{1,7}$`，忽略大小写）、`^\d{1,4}\s*/\s*\d{1,4}$` 或 `^第\s*\d{1,4}\s*页(共\s*\d{1,4}\s*页)?$` 且长度 ≤ 16，**并且区域落在页眉/页脚带（上下各占页高 12%）**时才丢弃；否则降级为 `Body`。只判形状不够：表格里的单价 `1`、年份 `2024` 与页码形状完全一致，但它们在页面中部，"内容不丢"优先级高于"少一行噪音"。判定抽 `PageNumberGuard.IsPageNumber(text, pageHeight, top, bottom)`，单测锁定（`1`@页脚丢弃 / `1`@页中保留）。
- 公式无 LaTeX：`Kind` 是语义标记，不是结构化承诺。

### 5.8 图片输入

- 图片解码为单页 `DocumentPageImage`（1 px = 1 pt），进入与 PDF 完全相同的归一化 → 版面 → 表格 → OCR 流程。
- 方向默认校正；展平按配置。失败分类沿用 `DocumentOcrFailureKind`（Unsupported/Corrupted/EngineUnavailable/NoText）。
- 成功时 `OcrPages=[1]`、`LayoutApplied` 反映结构是否真正应用。

### 5.9 分段与跨页合并

- **区域级 section**：每个非空区域一个 section；`Title` 带 `Heading` 与层级，`Body` 为 `Heading=null`，表格带 `Html`。这样 Hierarchical 分块的标题栈对 PDF 真正生效（现状只有页级 heading）。
- **标题不成块（R12/P3）**：`Title` 区域的 `Text` 就是标题本身，若照常成块，一篇 200 页手册会多出上千个“只有标题”的碎片块（embedding 成本、召回同质化、TopK 被标题挤占）。因此分块入口增加一次过滤：`Kind is Title` **只入标题栈、不入块**——Hierarchical 的面包屑与父子块的 `PrefixText` 都会带上标题文字，内容不丢；过滤落在 `KnowledgeChunker` 调用分块策略之前，用 `DocumentSectionKind` 判定（`SectionRegion.IsHeadingOnly`），不新增分块预设、不改递归/语义算法的切分口径。
  - **图注/表注不过滤**：`FigureCaption`/`TableCaption` 的正文就是注文本身（相邻时已由图注吸附/表注吸附并入 `Figure`/`Table` 片段），滤掉即等于丢内容，因此只做 `Title`。
  - **全篇只有标题**（目录页）：Hierarchical 跳过所有区块后回退递归分块，不让索引失败；尾随标题（文档以标题结尾）在父子模式下单独成块。
- **顺序与完整性**：section 顺序 = 阅读顺序；`Text` 始终由 `BuildFromSections` 以 `"\n"` 连接，`DocumentTextResult.Text == join(Sections.Text)` 不变量保持不变。
- **跨页合并**：`CrossPageSectionMerger` 只处理 `Body`（断词/标点续接）与 `Table`（表头完全一致续接）；`Title`/`Figure`/`FigureCaption`/`Seal`/`Formula`/`Reference` 原样保留，避免把两页标题拼成一段、把两页印章拼成一行。
- **截断**：按页累计字符数，超过 `MaxChars` 立即停止后续页并置 `Truncated`；已产出的 sections 不回滚。

### 5.10 诊断与日志

- `DocumentTextResult` 增加 `Diagnostics`（可空）：
  `PipelineVersion`、`OcrModel`、`StructurePages`、`TableCount`、`FigureCount`、`SealCount`、`OrientationPages`、`UnwarpPages`、`DegradedReasons`。
- 索引器把诊断写入一条 `[LoggerMessage]` 摘要（Info），不新增数据库列；现有 `OcrFailureKind`、`OcrPages`、`UnreadablePages` 语义不变。
- 结构/方向/展平/印章的模型加载失败、单页推理失败、预算跳过，均以诊断原因字符串聚合进 `Note`/`Diagnostics`，不抛业务异常。

---

## 六、契约变更

### 6.1 文档片段与抽取结果

```csharp
public enum DocumentSectionKind
{
    Body, Title, Table, Figure, FigureCaption, TableCaption,
    Formula, VerticalText, Seal, Footnote, Reference
}

public sealed record DocumentSection(
    string Text, string? Heading = null, int? HeadingLevel = null, int? Page = null,
    string? Html = null, double? Top = null, double? Left = null,
    DocumentSectionKind Kind = DocumentSectionKind.Body);

public sealed record DocumentExtractionDiagnostics(
    int PipelineVersion, string OcrModel, int StructurePages, int TableCount,
    int FigureCount, int SealCount, int OrientationPages, int UnwarpPages,
    IReadOnlyList<string> DegradedReasons);
```

- `DocumentTextResult` 增加 `DocumentExtractionDiagnostics? Diagnostics { get; init; }`。
- 现有 `LayoutApplied` 保留，语义改为“至少一页真正应用了版面结构”。

### 6.2 页面光栅与渲染

```csharp
public sealed record DocumentPageImage(
    int Page, string MimeType, byte[] Bytes,
    int PixelWidth = 0, int PixelHeight = 0,
    double PageWidth = 0, double PageHeight = 0);

public interface IDocumentPageRenderer
{
    // 流式：页面结构流水线使用，逐页产出、逐页释放
    IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(
        ReadOnlyMemory<byte> content, IReadOnlyList<int> pages, int dpi, CancellationToken ct = default);

    // 批量：视觉转录 ≤4 页的小集合便利方法（内部委托流式实现）
    Task<IReadOnlyList<DocumentPageImage>> RenderAsync(
        ReadOnlyMemory<byte> content, IReadOnlyList<int> pages, int dpi, CancellationToken ct = default);
}
```

### 6.3 归一化

```csharp
public sealed record DocumentNormalizationOptions(
    bool CorrectOrientation = true, bool Unwarp = false);

/// <summary>
/// 归一化结果：<see cref="Page"/> 是“正向光栅”（像素尺寸 = 正向页宽高 × dpi/72），
/// 所有对外坐标仍必须是原始显示坐标，因此必须经 <see cref="ToSource"/> 逆映射。
/// </summary>
public sealed record DocumentNormalizedPage(
    DocumentPageImage Page, int OrientationDegrees, bool Unwarped,
    DocumentOcrFailureKind FailureKind = DocumentOcrFailureKind.None, string? Note = null)
{
    /// <summary>把“正向光栅”上的显示坐标（pt）逆映射回原始显示坐标；0° 原样返回。</summary>
    public DocumentPoint ToSource(DocumentPoint point) => /* PaddleOcrDocumentRotation.ToSource */;

    /// <summary>把正向光栅上的轴对齐矩形逆映射为原始显示坐标下的包围盒。</summary>
    public (double Left, double Top, double Right, double Bottom) ToSource(
        double left, double top, double right, double bottom) => /* 四角映射后取包围盒 */;
}

public interface IDocumentPageNormalizer
{
    Task<DocumentNormalizedPage> NormalizeAsync(
        DocumentPageImage page, DocumentNormalizationOptions options, CancellationToken ct = default);
}
```

- `ToSource` 是**唯一**坐标换算出口：版面区域、表格单元格、OCR 行框在离开归一化阶段前都必须过它；抽取器与表格填充器不允许再出现 `if (degrees == 90)` 这类分支。
- 90°/270° 逆映射会交换宽高，`RotatedSize` 一并暴露，供裁剪/像素换算使用。

### 6.4 版面

```csharp
public enum DocumentRegionKind
{
    Body, Title, Table, Figure, FigureCaption, TableCaption,
    Formula, VerticalText, Seal, Footnote, Reference, PageNumber, HeaderFooter
}

public enum DocumentTableKind { Unknown, Wired, Wireless }

public sealed record DocumentPoint(double X, double Y);

public sealed record DocumentLayoutRegion(
    DocumentRegionKind Kind, string RawLabel, double Score,
    double Left, double Top, double Right, double Bottom,
    int? Order = null, IReadOnlyList<DocumentPoint>? Polygon = null);

public sealed record DocumentLayoutPage(
    int Page, IReadOnlyList<DocumentLayoutRegion> Regions, string? Note = null);

public sealed record DocumentLayoutTable(
    int Page, double Left, double Top, double Right, double Bottom,
    int RowCount, int ColumnCount, DocumentTableKind Kind,
    IReadOnlyList<DocumentLayoutTableCell> Cells);

public sealed record DocumentLayoutTableCell(
    int Row, int Column, int RowSpan, int ColumnSpan, bool IsHeader,
    double Left, double Top, double Right, double Bottom);

public interface IDocumentLayoutAnalyzer
{
    bool IsAvailable { get; }
    Task<DocumentLayoutPage?> AnalyzeAsync(DocumentPageImage page, CancellationToken ct = default);
}
```

- 删除 `IPdfLayoutAnalyzer`、`PdfLayoutAnalysisResult`、`PdfLayoutPage`、`PdfLayoutRegion`、`PdfTableGrid`、`PdfTableCell`；调用方一次性改名，不保留别名。
- `AnalyzeAsync` 返回 `null` 表示该页无结构（模型未启用/加载失败/推理失败），由调用方按纯文本处理。

### 6.5 OCR

```csharp
public enum DocumentOcrModelSize { Tiny, Small, Medium }

public sealed record OcrTextLine(
    string Text, double Left, double Top, double Right, double Bottom, double Score);

public sealed record OcrRecognitionResult(
    string? Text, DocumentOcrFailureKind FailureKind = DocumentOcrFailureKind.None,
    IReadOnlyList<OcrTextLine>? Lines = null);

public interface IDocumentOcrEngine
{
    bool IsAvailable { get; }
    string? UnavailableReason { get; }
    Task<OcrRecognitionResult> RecognizeAsync(ReadOnlyMemory<byte> imageBytes, CancellationToken ct = default);
    Task<OcrRecognitionResult> RecognizeSealAsync(ReadOnlyMemory<byte> imageBytes, CancellationToken ct = default);
}
```

- 删除 `OcrTextBox`、`OcrCharBoxMatcher`；字符框不再跨端口传递。
- `RecognizeAsync` 不再追加印章文本；印章只经 `RecognizeSealAsync`。

### 6.6 抽取上限与流水线版本

```csharp
public sealed record DocumentExtractionLimits(
    int MaxChars, int MaxPdfPages, int MaxBytes = 0,
    int MaxTableRows = 20_000, int MaxOcrPages = 30, int OcrBudgetSeconds = 20,
    int RenderDpi = 150,
    DocumentOcrModelSize OcrModelSize = DocumentOcrModelSize.Small,
    bool LayoutAnalysisEnabled = true,
    bool OrientationCorrectionEnabled = true,
    bool UnwarpEnabled = false,
    bool SealRecognitionEnabled = true);

public static class DocumentExtractionPipeline
{
    /// <summary>抽取语义版本：模型接线、阅读顺序、分段粒度变化时递增。</summary>
    public const int Version = 2;
}
```

---

## 七、配置、摘要与缓存

### 7.1 配置键

| 键 | 类型 | 默认 | 消费方 | 说明 |
| --- | --- | --- | --- | --- |
| `Ai:Rag:LayoutAnalysisEnabled` | bool | `true` | 版面分析 | 现有键；语义扩展为“所有页面的结构来源” |
| `Ai:Rag:OcrModelSize` | string | `Small` | OCR 引擎 | `Tiny`/`Small`/`Medium`；非法值启动失败 |
| `Ai:Rag:OrientationCorrectionEnabled` | bool | `true` | 归一化 | 扫描页/图片方向校正 |
| `Ai:Rag:UnwarpEnabled` | bool | `false` | 归一化 | UVDoc 展平；打开前评估内存 |
| `Ai:Rag:SealRecognitionEnabled` | bool | `true` | 印章识别 | 关闭后印章区域按正文处理 |

- 同步修改 `backend/appsettings.Shared.json`、`backend/config.manifest.json`（含消费方说明）。
- `ConfigConsistencyValidator` 增加 `OcrModelSize` 枚举校验（`Error` 拒绝启动）；`LayoutAnalysisEnabled=false` 且 `SealRecognitionEnabled=true` 时打 `Warning`（印章退回整页检测，每页一次额外推理），不拒绝启动。
- 新增包（`Directory.Packages.props`；**版本按 nuget 实际可用取，不强行统一**，仓库既有 `TableStructure`/`SealDetection` 也是 1.0.1）：

  | 包 | 版本 |
  | --- | --- |
  | `Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny` | `1.0.0` |
  | `Sdcb.SimdPaddleOCR.Models.ChineseV6Medium` | `1.0.0` |
  | `Sdcb.SimdPaddleOCR.Models.DocumentOrientation` | `1.0.0` |
  | `Sdcb.SimdPaddleOCR.Models.TableClassification` | `1.0.1` |
  | `Sdcb.SimdPaddleOCR.Models.DocumentUnwarping` | `1.0.1` |

- `MudAdmin.Documents.csproj` 增加对应无版本 `<PackageReference>`。
- 模型 Provider 类名按包内实际（`DocLayoutV4Model`/`SealDetectionModel` 同风格）：接线时先 `OpenRead()` 验证，加载失败走既有降级路径。

### 7.2 有效参数进入摘要与缓存

`AiKnowledgeIndexer.ComputeIndexDigest` 增加：

```
DocumentExtractionPipeline.Version
OcrModelSize
LayoutAnalysisEnabled
OrientationCorrectionEnabled
UnwarpEnabled
SealRecognitionEnabled
RenderDpi
```

- 这些值从 `DocumentExtractionLimitsFactory`（`Api.Contracts/Documents`）的结果序列化，保证“实际生效值”入摘要，而不是配置原值。该工厂是附件、索引、远程文件工具、缓存装饰器的**唯一** limits 来源（A4），杜绝“索引侧 Basic 档吃默认 150 DPI、附件侧吃配置 DPI”却共用一组 digest 维度的错位。
  - 放在 Contracts 而不是 Documents：索引模块只允许引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions（ArchTests 门禁），而映射需要同时读 `AiAttachmentOptions` 与 `AiRagOptions`，只有 Contracts 这一层能同时看见二者。
  - 三个入口：`ForAttachment(attachment, rag)`（附件/文档工具）、`ForIndex(rag, maxOcrPages, budgetSeconds, renderDpi)`（索引档位由模块算好）、`ApplyRagSwitches(limits, rag)`（自带体积策略的工具仍需附加同一组开关）。
- `CachedDocumentTextExtractor.BuildKey` 增加同样的字段 + `DocumentExtractionPipeline.Version`。
- 由于项目未发布，旧缓存直接失效即可；不写版本迁移。

---

## 八、实现落点与删除清单

### 8.1 文件级落点

| 文件 | 动作 |
| --- | --- |
| `backend/framework/MudAdmin.Api.Contracts/Documents/IDocumentTextExtractor.cs` | 修改：`DocumentSectionKind`、`Diagnostics`、limits 新字段、`OcrTextLine`、`RecognizeSealAsync`、流水线版本 |
| `backend/framework/MudAdmin.Api.Contracts/Documents/IDocumentPageRenderer.cs` | 修改：`DocumentPageImage` 几何 + 流式 `RenderPagesAsync` |
| `backend/framework/MudAdmin.Api.Contracts/Documents/IDocumentPageNormalizer.cs` | 新增（含 `ToSource` 逆映射出口） |
| `backend/framework/MudAdmin.Api.Contracts/Documents/DocumentExtractionLimitsFactory.cs` | 新增：配置 → limits 的唯一映射点（附件 / 索引 / 远程工具 / 缓存） |
| `backend/framework/MudAdmin.Api.Contracts/Documents/IPdfLayoutAnalyzer.cs` | 删除，替换为 `IDocumentLayoutAnalyzer.cs` |
| `backend/framework/MudAdmin.Documents/Extraction/PdfPageRenderer.cs` | 重写：流式、几何（PdfPig 旋转后尺寸）、整页位图 DPI 抬高 |
| `backend/framework/MudAdmin.Documents/Extraction/PaddleOcrEngine.cs` | 重写识别结果：行框、模型选型、印章专用识别；删除 CTC 与印章追加 |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/BitmapOps.cs` | 新增：转不透明 BGRA / 旋转 / 裁切（合并现有 3 处位图样板） |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/PageNormalizer.cs` | 新增：方向 + 展平 + `ToSource` |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/DocumentLayoutAnalyzer.cs` | 由 `PdfLayoutAnalyzer.cs` 重写：光栅输入、Rectifier、Order/Kind/Polygon、表格分类 |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/RegionOrderer.cs` | 新增：模型 Order + 纵向锚点；无 Order 回退 `PdfReadingOrder` |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/TextSpan.cs` | 新增：`PdfTextWord` 收敛为单类型 `TextSpan`（internal，PDF 单词与 OCR 行同一形态） |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/PageNumberGuard.cs` | 新增：页码形状守卫 |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/PdfTextLines.cs` | 修改：删除旋转跳过；`TextSpan` 适配 |
| `backend/framework/MudAdmin.Documents/Extraction/OcrCharBoxMatcher.cs` | 删除 |
| `backend/framework/MudAdmin.Documents/Extraction/Tables/*` | 修改：填充输入统一 `TextSpan`；表格降级 |
| `backend/framework/MudAdmin.Documents/Extraction/DocumentTextExtractor.cs` | 重写 PDF/图片分支与 section 组装；删除 `ReadPageSizes` |
| `backend/framework/MudAdmin.Documents/Extraction/CrossPageSectionMerger.cs` | 修改：按 `Kind` 收窄 |
| `backend/framework/MudAdmin.Documents/Extraction/CachedDocumentTextExtractor.cs` | 修改：缓存键 |
| `backend/framework/MudAdmin.Documents/Extraction/DefaultExtractionLimits.cs` | 删除：映射逻辑上移到 Contracts 的 `DocumentExtractionLimitsFactory` |
| `backend/framework/MudAdmin.Documents/DocumentsServiceCollectionExtensions.cs` | 修改：注册 normalizer / 新分析器 |
| `backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs` | 修改：4 个 `Rag` 选项 |
| `backend/framework/MudAdmin.Infrastructure/Configuration/ConfigConsistencyValidator.cs` | 修改：模型规格校验 |
| `backend/framework/MudAdmin.Ai/Chat/AiAttachmentContentLoader.cs` | 修改：limits 走 `Resolve` |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Application/Indexing/AiKnowledgeIndexer.cs` | 修改：limits 映射改用 `Resolve`、digest、诊断日志 |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Application/Chunking/KnowledgeChunker.cs` | 修改：按 `Kind=Title` 过滤，标题只入栈不成块（R12） |
| `backend/tests/MudAdmin.UnitTests/TestDoubles/*` | 修改：替身收敛（渲染/归一化/版面/OCR 行框） |
| `backend/appsettings.Shared.json` / `backend/config.manifest.json` | 修改：新键与说明 |
| `backend/Directory.Packages.props` / `MudAdmin.Documents.csproj` | 修改：5 个模型包 |
| `docs/需求说明-05-AI.md` | 修改：PDF/OCR 能力描述同步新流水线 |

### 8.2 明确删除

- `IPdfLayoutAnalyzer` 及其记录类型、`PdfLayoutAnalyzer` 内部 PDF 打开与 144 DPI 渲染。
- `OcrCharBoxMatcher`、`OcrTextBox`、`ReturnCtcAlignment`。
- `PaddleOcrEngine.AppendSealText` 与整页 OCR 后的印章拼接。
- `DocumentTextExtractor.TryOcrEmbeddedImagesAsync` 的“优先”地位（仅保留为渲染失败兜底）。
- `DocumentTextExtractor.ReadPageSizes`（第三次打开 PdfPig；几何已进 `DocumentPageImage`，无人消费即死代码）。
- `PdfTextLines.ExtractWords` 与 `PdfLayoutAnalyzer.DetectPage` 里的 `Rotation.Value != 0` 跳过（成因已被实测推翻）。
- `DocumentPageImage` 旧的三参数构造不再是完整事实（改为带几何的记录；未填几何的调用方仅限视觉转录，不参与坐标）。
- 不保留 `PdfLayout*` 类型别名、不保留旧配置键、不做双流水线开关。

---

## 九、测试与门禁

### 9.1 单元测试（离线，假引擎/假模型）

新增 `DocumentTextExtractorStructureTests`：

1. **扫描页表格**：假渲染器 + 假 OCR 行 + 假版面（表格区域/单元格）→ 结果含 Markdown 与 HTML，单元格文字正确，`Kind=Table`。
2. **文字层页零 OCR**：假 OCR 记录调用次数，断言为 0；表格由 PDF 单词填充。
3. **旋转页字坐标**：`/Rotate 90/180/270` 各一例（文字层 + 扫描层各一组），区域与 `Top/Left` 落在 `[0, PageWidth] × [0, PageHeight]`；阅读顺序不反转。文字层用例同时断言“没有走旋转矩阵”（坐标来源仍为 `page.Width/Height`）。
4. **图形文字保留**：无图注的 `Figure` 区域文字出现在 sections；有图注时合并为一个 section。
5. **印章去重**：整页 OCR 已含印章文本时不产出 `Seal`；未含时产出独立 `Seal` 且不与正文重复；`SealRecognitionEnabled=false` 时印章文字仍以 `Body` 出现。
6. **页眉页脚页码丢弃**：三类区域均不产生 section；**反例**：`number` 区域的文本为 `1`（表格单价）且位于页面中部时降级为 `Body`，内容不丢。
7. **表格降级**：`RowCount=1` 或结构失败时输出 `Table` 区域文本，不丢字。
8. **版面关闭**：`LayoutAnalysisEnabled=false` 时 OCR 页仍按行框给出 `Top/Left`，结构不应用但文本成功；同时确认该页走了“整页印章检测至多 1 次”的分支。
9. **预算耗尽**：超出 `MaxOcrPages`/时长后剩余 OCR 页进 `UnreadablePages`，不抛异常；**新增**：把假版面的耗时计入后，断言“版面耗时也算预算”（用可控时钟/注入 `TimeProvider` 或直接构造已超时预算）。
10. **图片输入**：方向 90° + 表格区域 → 逆映射坐标正确，`OcrPages=[1]`。
11. **截断**：超过 `MaxChars` 停止后续页，已产出内容完整。
12. **标题不成块（R12）**：区域级 sections 进 `KnowledgeChunker`，断言标题文本只出现在块的 `PrefixText`/`Heading` 中，不产生“只有标题”的独立块。

新增/更新：

- `RegionOrdererTests`：Order 主脊、无序区域纵向插入、全无序回退 XY-cut。
- `PageOrientationMapperTests`：四个角度的 `ToSource` 正/逆映射；90°/270° 宽高交换。
- `PdfTextLinesRotationTests`：`/Rotate` 页单词坐标（原 `PdfLayoutTests` 中“旋转页返回空”的断言删除，改为“旋转页仍有单词且落在显示范围内”）。
- `PageNumberGuardTests`：页码/罗马数字/`第 N 页` 丢弃；`1`/`2024`/`第五章` 不丢。
- `CachedDocumentTextExtractorTests`：任一新增 limits 字段或 `Version` 变化 → 键变化。
- `AiKnowledgeIndexerTests`：`ComputeIndexDigest` 对模型规格/开关/版本敏感；OCR 失败分类落库行为不变。
- `PaddleOcrEngineTests`：行框数量/归一化、模型规格选择、印章识别不写入主文本。
- `PdfPageRendererTests`：流式顺序、几何字段（含 `/Rotate` 页的宽高交换）、整页位图 DPI 抬高（用可控位图夹具）。
- 测试替身（**收敛为各一份**）：`NoopDocumentPageRenderer`（实现流式）、`NoopPageNormalizer`、`NoopDocumentLayoutAnalyzer`、`FakeOcrEngine`（行框 + `Calls` 计数）。四个现有测试文件里各自内联的 `NoopPageRenderer` 一律删除。

### 9.2 契约与架构门禁

- `DocumentTextExtractorSectionsTests` / `ExtractorSectionJoinTests`：`Text == join(Sections.Text)` 继续成立。
- `ConfigManifestArchitectureTests`：新键双向登记。
- `InfrastructureBoundaryTests`：`MudAdmin.Documents` 仍只引用 SharedKernel + Api.Contracts。
- 日志门禁：所有新增日志使用 `[LoggerMessage]`；禁止 `DateTime.Now`；JSON 一律 `JsonDefaults`。

### 9.3 真实模型冒烟（环境门控）

夹具统一放 `backend/tests/fixtures/ocr/`（`README.md` 记录来源与授权，单文件 ≤2 MB），环境变量 `MUDADMIN_LAYOUT_MODEL_SMOKE=1` 触发；沿用既有 `MUDADMIN_OCR_IMAGE` 的 `SkippableFact + Skip.If` 写法。

- 旋转扫描页：方向校正后文本顺序正确。
- 扫描表格：HTML 含多行多列且有单元格文本。
- 图形 + 图注：图内文字保留。
- 印章：独立 `Seal`，不与正文重复。
- 无线表格：分类为 `Wireless`；结构退化时降级为区域文本。
- 无环境时 `Skip.If(true, ...)`，报告中显示跳过。

### 9.4 门禁命令

- 后端：`dotnet build MudAdmin.slnx` + 各测试工程（按本机 PowerShell 限制手动执行 gate 步骤）+ `./tools/gate.ps1` 全绿。
- 冒烟：`MUDADMIN_LAYOUT_MODEL_SMOKE=1 dotnet test tests/MudAdmin.UnitTests --filter "FullyQualifiedName~OcrSmokeTests"`。
- 前端无改动，不跑前端门禁；若 `DocumentSection` 意外外泄到 API，再补契约测试（预期不外泄）。

---

## 十、里程碑与工作量

| 阶段 | 内容 | 产出 | 人日 |
| --- | --- | --- | --- |
| M1 | 契约与配置：新类型、端口拆分、limits、流水线版本、manifest、模型包 | 编译通过（测试暂红） | 0.5 |
| M2 | 渲染与归一化：流式渲染、几何、DPI 抬高、方向/展平、`ToSource` | 渲染/归一化单测绿 | 1.5 |
| M3 | 版面与顺序：光栅输入、Rectifier、Kind/Order、表格分类、`RegionOrderer` | 版面单测绿 | 1.5 |
| M4 | 抽取器重写：文本源、区域组装、表格/图形/印章、跨页合并、图片、预算统管 | 抽取结构单测绿 | 2.5 |
| M5 | 索引/缓存/配置/分块：digest、缓存键、诊断日志、标题不成块、配置文档 | 索引+分块单测绿 | 1.0 |
| M6 | 真实模型冒烟与全量门禁、清理旧类型/测试替身 | 全部门禁绿 | 1.5 |
| 合计 | | | **8.5** |

> 依赖顺序：M1 → M2/M3 可并行 → M4 → M5/M6。M4 是风险最高的一段，必须先有 M3 的稳定输出。
> 复审后 M2 的实际成本低于 v1.0 估计（旋转矩阵与逆映射数学已被 `ToSource` 与 PdfPig 归一化吃掉），M5 多出“标题不成块”的小改动，总量不变。

---

## 十一、风险与应对

| 风险 | 影响 | 应对 |
| --- | --- | --- |
| 版面模型常驻约 1 GB，叠加 Medium/展平后内存上升 | JobWorker 内存压力 | 模型单例、按需懒加载；展平默认关闭；Medium 仅印章懒加载；文档流式处理，不持有全页列表 |
| 扫描表格结构识别质量不稳定 | 产出错误 HTML | 有线/无线分类 + `RowCount/ColumnCount ≤ 1` 退化判定 → 降级区域文本；真实扫描夹具回归 |
| 阅读顺序在混合 Order/null 区域仍有边缘错序 | 引用顺序错误 | Order 主脊 + 纵向锚点；全无序回退 XY-cut；双栏/侧栏夹具锁定 |
| ~~旋转逆映射写错导致坐标越界~~ **（复审后此项消失）** | — | 文字层不需要旋转矩阵（PdfPig 已归一）；OCR 侧逆映射只有 `ToSource` 一个出口，四角度单测锁定 |
| 结构推理让 OCR 页变慢、时间预算被击穿 | 索引超时/任务堆积 | 版面/表结构/印章全部计入同一 `OcrBudgetSeconds`；每页前置复查；耗尽即进 `UnreadablePages` 并注记 |
| 方向/展平失败导致整页失败 | 内容丢失 | 失败只注记并继续原光栅；不阻断 OCR |
| 基础档 150 DPI 对扫描小字不够 | 识别质量回退 | 整页位图按原生 DPI 抬高（上限 300）；增强档固定 300 |
| 区域级 section 改变分段边界 | 存量索引变化 | 流水线版本 + digest 强制重建；项目未发布，无需迁移 |
| 标题区域单独成块 | 碎片块暴涨、召回同质化 | 分块入口按 `Kind=Title` 过滤，只入标题栈；单测锁定“无纯标题块” |
| 页码误判导致内容缺失 | 少量信息丢失 | `PageNumberGuard` 形状守卫；只丢纯页码形状且长度 ≤16；其余降级 `Body` |
| 端口重命名波及视觉转录/附件加载 | 编译面扩大 | 保留批量 `RenderAsync` 便利方法；其余调用点一次性改名；测试替身收敛到一份 |
| 印章 Medium 懒加载首次延迟 | 首份带章文档变慢 | 只在检测到 `Seal` 区域（或无版面页）时加载；失败不阻断；诊断注记模型规格 |

---

## 十二、验收标准

1. **结构完整性**
   - 扫描合同夹具：标题（含层级）、双栏顺序、表格 Markdown/HTML、图注、图形内文字、印章均出现在结果中。
   - 数字 PDF 夹具：文本内容不减少；标题层级由区域级 section 表达；表格结果与现状一致或更好。
   - 区域级 section 进入 `KnowledgeChunker` 后：**不存在“只有标题”的块**，标题只作为 `PrefixText`/`Heading` 出现。
2. **坐标正确性**
   - `/Rotate 90/180/270` 页（文字层与扫描层各一组）的 `Top/Left` 均落在 `[0, PageWidth] × [0, PageHeight]`；阅读顺序与可视顺序一致。
   - 图片输入坐标与像素尺寸一致。
3. **成本约束**
   - 每页渲染次数 = 1（假渲染器计数断言）；OCR 页 OCR 次数 ≤ 1；文字层页 OCR 次数 = 0。
   - 版面关闭时不发生结构推理；方向关闭时不发生方向推理；无版面页的整页印章检测 ≤1 次/页。
   - 结构推理耗时计入 `OcrBudgetSeconds`（构造超时预算后断言剩余页被跳过而非继续推理）。
4. **一致性**
   - 修改 `OcrModelSize` / 任一新开关 / `Version`，缓存键与索引 digest 均变化；不修改则不变。
   - 附件与索引在同一档位下解析出的 limits 逐字段相同（`DefaultExtractionLimits.Resolve` 单点）。
5. **健壮性**
   - 模型缺失、单页推理异常、渲染失败、预算耗尽均降级为可读结果/注记，不抛业务异常。
6. **门禁**
   - `dotnet build` 0 error；全部测试工程绿；`MUDADMIN_LAYOUT_MODEL_SMOKE=1` 冒烟绿；`./tools/gate.ps1` 全绿。
7. **文档**
   - `docs/需求说明-05-AI.md` 的 PDF/OCR 能力描述同步到新流水线；`config.manifest.json` 新键说明完整。

---

## 十三、待确认事项（已全部裁定）

| 事项 | 裁定 |
| --- | --- |
| 是否保留 `IPdfLayoutAnalyzer` 兼容别名 | 不保留；项目未发布，直接重命名并更新全部调用点 |
| 是否复用 3.0 `Merge` | 不进入生产路径；统一 `TextSpan` 填充器，`Merge` 仅作冒烟对照 |
| 扫描页是否默认跑方向模型 | 是；文字层页跳过（文字层不需要 OCR） |
| 文字层页是否需要旋转矩阵（B3） | **不需要**；PdfPig 已把 letter 坐标与 `page.Width/Height` 归一为显示坐标（实测），删除跳过判断即可 |
| 逆映射实现位置 | 只在 `DocumentNormalizedPage.ToSource` 一处（内部用 `PaddleOcrDocumentRotation.ToSource`），禁止各处自写公式 |
| 展平是否默认开启 | 否；按部署开启 |
| OCR 默认模型 | Small；增强档可配 Medium |
| 印章模型 | Medium，懒加载；主模型为 Medium 时复用 |
| 印章整页检测 | 仅“该页无版面结构”时执行，每页 ≤1 次，计入时间预算 |
| 页码/页眉/页脚 | 页眉页脚一律丢弃；页码需过形状守卫，不满足则降级 `Body` |
| 结构推理预算 | 版面/表结构/印章全部计入 `OcrBudgetSeconds` |
| 标题区域 | 只入标题栈，不单独成块（分块入口按 `Kind` 过滤） |
| 模型包版本 | 按 nuget 可用最新取（TableClassification/DocumentUnwarping=1.0.1） |
| 公式 | 保留原文与 Kind，不承诺 LaTeX |
| PDF section 粒度 | 区域级 |
| 视觉模型兜底 | 保持现状，不扩展 |

---

## 附录 A：关键证据索引

| 证据 | 位置 |
| --- | --- |
| 版面只覆盖文字层页 | `DocumentTextExtractor.cs:767-773` |
| OCR 页跳过重排 | `DocumentTextExtractor.cs:786-789` |
| 图形区域被标记丢弃 | `DocumentTextExtractor.cs:935,962,998` |
| 整页 OCR 只回填文本与首坐标 | `DocumentTextExtractor.cs:1283-1322` |
| 图片仅整页 OCR | `DocumentTextExtractor.cs:1434-1447` |
| 版面内部 144 DPI 渲染 | `PdfLayoutAnalyzer.cs:39,83` |
| 旋转页整体跳过 | `PdfLayoutAnalyzer.cs:122`；`PdfTextLines.cs:36-41`（**复审实测：PdfPig 已归一到显示坐标，跳过是多余防御**） |
| 第三次打开 PDF 取页尺寸 | `DocumentTextExtractor.cs:1260-1277,1305`（`ReadPageSizes`） |
| `Order` 未进入契约 | `PdfLayoutAnalyzer.cs:145`；`IPdfLayoutAnalyzer.cs:40` |
| 标签压平 | `PdfLayoutAnalyzer.cs:224` |
| 印章追加到整页文本 | `PaddleOcrEngine.cs:171,189` |
| 模型固定 Small | `PaddleOcrEngine.cs:274` |
| 字符框契约 | `IDocumentTextExtractor.cs:143-156` |
| digest 缺抽取维度 | `AiKnowledgeIndexer.cs:548-593` |
| 缓存键缺版本/模型/开关 | `CachedDocumentTextExtractor.cs:71-76` |
| 附件 limits 来源 | `AiOptions.cs:749-761`；`DefaultExtractionLimits.cs` |
| 版面开关 | `AiOptions.cs:551`；`appsettings.Shared.json:112`；`config.manifest.json:24` |

## 附录 B：术语

- **页面结构**：区域列表（类型、顺序、几何）+ 表格网格 + 页内文本行，是分块与引用的共同事实源。
- **主脊**：由模型 `Order` 排序的区域序列；未排序区域按纵向锚点插入其中。
- **原生命令**：SimdPaddleOCR 3.0 的整页方向分类、版面 V4、Rectifier、表格分类/结构、UVDoc、印章检测/识别。
- **退化**：模型不可用或输出不可信时，保持文本不丢、顺序可预测，并以诊断记录原因。
