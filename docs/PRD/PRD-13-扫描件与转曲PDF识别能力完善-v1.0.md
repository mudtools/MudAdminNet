# PRD：扫描件与转曲 PDF 识别能力完善（v1.0）

| 项 | 内容 |
|---|---|
| 文档编号 | PRD-AI-OCR-2026 |
| 文档版本 | v1.0 |
| 状态 | 已评审 · 已实施（一次性重构，无过渡方案） |
| 作者 | 产品经理 / 系统架构师 |
| 日期 | 2026-12-07 |
| 适用代码 | `backend/framework/MudAdmin.Documents`、`backend/framework/MudAdmin.Ai`、`backend/framework/MudAdmin.Api.Contracts`、`backend/framework/MudAdmin.Application`、`backend/framework/MudAdmin.SharedKernel`、`backend/modules/MudAdmin.Modules.AiKnowledge`、`backend/modules/MudAdmin.Modules.DocumentLibrary`、`backend/tests/MudAdmin.UnitTests` |
| 上游输入 | `docs/需求说明-05-AI.md`（附件与远程文件）、`docs/需求说明-06-AI知识库.md`（索引）、`docs/PRD/PRD-AI文档工具能力完善-v1.0.md`（M2 逐页 OCR 基线）、`NetCoreKevin` 整页渲染方案对照审查（2026-12-06） |
| 文档定位 | 把"纯图片 / 转曲 PDF 读不出内容"从**单点缺陷**升级为**分级识别能力**：先补齐本地能力（零模型成本），再给交互式路径挂上视觉模型兜底，并统一降级语义与预算 |
| 不在本文 | 对话/会话/智能体/模型三层配置；知识库分块与检索算法；Office 文档生成；前端组件重构 |
| 兼容性前提 | **项目未发布**：不保留旧数据结构、旧端口签名、旧 OCR 语义；允许一次性重构契约、删除 `IsScanned`、修改所有调用方，不保留过渡分支 |

---

## 0. 结论摘要

### 0.1 问题定性

现状（`DocumentTextExtractor.FromPdfAsync`）对 PDF 只有两条取文本的通道：

1. **文字层**：`page.Text`；
2. **内嵌位图**：文字层为空的页，用 `page.GetImages()` + `TryGetPng` 拿到位图后交 PaddleOCR。

这条链路覆盖了"扫描件 = 每页一张整页位图"的常见形态，但在四类真实文件上会**整篇失明**，且失败文案会把责任推给用户（"请上传截图"）：

| 场景 | 现象 | 根因 |
|---|---|---|
| 文字转曲（设计稿、AI 导出、版式定稿） | 无文字层、无位图 | 两条通道都没有输入，未做页面渲染 |
| 黑白扫描件（JBIG2 / CCITT 编码） | 位图存在但解不出像素 | PdfPig 缺省过滤器提供者没有 JBIG2 实现，`TryGetPng` 失败 |
| 高压缩扫描件（JPEG2000） | 同上 | 缺 JPX 实现（本次由渲染兜底覆盖，不引原生依赖） |
| 位图拆条 / 表单 XObject / 图表 | 位图可取但版面语义丢失，表格字段读不出来 | OCR 只对单张位图生效，没有"整页"概念 |

对照 `NetCoreKevin` 的结论（见审查）是明确的：**它把"整页渲染图"当作最终事实来源，文字层只用来提供精确字符串**；代价是每份 PDF 都多一次视觉模型调用。本方案取其"页面图像兜底"的思路，但把它拆成**本地优先、模型可选**的两段，避免把成本平摊到所有文档。

### 0.2 关键决策

| 编号 | 决策 | 理由 |
|---|---|---|
| D1 | 识别改为**四级阶梯**：文字层 → 内嵌位图 OCR → **整页渲染 + 本地 OCR** → **整页渲染 + 视觉模型转录** | 前三级的边际成本几乎为零（本地 CPU），只有最后一档才花钱；按"最小充分手段"逐级升级，避免 NetCoreKevin"一律送模型"的成本结构。 |
| D2 | 渲染能力落在 `MudAdmin.Documents`（能力层），通过 `PdfPig.Rendering.Skia` 实现 | 版本与现有 `PdfPig 0.1.16` / `SkiaSharp 3.119.4` 同一线（`0.1.16.7`），本地包缓存已有，且与 PaddleOCR 已在用的 SkiaSharp 复用同一原生运行时。 |
| D3 | 补 **JBIG2 过滤器**（`PdfPig.Filters.Jbig2.PdfboxJbig2`，纯托管） | 黑白扫描件主流编码；不补则"位图存在却解不出"，渲染兜底又要多跑一次 Skia，白白多花 CPU。**不引入 JPX/OpenJpeg 原生依赖**：JPEG2000 扫描件占比低，且渲染兜底已能覆盖。 |
| D4 | 视觉模型兜底**只在对话附件路径**启用 | 附件装载点同时具备"模型描述符 + 视觉能力位 + 用户同意"三要素；文档只读工具不持模型上下文且有 30s/8k 字符护栏，知识库是批处理、成本不可控，故一律不接模型。 |
| D5 | 视觉兜底是**可选档**，由"部署开关 + 模型 `SupportsVision`"双重门控，默认开启 | 关闭开关或模型无视觉能力时，前三级仍独立生效；行为与降级路径必须可解释。 |
| D6 | 结果契约重构：删除 `IsScanned`，引入 `UnreadablePages`（无文字层且本地识别未产出的页码） | 现有 `IsScanned` 与 `OcrApplied` 语义重叠（PRD-AI 文档工具 F15 遗留）。`UnreadablePages` 是**可执行**信息：附件路径据此决定是否调视觉兜底，UI 据此给出精确提示。 |
| D7 | **部分可读 = 成功 + 注记**；**完全不可读 = 硬失败（文案可操作）** | 项目原则"降级必须可见"：不能静默丢页，也不能因为第 9 页是扫描图就拒绝整篇文档。硬失败保留是因为"零信息"时继续对话只会得到幻觉。 |
| D8 | 预算化：OCR **页数上限 + 时长预算**，逐页止损 | PaddleOCR 进程内串行（`SemaphoreSlim(1,1)`），一份 300 页扫描件会跑成分钟级；工具链路超时只有 30 秒。超出预算的页标记为不可读并写入注记，不做整篇失败。 |
| D9 | 不新增配置文件键 | 这些参数属于内部调优（同 `Ai:Rag` 算法参数口径），默认值写在 `AiOptions` 子类，需要偏离时用 `Ai__Attachment__*` / `Ai__Rag__*` 环境变量注入。`config.manifest.json` 不变。 |
| D10 | 前端零改动 | 注记走既有附件文本通道（`【附件 X（注记）】`），不新增流式帧、不新增 DTO 字段。 |
| D11 | 不做独立 OCR 工具、不做"PDF 内嵌图导出"、不做知识库视觉化 | 前者是 PRD-AI 文档工具已否决的重复建设；后两者成本/价值不成立。 |

### 0.3 分期与工作量

| 阶段 | 内容 | 预估 |
|---|---|---|
| M0 | 契约重构（`DocumentTextResult` / `DocumentExtractionLimits` / 新端口）+ 包与 DI 接线 | 1 人日 |
| M1 | 能力层：JBIG2 过滤器 + 整页渲染 + 抽取器四级阶梯 + 预算/止损 | 2–3 人日 |
| M2 | 模型层：页图视觉转录端口与实现 + 附件装载兜底 + 注记链路 | 2 人日 |
| M3 | 消费方对齐（知识库索引 / 文档工具读取 / 远程解析）+ 单元与门禁用例 | 1–2 人日 |

单人约 1 周；M1 可独立交付（无模型也能读到转曲 PDF）。

---

## 1. 现状与问题（代码事实）

| 位置 | 事实 | 影响 |
|---|---|---|
| `Documents/Extraction/DocumentTextExtractor.cs` L424–L488 | PDF 逐页取 `page.Text`，空页调内嵌位图 OCR；全篇为空返回 `Fail(..., scanned: true)` | 转曲/取不到位图的文件整篇失败 |
| 同文件 L490–L522 | `TryOcrPageAsync` 依赖 `image.TryGetPng` | JBIG2/JPX 位图解不出 → `attempted` 为 false → 静默判为"无文本" |
| `Directory.Packages.props` L35 | 只有 `PdfPig 0.1.16`，无渲染包、无过滤器包 | 无法渲染页面，`Jbig2DecodeFilter` 在缺省提供者下不可用 |
| `Ai/Chat/AiAttachmentContentLoader.cs` L66–L71 | 抽取失败即 `throw AiChatException` | 一份扫描件附件 = 整轮对话被拒 |
| `AiKnowledgeIndexer.cs` L64–L69 | `!Success \|\| Truncated \|\| IsScanned` → 索引失败 | 扫描件文档永远无法入库，只有错误没有补救手段 |
| `AiRemoteFileParser.cs` L124–L134 | 仅文本，媒体直接拒绝 | 扫描件远程解析同样落到"解析失败" |
| `DocumentAiReader.cs` L136–L141 | 抽取失败抛 `ServiceException` | 文档工具读扫描件必然失败 |
| `AiOptions.AiAttachmentOptions` L487–L512 | 有 `MaxPdfPages`，无 OCR 页数/时长/渲染分辨率 | 长扫描件既跑不完也不可控 |

**结论**：问题不在"OCR 有没有接"，而在**"没有页面图像这条兜底通道"**和**"失败即终止"**这两件事。

---

## 2. 目标与非目标

### 2.1 目标（可验收）

| 编号 | 目标 | 验收口径 |
|---|---|---|
| G1 | 文字转曲 PDF 可读 | 无文字层、无位图的 PDF 经渲染 + OCR 后输出正文文本 |
| G2 | 黑白扫描件（JBIG2/CCITT）可读 | 内嵌位图能被解码并 OCR，不依赖渲染兜底即可成功 |
| G3 | 混合型文档不漏页 | 同一 PDF 内文本页与扫描页各自走最优通道，`UnreadablePages` 精确到页 |
| G4 | 视觉兜底可用且可控 | 视觉模型 + 同意 + 开关齐备时，扫描页由模型逐页转录并与本地文本合并；缺任一条即降级且注记可见 |
| G5 | 不做"整篇否决" | 有任何可读页即成功；不可读页以页码列表呈现 |
| G6 | 长文档不拖垮请求 | OCR 严格受页数与时长预算约束，超预算即止损并注记 |
| G7 | 成本可控 | 无视觉模型的部署，新增能力**零模型成本**；视觉兜底仅在附件路径、仅对不可读页触发 |

### 2.2 非目标

- 不追求版面还原（表格结构、坐标、阅读顺序的语义重建）；OCR 结果按页顺序拼接即可。
- 不支持加密 PDF（继续走既有"解析失败"文案）。
- 不对独立图片附件增加视觉兜底（图片本身已直送模型，无需二次识别）。
- 不做异步重试队列（超预算即止损，用户可拆页/换附件重试）。

---

## 3. 方案总览

```
                            ┌──────────────────────────────┐
   PDF 字节 ───────────────►│ 1. 文字层  page.Text          │ 零成本
                            └──────────────┬───────────────┘
                                           │ 该页为空
                            ┌──────────────▼───────────────┐
                            │ 2. 内嵌位图 → PaddleOCR      │ 本地 CPU
                            │    （补 JBIG2 过滤器）        │
                            └──────────────┬───────────────┘
                                           │ 仍为空
                            ┌──────────────▼───────────────┐
                            │ 3. 整页渲染 PNG → PaddleOCR  │ 本地 CPU
                            │    （PdfPig.Rendering.Skia）  │
                            └──────────────┬───────────────┘
                                           │ 仍为空 → UnreadablePages
        ┌──────────────────────────────────┴─────────────────────────────┐
        │ 能力层产出 DocumentTextResult（Text/Sections/UnreadablePages/  │
        │ OcrApplied/Note/Error），与具体消费方无关                       │
        └──────────────────────────────────┬─────────────────────────────┘
                                           │
        ┌──────────────────────────────────▼─────────────────────────────┐
        │ 4. 视觉兜底（仅对话附件）：页图 → 会话模型逐页转录 → 文本合并   │
        │    门控：开关 && SupportsVision && 用户同意 && 页数预算         │
        └────────────────────────────────────────────────────────────────┘
```

分层归属：

| 层 | 组件 | 职责 |
|---|---|---|
| `Api.Contracts` | `DocumentTextResult`（含 `UnreadablePages`）、`DocumentExtractionLimits`、`IDocumentPageRenderer`、`DocumentPageImage` | 纯契约，零第三方包 |
| `MudAdmin.Documents` | `PdfParsingOptions`（统一过滤器提供者）、`PdfPageRenderer`、`DocumentTextExtractor` | 渲染 + 本地 OCR，四级阶梯的前三级 |
| `Application.Ai.Ports` | `AiAttachmentVisionContext`、`IPdfPageVisionTranscriber`、`AiResolvedAttachment.Note` | 端口与 DTO |
| `MudAdmin.Ai` | `PdfPageVisionTranscriber`、`AiAttachmentContentLoader` | 视觉兜底装配（复用 `IAiChatClientProvider`） |

`MudAdmin.Documents` 不依赖模型，`MudAdmin.Ai` 不依赖 Documents 适配器（只依赖 Contracts 端口），符合 `ArchTests` 分层门禁。

---

## 4. 详细设计

### 4.1 FR-1 四级识别阶梯（`DocumentTextExtractor.FromPdfAsync`）

页面状态机（逐页）：

1. `page.Text` 非空 → 采用文字层，**不触发 OCR**（保住精确字符串与引用回链）。
2. 为空 → 内嵌位图 OCR：`page.GetImages()` → `TryGetPng` → PaddleOCR（保留现状）。
3. 仍为空 → 记录为"待渲染页"，**第一遍遍历结束后**统一渲染 + OCR。
4. 仍为空 → 进入 `UnreadablePages`。

要点：

- **渲染用独立打开**：第一遍用带过滤器提供者的 `ParsingOptions`（文本 + 位图），第二遍用 `SkiaRenderingParsingOptions` + `AddSkiaPageFactory()` 打开同一份字节，避免 Skia 页面工厂影响文本解析结果。
- **只渲染待渲染页**：不为可读页付渲染成本；渲染输出 150 DPI PNG（`GetPageAsPng(page, dpi/72f, quality:100)`）。
- **单页失败不扩散**：渲染异常/OCR 异常按页吞掉并计入不可读，绝不中断整篇。
- **顺序保证**：页文本按 `page.Number` 回填到既有位置，`Sections` 仍按页升序，保证全文字符串与片段是"原文子串"关系不变。

### 4.2 FR-2 位图解码增强（JBIG2 / DCT / JPX）

**实施结论：不新增自写过滤器提供者**。`PdfPig.Rendering.Skia` 已随包提供 `SkiaRenderingFilterProvider`（`SkiaRenderingParsingOptions.Instance` 的默认值），其中同时注册了 `PdfboxJbig2DecodeFilter`（JBIG2）、`JpegLibraryDctDecodeFilter`（DCT 直出原始像素）与 `OpenJpegJpxDecodeFilter`（JPX，纯托管内嵌 OpenJpeg），三者均无原生依赖。因此只需把「同一份 `ParsingOptions`」作为唯一入口（`Extraction/PdfParsingOptions.cs` 单例暴露），不再维护自写 `BaseFilterProvider` 子类。

- 该 `ParsingOptions` 同时用于**文本遍**与**渲染遍**（`AddSkiaPageFactory()` 只加在渲染遍），保证两遍解码结论一致。
- 未引入 `PdfPig.Filters.Jpx.OpenJpeg` 原生包：JPX 已由托管滤镜覆盖，渲染兜底为第二重保险。
- `SkiaRenderingParsingOptions` 默认 `UseLenientParsing = true` + `SkipMissingFonts = true`，天然容忍缺字体/轻微结构损坏，与第 3 级渲染的"尽力而为"口径一致。
- 附带收益：DCT 滤镜把 JPEG 流解为原始像素后，`PdfPigImage.TryGetPng` 对 JPEG 扫描件恢复可用 —— 第 2 级（内嵌位图 OCR）成功率随之提升，很多文件不必走到渲染。

### 4.3 FR-3 视觉兜底（仅对话附件）

链路：`MafAiChatClient.PrepareAsync` → `AiAttachmentContentLoader.LoadAsync(..., AiAttachmentVisionContext, ct)`

```
抽取成功且有 UnreadablePages  ─┐
抽取失败且 UnreadablePages 非空 ┴► 视觉上下文可转录？
                                    ├ 否 → 保留原文本/原失败文案
                                    └ 是 → 渲染这些页（≤ VisionFallbackMaxPages）
                                           → IPdfPageVisionTranscriber 逐页转录
                                           → 命中：合并文本 + Note
                                           → 未命中：保留原文本/原失败文案
```

门控条件（全部满足才调用）：

1. `Ai:Attachment:VisionFallbackEnabled`（默认 true）；
2. 当前模型 `SupportsVision == true`（模型无视觉能力时**不报错**，因为用户没上传图片，属于能力降级而非参数错误）；
3. 附件同意书已确认（沿用既有 `RequireConsent` 校验，视觉外发不新增同意项，因为"附件内容发送给第三方模型"的同意语义已覆盖）；
4. 渲染页数 ≤ `VisionFallbackMaxPages`（默认 4，与主流视觉模型单请求图片数匹配）。

合并格式（对齐既有分节习惯）：

```
<本地文本>\n\n【页面图像识别】\n<模型逐页转录>
```

未与本地文本合并（整篇不可读）时，正文只放转录结果，并置 `Note = "该文件为扫描件，内容由页面图像识别"`。

实现约束：

- 复用 `IAiChatClientProvider.GetClient(model)`，**不新建连接配置**、不读 `sys_ai_model` 之外的来源。
- 仅取 `response.Text`，不落思考过程；异常（含 400 不支持视觉）一律返回 null 并记 Warning，不抛异常打断对话（`OperationCanceledException` 除外）。
- 内部调用不计配额、不写用量，与既有"改写/摘要/追问"口径一致（需在 `需求说明-05` 的用量口径中注明）。

### 4.4 FR-4 结果契约与降级语义

```csharp
public sealed record DocumentTextResult(string Text, bool Truncated, string? Error)
{
    public IReadOnlyList<DocumentSection> Sections { get; init; } = [];
    /// 无文字层且本地三级识别均未产出文本的页码（升序）
    public IReadOnlyList<int> UnreadablePages { get; init; } = [];
    public bool OcrApplied { get; init; }
    public string? Note { get; init; }
    public bool Success => Error is null;
}
```

- 删除 `IsScanned`（与 `OcrApplied` 语义重叠，且不能表达"部分不可读"）。
- `Error` 仅在**全篇无可读文本**时设置，文案改为可操作：说明已尝试内嵌图像与整页识别，建议开启视觉模型后重试或以图片方式上传。
- `Note` 用于"部分页不可读"与"超出预算未处理"两类提示，形如 `第 3、5 页未能识别文字，内容可能不完整`。

消费方对齐：

| 消费方 | 变更 |
|---|---|
| `AiAttachmentContentLoader` | 成功 + 不可读页 → 视觉兜底/注记；失败 + 不可读页 → 先试视觉兜底，仍无结果才抛错（文案沿用抽取器） |
| `AiKnowledgeIndexer` | 判据改为 `!Success \|\| Truncated`；存在不可读页时**照常索引可用内容**并记 Warning（不再伪失败） |
| `DocumentAiReader` | `hint` 追加不可读页提示（与 `Note` 并列）；`OcrApplied` 继续透出 |
| `AiRemoteFileParser` | 不接模型；仅受益于前三级能力与更精确的失败文案 |

### 4.5 FR-5 预算与止损

| 参数（`AiAttachmentOptions` / `AiRagOptions` / `AiDocumentToolOptions`） | 默认 | 作用 |
|---|---|---|
| `Attachment.PdfRenderDpi` | 150 | 渲染分辨率（A4 约 1240×1754，OCR 与模型都够用） |
| `Attachment.PdfOcrMaxPages` | 30 | 单文件 OCR 尝试页数上限（位图 + 渲染合计） |
| `Attachment.PdfOcrBudgetSeconds` | 20 | 单文件 OCR 时长预算（`Stopwatch` 计时，逐页检查） |
| `Attachment.VisionFallbackEnabled` | true | 视觉兜底总开关 |
| `Attachment.VisionFallbackMaxPages` | 4 | 单文件送模型的页数上限 |
| `Rag.PdfOcrMaxPages` / `PdfOcrBudgetSeconds` | 50 / 60 | 批处理索引允许更长的预算，但仍有上限 |
| `DocumentTools.PdfOcrMaxPages` / `PdfOcrBudgetSeconds` | 10 / 10 | 工具链路受 30s 硬超时约束，预算必须更紧 |
| `RemoteFile.PdfOcrMaxPages` / `PdfOcrBudgetSeconds` | 10 / 10 | 远程文件解析与工具链路同口径（不接模型，但同样要受控） |

止损规则：预算耗尽后剩余页直接进入 `UnreadablePages`，`Note` 中写明"剩余 N 页超出识别预算未处理"，**不抛超时异常**。

### 4.6 FR-6 缓存一致性

`CachedDocumentTextExtractor` 的键必须纳入新增上限（`MaxOcrPages`/`OcrBudgetSeconds`/`RenderDpi`），否则不同预算下的结果会互相污染。失败结果仍只缓存 1 分钟。

### 4.7 FR-7 依赖与部署

| 包 | 版本 | 说明 |
|---|---|---|
| `PdfPig.Rendering.Skia` | 0.1.16.7 | 与 `PdfPig 0.1.16`、`SkiaSharp 3.119.4` 同线 |
| `PdfPig.Filters.Jbig2.PdfboxJbig2` | 0.1.16.2 | 纯托管 JBIG2 |
| `SkiaSharp.NativeAssets.Linux` | 3.119.4 | **当前只引 Win32**：Linux 容器下 PaddleOCR 解码本就会失败，本次一并补齐 |

---

## 5. 风险与处置

| 风险 | 影响 | 处置 |
|---|---|---|
| Skia 渲染字体缺失（容器无字体） | 文本页渲染出豆腐块 | 扫描件本身无文字字形，可接受；文档注明"容器需装基础字体"作为运维提示 |
| 渲染 CPU/内存峰值 | 大页 PDF 单页 PNG 可达数 MB | 页数预算 + 页数上限 + 逐页释放（`using`） |
| 视觉兜底把印章/证件/签名外发 | 合规 | 沿用 `RequireConsent`；注记显式声明"由页面图像识别"，用户可感知 |
| PaddleOCR 串行成为瓶颈 | 多会话排队 | 预算止损保证单请求有界；后续如需吞吐再考虑迁 `JobWorker`（不在本次范围） |
| JBIG2 解码异常 | 单页 OCR 失败 | 与渲染兜底互补，最终仍会落到 `UnreadablePages` |

---

## 6. 测试与验收

### 6.1 新增/调整用例

| 用例 | 断言 |
|---|---|
| 渲染器：仅图形页 PDF | 产出 PNG（魔数 `89 50 4E 47`），MIME 为 `image/png` |
| 渲染器：非法字节 | 返回空集合，不抛异常 |
| 抽取器：无文字无位图 PDF | `Success == false`、`UnreadablePages == [1]`、文案包含"扫描件" |
| 抽取器：混合页（有文字 + 空页） | `Success == true`、`UnreadablePages == [2]`、`Note` 含页码 |
| 抽取器：OCR 预算为 0 页 | 不触发 OCR，直接进入不可读，且不抛异常 |
| 附件装载：不可读 + 视觉可用 | 返回文本附件、`Note` 非空、`UnreadablePages` 不再抛错 |
| 附件装载：不可读 + 视觉不可用 | 抛 `AiChatException`，文案来自抽取器 |
| 附件装载：部分可读 + 视觉可用 | 文本含 `【页面图像识别】` 分节 |
| 知识库索引：部分不可读 | 索引成功（不再伪失败） |

### 6.2 门禁

`dotnet build MudAdmin.slnx`、`ArchTests`、`ContractTests`（无新端点，预期不变）、`UnitTests`、`Modules.Demo.Tests`、`Modules.DocumentLibrary.Tests`、`Modules.AiKnowledge.Tests`、`Modules.Workflow.Tests`、离线 `IntegrationTests` 全绿。

---

## 7. 实施清单

| 文件 | 变更 |
|---|---|
| `backend/Directory.Packages.props` | 新增 3 个包版本 |
| `framework/MudAdmin.Documents/MudAdmin.Documents.csproj` | 引用渲染包与 JBIG2 过滤器包 |
| `framework/MudAdmin.Api.Contracts/Documents/IDocumentTextExtractor.cs` | 结果契约重构、上限扩展 |
| `framework/MudAdmin.Api.Contracts/Documents/IDocumentPageRenderer.cs` | 新增渲染端口与 `DocumentPageImage` |
| `framework/MudAdmin.Documents/Extraction/PdfParsingOptions.cs` | 新增统一 `ParsingOptions` 入口（Skia 过滤器提供者：JBIG2/DCT/JPX） |
| `framework/MudAdmin.Documents/Extraction/PdfPageRenderer.cs` | 新增整页渲染实现 |
| `framework/MudAdmin.Documents/Extraction/DocumentTextExtractor.cs` | 四级阶梯、预算、注记 |
| `framework/MudAdmin.Documents/Extraction/CachedDocumentTextExtractor.cs` | 缓存键纳入新上限 |
| `framework/MudAdmin.Documents/Extraction/PaddleOcrEngine.cs` | 暴露 `IsAvailable`，不可用时跳过尝试 |
| `framework/MudAdmin.Application/Ai/Ports/IAiAttachmentContentLoader.cs` | 视觉上下文与注记字段 |
| `framework/MudAdmin.Application/Ai/Ports/IPdfPageVisionTranscriber.cs` | 新增转录端口 |
| `framework/MudAdmin.Ai/Chat/PdfPageVisionTranscriber.cs` | 模型调用实现 |
| `framework/MudAdmin.Ai/Chat/AiAttachmentContentLoader.cs` | 视觉兜底与注记 |
| `framework/MudAdmin.Ai/Chat/MafAiChatClient.cs` | 传视觉上下文、注记前缀 |
| `framework/MudAdmin.Ai/AiServiceCollectionExtensions.cs` | 注册转录器 |
| `framework/MudAdmin.Ai/Tools/AiRemoteFileParser.cs`、`AiDocumentToolService.cs` | 预算参数从配置子节透传 |
| `framework/MudAdmin.SharedKernel/Options/AiOptions.cs` | 新增 OCR/渲染/视觉参数 |
| `modules/MudAdmin.Modules.AiKnowledge/Application/AiKnowledgeIndexer.cs` | 索引判据与告警 |
| `framework/MudAdmin.Api.Contracts/Documents/IAiDocumentReader.cs` | `AiDocumentReadLimits` 新增 `MaxOcrPages` / `OcrBudgetSeconds` |
| `modules/MudAdmin.Modules.DocumentLibrary/ReadModels/DocumentAiReader.cs` | hint 追加不可读页 |
| `tests/MudAdmin.UnitTests/*` | 新增渲染器/阶梯/兜底用例，调整既有扫描件用例 |

---

## 8. 实施记录（v1.0 交付实证）

### 8.1 与设计稿的偏差

| 设计稿 | 实际实现 | 原因 |
|---|---|---|
| §4.2 自写 `PdfImageFilterProvider : BaseFilterProvider` | 不新增该类型；改为 `Extraction/PdfParsingOptions.cs` 暴露 `SkiaRenderingParsingOptions.Instance` | 反编译确认 `SkiaRenderingFilterProvider` 已同时注册 JBIG2 / DCT / JPX 三个滤镜且全为纯托管实现，"自写提供者"只是重复一遍同样的装配，反而多一处需要跟随上游升级的代码 |
| §4.7 引入 `SkiaSharp.NativeAssets.Linux` | 保留（与渲染包同时引入） | 与设计一致，无需偏差说明 |
| 未列于 §7 的 `AiDocumentReadLimits` / `AiRemoteFileOptions` 预算字段 | 两者都新增 `MaxOcrPages` / `OcrBudgetSeconds`，并分别由 `AiDocumentToolOptions` / `AiRemoteFileOptions` 透传 | 只给附件路径加预算会让"文档工具/远程解析"在长扫描件上无界（工具链路本身有 30s 硬超时），契约拆分后必须补齐，否则上限只能写死 |

其余设计（四级阶梯、`UnreadablePages` 语义、删除 `IsScanned`、视觉兜底门控与合并格式、缓存键纳新上限、不接模型的消费方一律降级为"成功 + 注记"）**与设计稿一致**。

### 8.2 关键实现位置

| 能力 | 位置 |
|---|---|
| 统一 `ParsingOptions`（JBIG2/DCT/JPX，宽容解析） | `framework/MudAdmin.Documents/Extraction/PdfParsingOptions.cs` |
| 整页渲染（Skia，逐页 `using` 释放，失败返回空集合） | `framework/MudAdmin.Documents/Extraction/PdfPageRenderer.cs` |
| 四级阶梯 + `OcrBudget`（页数 + `Stopwatch` 双约束） | `framework/MudAdmin.Documents/Extraction/DocumentTextExtractor.cs` |
| 视觉转录（逐页 `DataContent`，失败返 null 不打断对话） | `framework/MudAdmin.Ai/Chat/PdfPageVisionTranscriber.cs` |
| 兜底装配与注记合并（`【页面图像识别】`） | `framework/MudAdmin.Ai/Chat/AiAttachmentContentLoader.cs` |
| 知识库"部分不可读照常索引 + 告警" | `modules/MudAdmin.Modules.AiKnowledge/Application/AiKnowledgeIndexer.cs` |

注记文案（对用户可见，均落在既有附件文本通道，前端零改动）：

- 部分页由模型转录：`部分页面内容由页面图像识别`；
- 整篇由模型转录：`该文件为扫描件，内容由页面图像识别`；
- 仍有未覆盖页：追加 `第 3、5 页仍未能识别` / `第 3、5 页未能识别文字，内容可能不完整`；
- 本地预算耗尽：`第 3、5 页未能识别文字（其中 2 页超出识别预算未处理），内容可能不完整`；
- 全篇无任何结果：`该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲）：已尝试内嵌图像识别与整页识别。可改用支持视觉的模型重试，或把页面截图后以图片方式上传`。

### 8.3 验收结果（2026-12-07，双目标框架 net10.0 / net11.0）

| 门禁 | 结果 |
|---|---|
| `dotnet build MudAdmin.slnx` | 0 error |
| `MudAdmin.ArchTests` | 92 通过 / 0 失败（含 SeedData、ConfigManifest、分层门禁） |
| `MudAdmin.ContractTests` | 140 通过 / 0 失败（无端点变更，schema 与黄金报文未动） |
| `MudAdmin.UnitTests` | 1615 通过 / 2 跳过（`OcrSmokeTests`、`OnnxRerankClientTests` 需本机模型或图片，沿用既有 Skip 约定） |
| `MudAdmin.Modules.DocumentLibrary.Tests` | 127 通过 / 0 失败 |
| `MudAdmin.Modules.AiKnowledge.Tests` | 314 通过 / 2 跳过 |
| `MudAdmin.Modules.Demo.Tests` | 27 通过 / 0 失败 |
| `MudAdmin.Modules.Workflow.Tests` | 975 通过 / 0 失败 |
| `MudAdmin.IntegrationTests`（离线子集） | 309 通过 / 0 失败 |

§6.1 的用例全部落地，另有补充：`混合型PDF应保留可读页并标记不可读页`、`OCR预算为0时不应触发整页渲染`、`多页请求应按页号升序返回`、`越界页号应跳过`、`空页号集合不应打开文档`、`部分页不可读仍有可读内容时应照常建索引`。

