# PRD-29 Documents.Extraction 缺陷修复与功能完善方案 v1.0

| 项目 | 内容 |
| --- | --- |
| 文档编号 | PRD-29（承接 PRD-28，聚焦功能/安全正确性，非结构治理） |
| 文档版本 | v1.3（P0/P1/P2 与 D2 均已实施，backend gate Fast 全绿） |
| 编写日期 | 2026-12-19 |
| 编写视角 | 高级程序员 + 系统架构师（附产品/测试复核） |
| 审查对象 | `backend/framework/MudAdmin.Documents/Extraction`（文档文本抽取子系统：txt/md/csv/word/excel/ppt/pdf/图片 OCR） |
| 上游依据 | `docs/PRD/PRD-28-MudAdmin.Documents架构审查与治理方案-v1.0.md`（结构治理已落地）+ 本次对抽取链路的功能/安全/逻辑通读与实证 |
| 涉及规模 | Extraction 目录 60 个 `.cs`，约 6500 行；修复全部落在适配器内部（`internal`/`private`） |
| 产出性质 | **方案 + 实施记录**：全部批次已落地并补测，类型预算按实测回填，交付门禁全绿 |
| 对外契约影响 | 无 HTTP/OpenAPI、无 `Api.Contracts` 端口签名、无配置键、无 DB Schema、无权限/菜单/i18n 变更；仅需将 `DocumentExtractionPipeline.Version` 常量递增一次（§5） |

## 变更记录

| 版本 | 日期 | 修订人 | 说明 |
| --- | --- | --- | --- |
| v1.0 | 2026-12-19 | 高级程序员 / 系统架构师（AI 辅助） | 首版：抽取链路功能缺陷 / 逻辑漏洞 / 安全漏洞 / 测试盲区四维盘点 + P0/P1/P2 分级修复方案；两条核心缺陷附可复现实证；给出统一语义版本提升、测试矩阵、风险回滚与验收清单 |
| v1.1 | 2026-12-19 | 高级程序员 / 系统架构师（AI 辅助） | 逐条代码级复核后的修订：确认全部问题属实；修正 P0 根因表述（循环短路而非显式拒绝）与 BUG-2 游标推进值；补齐 `Decode(SKCodec,...)` 回退守卫、PPT 截断提示、乱码诊断时机、单飞实施决策；新增预算影响与测试补强（见 §0.1） |
| v1.2 | 2026-12-19 | 高级程序员 / 系统架构师（AI 辅助） | P0/P1 实施中修正：实测 SkiaSharp 3.119 编码链不支持缩放解码（`GetPixels` 非原尺寸返回 `InvalidScale`，增量解码同），故 SEC-1 收口为“超上限直接放弃、绝不分配全图”，而非等比缩小；同步修正 BUG-2 游标推进表述与验收用例口径 |
| v1.3 | 2026-12-19 | 高级程序员 / 系统架构师（AI 辅助） | P2/D2 实施完成：Word 段落—表格原位顺序、PPT 页数口径与去 O(n²)、乱码页 OCR 空产出保留原文、缓存并发单飞、异常文案映射（不透传 `ex.Message`）、`DocumentExtractionPipeline.Version` 3→4；结构预算按实测回填（PdfOutcomeMerger 93 / BitmapOps 121 / CrossPageSectionMerger 192 / CachedDocumentTextExtractor 115）；backend gate Fast 全绿 |

---

## §0.0 四视角复核结论

**总判定：PRD-28 解决的是"结构是否健康"，本方案解决的是"行为是否正确、是否安全、测试是否兜底"。经通读 + 实证，确认 1 个 P0 级功能缺陷、2 个 P1 级（安全 1 + 逻辑 1）、5 个 P2 级完善项，以及 3 个与缺陷对应的测试盲区。所有修复均在适配器内部完成，不触碰前端/契约夹具。**

| 视角 | 结论 |
| --- | --- |
| 产品经理 | ① **用户可感知缺陷真实存在且高频：** 文档读取工具默认 `MaxPdfPages=30`、对话附件默认 200、知识库索引默认 300，任何超过阈值的 PDF 当前**整篇失败**（实证见 §1.3），用户看到"未包含可提取文本"的错误文案，属"明明有字却说没字"的严重体验问题。② **修复不改变产品承诺：** 页数上限本意是"只解析前 N 页并提示"，而非"超过即拒绝"，本方案使其回归设计意图。③ **无新增交互/文案体系：** 仅补一句"页数超出上限，仅解析前 N 页"的可操作提示。④ **优先级正确：** P0 必须先修，其余可在同窗口推进。 |
| 系统架构师 | ① **逻辑链条基本完整：** 门面→分派→格式抽取→页级流水线→单页处理→区域装配→结果归并→跨页合并的链路清晰、降级优先级固定、预算与取消传播正确。② **缺陷集中在"末端归并与共享工具"两处：** `PdfOutcomeMerger` 变量语义复用、`CrossPageSectionMerger` 页码游标、`BitmapOps.Decode` 缺失像素守卫——均属局部可修正，无需改架构。③ **契约与版本能力可复用：** `DocumentExtractionPipeline.Version` 已同时进入缓存键（`CachedDocumentTextExtractor.BuildKey`）与索引摘要（`AIKnowledge/IndexDigest.cs:47`），修复改变抽取结果时递增一次即可让缓存与索引安全失效、自动重抽取。④ **分层无冲突：** 修复全在 `MudAdmin.Documents` 内部，`InfrastructureBoundaryTests` 白名单（Documents 仅 SharedKernel+Api.Contracts）不受影响。 |
| 高级程序员 | ① **P0 根因是单一变量双重语义：** `var truncated = pipelineRun.PageCountTruncated` 既表达"页数截断标记"又复用为"字符截断止损"，初始为 true 时 `break` 跳过全部页。拆分两个布尔即可根治，零结构改动。② **P1 表格续接是页码游标错误：** `FindNextPageIndex` 恒以起始页为基准，合并后不推进游标，>2 页即断。③ **P1 安全缺口可一处收口：** 把像素守卫下沉到 `BitmapOps.Decode(ReadOnlySpan)` 即覆盖版面/归一化/描述/印章全部调用点，复用既有 `OcrImageSize.IsWithinLimit/Fit`；SkiaSharp 不支持缩放解码，故实现为“超限直接放弃、不分配全图”。④ **可测性：** 为 `OcrImageSize.Fit/IsWithinLimit`/`BitmapOps.Decode` 增加**可选 `maxPixels` 参数（默认不变）**，测试用小阈值验证放行/拒绝边界，避免构造真实 40MP 大图；这是方法重载而非新增抽象，符合"不为测试新增抽象/程序集"。 |
| 测试 | ① **现有覆盖扎实：** `Documents/Extraction` 测试目录 30 文件、约 4300 行、两百余用例，正反路径齐全。② **三处盲区恰对应三个缺陷：** `PdfOutcomeMergerTests` 全部构造 `PageCountTruncated=false`（无页数截断场景）；跨页表格用例仅两页（`PdfParsingEnhancementTests:183`，无三页）；`BitmapOps` 无直测、像素守卫仅在 `PaddleOcrEngineTests` 覆盖 OCR 路径。③ **缺环境跳过规范：** 新增推理相关用例须沿用 `Skip.If(...)`（`OcrSmokeTests`/`PdfLayoutTests` 范式），禁止 `if (!ready) return;` 假绿。④ **回归基线：** 每批以"既有 Documents 单测双 TFM 全绿 + ArchTests 全绿 + 新增用例全绿"为门禁。 |

---

## §0.1 复核修订（v1.1）

本节记录 2026-12-19 对 v1.0 的逐条代码级复核：按 v1.0 列出的「文件:行」逐项读取源码、核对调用链与测试现状，并跑基线门禁（`tests/MudAdmin.ArchTests` 全绿）。复核确认 v1.0 的问题清单**全部属实**，同时修正了三处不够精确的修复表述、补齐了测试与结构预算影响。以下结论已落实到 §6 与 §7 的对应修订。

### 0.1.1 缺陷核实结论

| 条目 | 结论 | 复核补充 |
| --- | --- | --- |
| BUG-1（P0） | 属实，且比 v1.0 描述更精确 | 失败根因是 `var truncated = pipelineRun.PageCountTruncated` 初始为 true → 循环首轮 `break` → `sections` 为空 → `DocumentResultBuilder` 判定“未包含可提取文本”。即“整篇失败”是循环短路的结果而非显式拒绝；字符截断路径同时没有任何用户提示。 |
| SEC-1（P1） | 属实 | `BitmapOps.Decode(SKCodec,width,height)` 的回退守卫必须共用同一 `maxPixels`。v1.2 实测进一步确认：SkiaSharp 3.119 编码链**不支持缩放解码**——`codec.GetPixels` 对非原尺寸返回 `InvalidScale`，`StartIncrementalDecode` 同样 `InvalidScale`，`SKBitmap.Decode(bytes, info)` 返回 null。因此“Fit 后交给 codec 缩小解码”在本运行时不可得，收口方式改为**超限直接返回 null**（不分配全图），`Fit` 仅保留给纯计算调用方。 |
| BUG-2（P1） | 属实 | 游标需随合并推进；实现上 `FindNextPageIndex` 内部本身执行 `candidatePage == page + 1`，因此游标应推进为 `cursorPage = next.Page`（下一次找该页的下一页）；若写 `next.Page + 1` 会跳过一页。 |
| IMP-1 | 属实 | NPOI `XWPFDocument.Paragraphs` 不含表格单元格段落，改走 `BodyElements` 不会造成表内文字重复抽取；表格需“前后各 Flush 一次”才能独立成段。 |
| IMP-2 | 属实 | 除 v1.0 两点外，PPT 截断路径只置 `Truncated`、从不设置 `Note`，与 P0 同类的“静默截断”缺口；本次一并补提示。 |
| IMP-3 | 属实 | 另发现诊断自相矛盾：`garbled-cleared` 在 OCR 执行前登记，OCR 空产出/超时会同时出现“已改用图像识别”与“保留原文字层”。本次把登记时机后移到 OCR 成功之后。 |
| IMP-4 | 属实（性能项） | v1.1 决定**实施**（不再标注可选）：并发同键重复 OCR 在扫描件场景成本高，实现面小（`Lazy<Task>` + `TryRemove`）。语义代价：共享首位调用方的 `CancellationToken`，调用方取消会一起失败，已在代码注释标明。 |
| IMP-5 | 属实 | 既有用例断言旧文案 `文件解析失败：zip 已损坏`，需随新映射更新。 |

### 0.1.2 高级程序员视角（真实性 / 可行性 / 必要性 / 重复 / 冗余 / 最优）

- **真实性**：8 个问题项全部有代码位置与可达路径，非推测；三处测试盲区逐一核对存在。
- **可行性**：全部改动落在 `internal`/`private`，复用既有 `OcrImageSize`/`PdfOcrLadder`/`PdfPageTally`，无需新包、新抽象、新配置键。
- **必要性**：BUG-1 是“有字判无字”的高频主路径缺陷；SEC-1 是可被小体积文件触发的进程级风险；BUG-2 影响长表格检索召回；其余为一致性与可观测性缺口。没有“可做可不做”的伪需求。
- **重复 / 冗余**：不存在与既有能力重复的实现——版本双出口、像素守卫、跨页合并、缓存键均已存在，本次只做修复与收口，不新增平行链路。
- **最优性**：在“不为测试新增抽象”约束下，可选参数（D4）是最小可测性方案；单飞用既有 `ConcurrentDictionary` 而非引入新库；异常文案用类型优先 + 关键字兜底而非穷举异常类型。
- **实施期修正（v1.2）**：SkiaSharp 缩放解码实测不可得（证据见 §0.1.1 SEC-1），若强行“全图分配后 Canvas 缩放”会重现解压炸弹；故守卫语义收敛为“超上限拒绝该页”，既满足安全目标又不引入新依赖/新类型。
- **明确否决的过度设计方案**：① 不为截断新增枚举/记录字段（复用 `Note` + `Truncated`）；② 不把 `MaxPixels` 提为配置键（40MP 对 A4 600DPI 足够，新增键需走 `config.manifest.json` 双向校验，收益不抵成本）；③ 不为单飞引入 `SemaphoreSlim` 字典或第三方缓存库；④ 不手搓分块解码/自写 PNG 解码来换取“超限仍可读”——SkiaSharp 未提供采样解码 API，自造解码链的风险与体量远超收益，且当前常量语义本就是“允许解码的最大像素数”。

### 0.1.3 系统架构师视角（架构合理性 / 逻辑链 / 过渡设计 / 冲突）

- **架构合理**：修复全部位于 PRD-28 已治理的拆分件内（归并器 / 跨页合并 / 解码工具 / 页处理器 / 缓存装饰器），不改变分层与依赖方向；`InfrastructureBoundaryTests` 白名单不受影响（仍仅 SharedKernel + Api.Contracts）。
- **逻辑链完整**：每项修复都补齐“判定信号 → 结果标记 → 用户提示 → 诊断/日志”的闭环，避免只改一半（典型如 PPT 只置标记不给提示）。
- **无过度设计**：见 0.1.2 否决项；单飞仅性能优化，允许回退。
- **与现有架构冲突检查**：唯一外部影响是 `DocumentExtractionPipeline.Version` 递增（D2，双出口语义见 §5）；`CachedDocumentTextExtractor` 单飞与容量统计共存时，多等待方重复 `Store` 走同键替换差值路径，`_size` 统计收敛，不产生泄漏。
- **结构预算影响**：`GodClassArchitectureTests.DocumentsTypeBudgets` 按实测登记，修复会让部分类型超出当前预算。按 PRD-28 先例，本方案同步上调受影响预算并逐项列明于 §9，禁止通过删注释/压缩格式规避预算。

### 0.1.4 测试视角（测试方案是否充分）

- 原测试矩阵方向正确，v1.1 补齐到可执行粒度：每项缺陷至少 1 条针对新行为的用例 + 对应既有用例零 diff 断言；P0 增加端到端 3 页 PDF 用例，P1 增加 BitmapOps 直测与三/四页表格用例，P2 各项分别新增用例（见 §7）。
- 新增用例全部为纯逻辑/纯构造，不依赖 onnx 模型，不需要 `Skip.If(...)`；既有真实推理冒烟继续沿用跳过规范。
- 测试工程新增文件不受 `G-GOD-8` 登记约束（该门禁只扫描适配器源码）；适配器内部因修复微调的类型行数，预算同步更新即可。

### 0.1.5 决策增补

见 §0.2 中 D10~D13。

---

## §0 结论与决策记录

### 0.1 总体结论

`Extraction` 子系统经 PRD-28 结构治理后，协作链与降级设计**成熟可维护**。本次通读确认的问题**不是架构问题，而是行为正确性与安全边界问题**，且高度收敛：

1. **【P0】页数超上限即整篇失败**：`PdfOutcomeMerger.Merge` 把"页数截断"误当"字符截断止损"，`PageCountTruncated=true` 时立即 `break`，丢弃全部已处理页，最终判定"未包含可提取文本"。（实证：三页文档、上限 2 页、outcomes 含 2 页正文 → 返回失败。）
2. **【P1】图片路径解压炸弹**：像素守卫 `OcrImageSize.MaxPixels=40MP` 仅在 OCR 引擎生效；图片直传经 `ImageFormatExtractor → PageNormalizer/DocumentLayoutAnalyzer/PdfSealRecognizer` 走 `BitmapOps.Decode` 全图解码，无上限，恶意超大像素 PNG 可致 OOM。
3. **【P1】多页（>2）表格续接断裂**：`CrossPageSectionMerger.FindNextPageIndex` 恒以起始页为基准找 `page+1`，合并第 2 页后游标不推进，第 3 页起无法续接。（实证：三页同表头 → 仅合并前两页。）
4. **【P2】一致性/健壮性打磨**：Word 表格统一追加文末丢失原位顺序、PPT 页数口径按正文页计、乱码页 OCR 无产出时丢原文、解析异常文案透传内部消息、缓存无并发单飞。

### 0.2 决策记录（D）

| 编号 | 决策 | 理由 / 约束 |
| --- | --- | --- |
| D1 | **契约冻结**：`MudAdmin.Api.Contracts.Documents` 端口签名（`IDocumentTextExtractor`/`IDocumentOcrEngine`/`IDocumentPageRenderer` 等）一字不改；修复限于 `MudAdmin.Documents` 内部 `internal`/`private` | 端口被 DocumentLibrary / Ai / AIKnowledge / AiKnowledgeController 广泛注入，爆炸半径大。 |
| D2 | **语义版本统一递增一次**：所有改变"抽取结果"的修复（P0/BUG-1、P1/SEC-1、P1/BUG-2、P2/IMP-1~3）在发布前统一把 `DocumentExtractionPipeline.Version` 由 3 递增至 4 | 该常量已进缓存键与索引摘要；递增一次即可让旧缓存/旧分段安全失效，避免多次全量重索引；未发布窗口一次到位（沿用项目"未发布允许一步到位"决策）。 |
| D3 | **下沉守卫而非逐点补丁**：像素守卫统一在 `BitmapOps.Decode(ReadOnlySpan<byte>)` 收口，复用 `OcrImageSize.IsWithinLimit`；不逐个调用点加判断 | 版面/归一化/描述/印章四处共用该入口，下沉一处即全覆盖；SkiaSharp 不支持缩放解码，超限直接放弃是唯一不分配全图的安全解。 |
| D4 | **可测性留缝不增抽象**：为 `OcrImageSize.Fit/IsWithinLimit`、`BitmapOps.Decode` 增加**可选 `maxPixels` 参数（默认 `OcrImageSize.MaxPixels`）**，测试传小阈值验证放行/拒绝边界 | 避免测试构造真实 40MP 图；属同方法可选参数，不是新增抽象/程序集（尊重“不为测试新增抽象”约束）。 |
| D5 | **止血与提示并重**：P0 修复不仅让前 N 页正常产出，还在 `result.Note` 追加"页数超出上限，仅解析前 N 页"可操作提示 | 用户需知道结果被截断，否则会误以为文档只有 N 页（"静默截断"不可接受）。 |
| D6 | **仅以回归证明等价**：每批以既有 Documents 单测（双 TFM）+ ArchTests + 新增用例三重绿为验收；不靠人工目测 | 与 PRD-28 D7 一致，行为等价必须有可执行判据。 |
| D7 | **缺环境显式跳过**：涉及推理/模型加载的新增用例必须 `Skip.If(...)`；纯逻辑/纯函数用例必须实跑 | 遵循 `backend/AGENTS.md` 与 PRD-28 §7 约定。 |
| D8 | **不新增第三方包**：全部修复在现有依赖（SkiaSharp / PdfPig / NPOI / Sdcb）内完成 | 维持 `InfrastructureBoundaryTests` 白名单。 |
| D9 | **三批独立提交/独立 PR**：P0 / P1 / P2 各自 `./tools/gate.ps1`（Fast）绿后进入下一批 | 小步、可回滚、可审计。 |
| D10 | **P0 零增行改写**：`truncated` 只承载“字符截断止损”，页数标记在最终结果表达式直接引用 `pipelineRun.PageCountTruncated`，不新增局部变量 | 保持 `PdfOutcomeMerger` 类型预算 92 不被推高，避免无谓的预算上调。 |
| D11 | **乱码清理登记后移**：`garbled-cleared` 仅在 OCR 成功产出后登记；空产出/超时/预算跳过统一走 `garbled-kept-original` | 消除“已改用图像识别却又保留原文字层”的自相矛盾诊断。 |
| D12 | **单飞按最小实现落地**：`ConcurrentDictionary<string, Lazy<Task<DocumentTextResult>>>` + `finally TryRemove`，接受“共享首位调用方 `CancellationToken`”语义并写注释 | 性能项但实现小、可测；类型预算按实测上调。 |
| D13 | **截断提示复用 `PdfOcrLadder.BuildNote`**：新增可选入参输出页数/字符截断提示；PPT 截断同样补 `Note` | 避免第二套文案拼接，保证跨格式提示口径一致。 |

---

## §1 背景与复核证据

### 1.1 子系统定位

`Extraction` 是 `MudAdmin.Documents` 适配器的核心能力：把各类文档字节流抽取为纯文本 + 结构化片段，供三条业务路径共用——对话附件（`Ai.AiAttachmentContentLoader`）、AI 文档读取工具/远程文件（`DocumentLibrary.DocumentAiReader`、`Ai.AiRemoteFileParser`）、知识库索引（`AIKnowledge.IndexDocumentPreparer`）。抽取结果被缓存（`CachedDocumentTextExtractor`）并参与索引摘要（`IndexDigest.PipelineVersion`）。

### 1.2 修复相关文件与职责

| 文件 | 职责 | 本方案关注 |
| --- | --- | --- |
| `Extraction/Formats/PdfOutcomeMerger.cs` | 页级结果有序归并、字符截断、可读页统计、跨页合并、诊断 | ★★★ P0 变量语义 |
| `Extraction/CrossPageSectionMerger.cs` | 相邻页表格/段落续接 | ★★★ 页码游标 |
| `Extraction/Layout/BitmapOps.cs` | 解码/转不透明/旋转/裁剪/编码 | ★★★ 像素守卫缺失 |
| `Extraction/OcrImageSize.cs` | 像素规模守卫常量与缩放计算 | ★★ 守卫复用 |
| `Extraction/Pdf/PdfPageProcessor.cs` | 单页处理（文字层/OCR/未渲染三分支） | ★★ 乱码丢原文边界 |
| `Extraction/Formats/WordFormatExtractor.cs` | docx 段落/表格抽取 | ★ 表格原位顺序 |
| `Extraction/Formats/PowerPointFormatExtractor.cs` | pptx 按页抽取 | ★ 页数口径 |
| `Extraction/CachedDocumentTextExtractor.cs` | 结果缓存装饰器 | ★ 并发单飞 |
| `Extraction/DocumentExtractionDispatcher.cs` | 格式分派与异常收口 | ★ 异常文案 |
| `Api.Contracts/Documents/DocumentTextContracts.cs` | `DocumentExtractionPipeline.Version` 常量 | ★ 版本递增 |

### 1.3 实证复现（可复核）

- **P0 实证**（临时 xUnit 用例，验证后已删除）：构造 `new PdfPipelineRun([Outcome(1,"第一页正文"), Outcome(2,"第二页正文")], [1,2], PageCountTruncated: true)`，`Merge(...)` 返回 `Success=false`，`Error="该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲）…"`。断言"页数截断时应仍产出前 N 页"失败。
- **BUG-2 实证**（同上）：三页同表头 `DocumentSectionKind.Table` 段，`CrossPageSectionMerger.Merge` 结果为 **2 段**（`地区/江苏+浙江` 与 `地区/安徽`），期望 1 段。
- **SEC-1 证据**（代码路径，无需运行即成立）：`OcrImageSize.IsWithinLimit/MaxPixels` 仅在 `PaddleOcrEngine.RecognizeCoreAsync` 使用；`BitmapOps.Decode(ReadOnlySpan<byte>)`（`BitmapOps.cs:17-26`）直接 `SKBitmap.Decode(data)` 无上限，被 `DocumentLayoutAnalyzer.Detect:69`、`PageNormalizer.NormalizeAsync:46`、`PdfSealRecognizer.RecognizeSealInRegionAsync:80`、`PdfRegionSemanticDescriber:49` 调用；`ImageFormatExtractor` 传入的即用户上传原始字节。
- **测试盲区证据**：`PdfOutcomeMergerTests.cs` 4 个用例均 `new PdfPipelineRun(..., false)`（无 `PageCountTruncated=true`）；`PdfParsingEnhancementTests.cs:183` 跨页表格用例仅两页；`BitmapOps` 无独立直测。
- **版本引用面证据**：`CachedDocumentTextExtractor.cs:67`（缓存键含 `DocumentExtractionPipeline.Version`）、`AIKnowledge/IndexDigest.cs:47`（索引摘要含 `PipelineVersion`）。

### 1.4 影响面

| 缺陷 | 触发条件 | 受影响路径 |
| --- | --- | --- |
| BUG-1 | PDF 页数 > `MaxPdfPages`（工具 30 / 附件 200 / 索引 300） | 全部三条抽取路径整篇失败 |
| SEC-1 | 上传超大像素图片（小体积高压缩） | 图片抽取触发版面/归一化/印章阶段 OOM |
| BUG-2 | 连续表格跨 ≥3 页 | 长表格索引分块断裂、检索召回下降 |
| IMP-* | 特定格式/异常输入 | 局部文本顺序、页数、边界一致性 |

---

## §2 问题清单与分级

> 编号：`BUG`=功能缺陷，`SEC`=安全，`IMP`=改进完善，`TST`=测试盲区。等级：P0 必修 / P1 应修 / P2 可修。

### 2.1 功能缺陷（BUG）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| BUG-1 | `PdfOutcomeMerger.cs:20` `var truncated = pipelineRun.PageCountTruncated;` + `:31-35` `if (truncated) break;` | **变量双重语义**：页数截断标记被复用为字符截断止损信号，初始 true 即跳过全部页，整篇失败。 | **P0** |
| BUG-2 | `CrossPageSectionMerger.cs:56-81` `MergeFollowingTables` + `:119-136` `FindNextPageIndex` + `:102` `next.Page != page + 1` | **页码游标不推进**：合并沿用起始页基准找 `page+1`，第 3 页起断裂；`Page` 又须取起始页，不能简单改写 `current.Page`。 | **P1** |

### 2.2 安全（SEC）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| SEC-1 | `BitmapOps.cs:17-26` `Decode(ReadOnlySpan)` 无像素上限；调用点 `DocumentLayoutAnalyzer.cs:69`、`PageNormalizer.cs:46`、`PdfSealRecognizer.cs:80`、`PdfRegionSemanticDescriber.cs:49`；守卫 `OcrImageSize.MaxPixels` 仅 `PaddleOcrEngine.cs:79,84` 使用 | **解压炸弹缺口**：`MaxBytes` 只限文件字节，限不住"小文件解出数百 MP 位图"；图片直传路径绕过 40MP 守卫。 | **P1** |

### 2.3 改进完善（IMP）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| IMP-1 | `WordFormatExtractor.cs:41-65`：先遍历 `document.Paragraphs` 入 buffer，再统一遍历 `document.Tables` 追加 | 表格脱离原位、全部堆到文末，破坏阅读顺序与分块语义。 | P2 |
| IMP-2 | `PowerPointFormatExtractor.cs:41` `sections.Count + 1 > limits.MaxPdfPages` | 页数按"有正文的段数"计，空页不计，页数上限对含空页 PPT 失效；另 `:62` 每页 `Sum` 为 O(n²)。 | P2 |
| IMP-3 | `PdfPageProcessor.cs:104-110`：乱码页清空文字层转 OCR 后，`ocr.Text` 为空直接返回 `None` | 与"内容优先"承诺有缝：预算跳过/超时都保留原文，唯独 OCR 无产出丢原文。 | P2 |
| IMP-4 | `CachedDocumentTextExtractor.cs:48-59` 无单飞 | 并发相同请求重复触发 inner（重 OCR），仅性能。 | P2 |
| IMP-5 | `DocumentExtractionDispatcher.cs:67` `$"文件解析失败：{ex.Message}"` | 向用户透传底层 `ex.Message`（可能含内部库/路径细节），文案不稳定。 | P2 |

### 2.4 测试盲区（TST）

| 编号 | 证据 | 需补用例 | 等级 |
| --- | --- | --- | --- |
| TST-1 | `PdfOutcomeMergerTests` 全 `PageCountTruncated=false` | 页数截断仍产出前 N 页 + `Truncated=true`；端到端超页数 PDF 成功 | P0 随修 |
| TST-2 | `PdfParsingEnhancementTests:183` 仅两页 | 三页连续表格合并为一段且 `Page` 取起始页 | P1 随修 |
| TST-3 | `BitmapOps` 无直测、像素守卫仅 OCR 路径 | `BitmapOps.Decode` 超限按比例缩小、不抛；`OcrImageSize` 小阈值缩放边界 | P1 随修 |

### 2.5 分级汇总

| 等级 | 条目 | 批次 |
| --- | --- | --- |
| **P0**（1） | BUG-1（+TST-1） | 第一批 |
| **P1**（2） | SEC-1（+TST-3）、BUG-2（+TST-2） | 第二批 |
| **P2**（5） | IMP-1、IMP-2、IMP-3、IMP-4、IMP-5 | 第三批 |

---

## §3 目标与非目标

### 3.1 目标

1. **P0**：页数超上限的 PDF 正常产出前 `MaxPdfPages` 页文本，`Truncated` 置位并给出可操作提示；不再整篇失败。
2. **P1**：像素守卫下沉到 `BitmapOps.Decode`，图片/渲染页解码前即受 40MP（可选阈值）上限保护，超限直接放弃该页而非分配全图/OOM；连续表格支持任意页数续接。
3. **P2**：Word 表格保留原位；PPT 页数口径正确、去 O(n²)；乱码页 OCR 无产出时保留原文；缓存并发单飞；解析异常文案收敛为稳定中文。
4. **测试**：补齐 TST-1/2/3 三类回归，确保缺陷不再回潮。
5. **语义版本**：抽取结果类修复合并后统一将 `DocumentExtractionPipeline.Version` 3→4，缓存与索引安全失效。

### 3.2 非目标

- 不改 `Api.Contracts` 端口签名、不改前端、不改配置键、不改 DB/种子/权限。
- 不做架构级重构（PRD-28 已完成）；不引入新第三方包。
- 不追求"零误合并/零误识别"的算法调优；仅修正确性缺陷与确定性边界。
- 不实现图片/扫描件的多模态视觉转录（属 Vision 档位，另案）。

---

## §4 架构能力盘点与总体方案

### 4.1 可复用的现有能力（不重复造）

| 能力 | 位置 | 复用方式 |
| --- | --- | --- |
| 页级流水线/归并已拆分 | `PdfPagePipeline` / `PdfOutcomeMerger` / `PdfPipelineRun` | 缺陷修复直接作用于现有拆分件，不调整结构 |
| 语义版本双出口 | `DocumentExtractionPipeline.Version` → `CachedDocumentTextExtractor.BuildKey` + `IndexDigest.PipelineVersion` | 递增一次即让缓存/索引失效 |
| 像素守卫算法 | `OcrImageSize.IsWithinLimit/Fit`（40MP） | 下沉到 `BitmapOps.Decode` 复用（缩放不可得时拒绝而非缩小） |
| 统一 Bgra/解码工具 | `BitmapOps` | 作为唯一解码入口，天然收口位置 |
| 并发闸门 | `ConcurrencyGate` | 不改；SEC-1 与之无关 |
| 测试装配工厂 | `DocumentExtractorFactory` + `TestDoubles`（`FakeOcrEngine`/`StubPageRenderer`/`NoopDocumentLayoutAnalyzer`） | 新增端到端用例沿用 |
| 日志/时间规范 | `[LoggerMessage]` + `TimeProvider` | 新增诊断日志遵循（不新增 `logger.LogXxx`） |

### 4.2 修复定位图

```
DocumentTextExtractor
  └─ DocumentExtractionDispatcher        ← IMP-5 异常文案收敛
       └─ 格式抽取器
            ├─ ImageFormatExtractor      ← SEC-1（经 BitmapOps 收口）
            ├─ WordFormatExtractor       ← IMP-1 表格原位顺序
            ├─ PowerPointFormatExtractor ← IMP-2 页数口径/去 O(n²)
            └─ PdfFormatExtractor → PdfPagePipeline
                                   → PdfPageProcessor   ← IMP-3 乱码丢原文
                                   → PdfOutcomeMerger   ← BUG-1 页数截断（P0）
                                        └─ CrossPageSectionMerger ← BUG-2 多页表格
 BitmapOps.Decode (Layout)  ← SEC-1 像素守卫（下沉）
 CachedDocumentTextExtractor ← IMP-4 单飞
 DocumentExtractionPipeline.Version ← D2 语义版本 3→4
```

### 4.3 修复原则

1. **小改动、可证等价**：优先纯逻辑等价改写，避免扩散到结构。
2. **一处收口**：同类问题在唯一入口修复（如解码守卫下沉 `BitmapOps`）。
3. **失败优先保内容**：任何抽取失败路径都不得丢弃已有可读文本（IMP-3 与既有预算/超时降级一致）。
4. **可观测**：新增降级/截断路径通过诊断/日志可追溯（`PdfPageTally.Reason` / `DocumentExtractionDiagnostics`）。
5. **门禁驱动**：每批 `dotnet build MudAdmin.slnx` 0 error + `./tools/gate.ps1`（Fast）全绿。

---

## §5 数据与契约变更

| 变更面 | 结论 | 说明 |
| --- | --- | --- |
| HTTP / OpenAPI | **无** | 不新增/改控制器动作；`ContractTests` 基线零 diff。 |
| `Api.Contracts.Documents` 端口签名 | **无** | 全部端口签名冻结（D1）。 |
| `DocumentExtractionPipeline.Version` 常量值 | **有（3→4）** | 常量值变更，非签名；同时进入缓存键与索引摘要，令旧结果安全失效并触发重抽取/重索引（D2）。 |
| `DocumentTextResult` / `DocumentSection` 记录字段 | **无** | 不改记录结构；页数截断提示复用现有 `Note` 字符串。 |
| 新增内部类型 | 无（或极小） | 原则不新增类型；如 IMP-4 单飞需要极小的私有辅助结构，保持 `private`。 |
| 配置键（`config.manifest.json`） | **无** | 像素上限继续用 `OcrImageSize.MaxPixels` 常量；不新增配置。 |
| 数据库 Schema / 种子 | **无** | 不触碰。 |
| 依赖面 / 包版本 | **无** | `Directory.Packages.props` 不动。 |
| 权限码 / 菜单 / i18n | **无** | 纯后端内部。 |
| 测试工程 | 有 | 扩充 `PdfOutcomeMergerTests`、`PdfOcrLadderTests`、`DocumentTextExtractorPipelineTests`、`PdfParsingEnhancementTests`、新增 `BitmapOpsTests`、`FormatExtractorTests`、`PdfPageProcessorTests`、`CachedDocumentTextExtractorTests`、`DocumentExtractionDispatcherTests`。 |

> 结论：除**语义版本常量递增一次**外，本方案为"零对外契约变更"的内部修复，可用现有测试套件 + 补齐直测回归兜底，无需前端/契约夹具同步。

---

## §6 详细修复方案

### 第一批（P0）：页数截断整篇失败（BUG-1）

#### P0-1 `PdfOutcomeMerger` 拆分"页数截断标记"与"字符截断止损"

- **现状**：`PdfOutcomeMerger.cs:20` 将 `pipelineRun.PageCountTruncated` 赋给 `truncated`；`:31-35` 在循环首 `if (truncated) break;`；`:40-44` 又用同一变量表示"字符超限止损"；`:90-98` 以 `truncated || result.Truncated` 作最终标记。初始 `PageCountTruncated=true` 时，循环一页未收集即退出。
- **根因**：一个布尔同时承担"是否页数被截断（结果标记）"与"是否已超字符上限（应立即止损后续页）"两种语义。
- **目标**：拆为两个独立布尔，页数截断只进最终标记、不中断归并。
- **实施步骤**（按 D10 零增行改写，保持类型预算 92）：
  1. `var truncated = false;`（只承载字符截断止损）；循环内 `if (truncated) break;` 与 `producedChars > limits.MaxChars` 分支维持原结构，仅把赋值对象明确为 `truncated`。
  2. 最终结果改为 `Truncated = pipelineRun.PageCountTruncated || truncated || result.Truncated`（页数标记不再经过循环变量，页数截断不再短路归并）。
  3. `PdfOcrLadder.BuildNote` 增加可选入参 `(bool pageCountTruncated = false, int pageCountLimit = 0, bool charTruncated = false)`，在 `parts` **首部**按序追加“文档页数超出上限，仅解析前 {pageCountLimit} 页”“已超出字符上限，仅保留前段内容”；既有三个参数的调用与断言零 diff。
  4. `PdfOutcomeMerger` 调用改为 `BuildNote(unreadable, budgetSkipped, run, pipelineRun.PageCountTruncated, limits.MaxPdfPages, truncated)`。
- **涉及文件**：`Extraction/Formats/PdfOutcomeMerger.cs`、`Extraction/Pdf/PdfOcrLadder.cs`。
- **验收断言**：
  - `PdfOutcomeMergerTests`：`PageCountTruncated=true` + outcomes 含 2 页正文 → `Success=true`、含前两页、`Truncated=true`、`Note` 含“仅解析前 2 页”，且 `overflowCts` **不**被取消（页数截断不得触发字符止损）；
  - 字符超限用例在既有断言外追加 `Note` 含“字符上限”；
  - 新增端到端 `DocumentTextExtractorPipelineTests`：3 页 PDF、`MaxPdfPages=2` → 成功且含前 2 页文本、`Truncated=true`、`Note` 含页数提示；
  - 既有截断/失败分类用例零 diff。
- **风险**：低。纯变量语义拆分；字符截断止损语义（`overflowCts.Cancel()`）不变。

### 第二批（P1）：解压炸弹守卫（SEC-1）+ 多页表格续接（BUG-2）

#### P1-1 像素守卫下沉 `BitmapOps.Decode`（SEC-1 / TST-3）

- **现状**：`BitmapOps.Decode(ReadOnlySpan<byte>)` 全图 `SKBitmap.Decode`，无像素上限；仅 OCR 引擎在 `PaddleOcrEngine` 用 `OcrImageSize.Fit` 守卫。图片直传经 `PageNormalizer/DocumentLayoutAnalyzer/PdfSealRecognizer/PdfRegionSemanticDescriber` 走无守卫解码。
- **目标**：`BitmapOps.Decode(ReadOnlySpan<byte>)` 解码前先读图片头尺寸；超过 `maxPixels`（默认 `OcrImageSize.MaxPixels`）直接返回 null，绝不进入全图解码。
- **实施步骤**（D3/D4，v1.2 按实测修订）：
  1. `OcrImageSize.Fit(int,int,long maxPixels = MaxPixels)`、`IsWithinLimit(int,int,long maxPixels = MaxPixels)`：签名加可选参数，方法体改用 `maxPixels`；`maxPixels <= 0` 一律不放行并返回 `(0,0)`。
  2. `BitmapOps.Decode(ReadOnlySpan<byte> bytes, long maxPixels = OcrImageSize.MaxPixels)`：`SKData.CreateCopy → SKCodec.Create`；`codec` 为空或 `!IsWithinLimit(codec.Info.Width, codec.Info.Height, maxPixels)` 返回 null；否则 `SKBitmap.Decode(data)` 并按宽高有效性兜底。
  3. `BitmapOps.Decode(SKCodec codec,int width,int height,long maxPixels = OcrImageSize.MaxPixels)`：回退全图解码前的守卫改用同一 `maxPixels`，保证 OCR 侧（先 `Fit` 后传入）与原图守卫口径一致；不支持缩放时不会因回退重新越界。
  4. 四个调用点无需逐个改动（默认参数即全覆盖）；`ImageFormatExtractor` 不额外加诊断（保持 `BitmapOps` 纯函数）。
- **实现依据（为何不是“缩小解码”）**：SkiaSharp 3.119 编码链实测 `GetPixels(非原尺寸)`/`StartIncrementalDecode` 均返回 `InvalidScale`，`SKBitmap.Decode(bytes, targetInfo)` 返回 null（取证见 §0.1.1）。因此“先 Fit 再让 codec 缩小”不可得；“先全图分配再 Canvas 缩放”会在超限路径重现解压炸弹。拒绝是唯一同时满足“不分配全图 + 不引新依赖”的解。
- **涉及文件**：`Extraction/Layout/BitmapOps.cs`、`Extraction/OcrImageSize.cs`；测试新增 `BitmapOpsTests.cs`（测试工程不受类型预算登记约束）。
- **验收断言**：
  - 800×800 PNG + `maxPixels: 100_000` → `Decode` 返回 null、不抛（证明未分配 64 万点位图）；200×100 + 足够阈值 → 原尺寸返回；
  - 空字节 / 非法字节 → `Decode` 返回 null、不抛；`ReadSize` 对坏数据返回 `(0,0)`；
  - `OcrImageSize.Fit(1000,1000,maxPixels:1000)=(31,31)`、`IsWithinLimit(..., maxPixels)` 与非正上限边界正确；
  - 既有 `PaddleOcrEngineTests`（含“像素守卫应只放行安全尺寸”“超限尺寸等比缩小”纯计算用例）零 diff。
- **风险**：低。超限图片由“可能 OOM”变为“该页不可读”，与 `MaxPixels` 常量语义一致；正常尺寸零变化。回滚：还原 `BitmapOps.Decode` 与 `OcrImageSize` 可选参数。

#### P1-2 `CrossPageSectionMerger` 多页表格续接游标修正（BUG-2 / TST-2）

- **现状**：`MergeFollowingTables` 每次 `FindNextPageIndex(sections, removed, index, current.Page)` 以起始页为基准；合并第 2 页后 `current.Page` 不变（因 `Page` 语义须取起始页），第 3 页 `page+1` 不匹配，续接在 2 页处断裂。
- **目标**：引入独立"最后一页游标"推进续接，`Page` 仍取起始页。
- **实施步骤**：
  1. `MergeFollowingTables` 内新增 `var cursorPage = current.Page;`。
  2. 循环用 `FindNextPageIndex(sections, removed, index, cursorPage)`；命中并合并后推进为 `cursorPage = next.Page;`——因 `FindNextPageIndex` 内部按 `page + 1` 匹配，下一次即找“刚吸收页的下一页”；若写 `next.Page + 1` 会跳页。
  3. `FindNextPageIndex` 签名不变；循环内保留 `sections[index] = current;`（供后续候选在同轮次读取最新文本/HTML），不额外删改以降低行为漂移风险。
  4. 段落续接 `TryMergeFollowingParagraph` 不变（其仅合并相邻一页、`Page` 取起始页，语义不变；如需链式段落续接可另议，非本次范围）。
- **涉及文件**：`Extraction/CrossPageSectionMerger.cs`。测试 `PdfParsingEnhancementTests.cs`。
- **验收断言**：
  - 新增用例：三页（及四页）同表头表格 → 合并为 1 段、`Page` 取起始页、后续页表头去重、数据行齐全；
  - 既有 `跨页表格应按相同表头续接且页码取起始页`、`跨页段落应按断词形态续接`、`标题与印章不应跨页合并`、`句末已收尾的相邻页不应误合并` 零 diff。
- **风险**：低。表头必须完全一致（`TableHeaderThreshold=1.0`）才续接，误合并概率低；游标独立不改变 `Page` 语义。

### 第三批（P2）：一致性/健壮性打磨

#### P2-1 Word 表格原位顺序（IMP-1）

- **现状**：段落先入 buffer 并 flush，随后统一追加全部 `document.Tables` → 表格全到文末。
- **目标**：按文档主体顺序（`XWPFDocument.BodyElements`）遍历，段落/表格交错入 buffer，保留原位。
- **实施步骤**：改 `foreach (var element in document.BodyElements)`：`XWPFParagraph` 走现有标题/正文逻辑；`XWPFTable` 先 `Flush()` 当前段，再逐行 `string.Join('\t', row.GetTableCells().Select(c=>c.GetText()))` 入 buffer（或作为独立 body 行）；末尾 `Flush()`。需验证 NPOI `BodyElements` 不重复/不遗漏（表格内段落不在顶层 `Paragraphs`）。
- **涉及文件**：`Extraction/Formats/WordFormatExtractor.cs`。测试 `FormatExtractorTests.cs`。
- **验收断言**：构造"段1—表—段2"docx，抽取顺序为 段1、表行、段2；既有 `Word最小文档可提取段落文本` 零 diff。
- **风险**：中。依赖 NPOI `BodyElements` 行为；以端到端样例锁死顺序。

#### P2-2 PPT 页数口径与去 O(n²)（IMP-2）

- **现状**：`section.Count + 1 > MaxPdfPages` 以正文段计页，空页不计；`sections.Sum(...)` 每页重算。
- **目标**：按“遍历到的幻灯片数”判上限（空页同样占额度）；用累计字符变量判截断；截断时补 `Note` 提示（D13，消除静默截断）。
- **实施步骤**：`var pageLimit = Math.Max(1, limits.MaxPdfPages); var truncated = slides.Count > pageLimit; var totalChars = 0;`；`foreach (var (name, order) in slides.Take(pageLimit))`；每加入一段累加 `totalChars += body.Length;`，超 `limits.MaxChars` 时置 `truncated=true` 并停止；结果构建后若 `truncated && result.Success`，以 `result with { Truncated = true, Note = 提示 }` 返回，提示文案为“文档页数超出上限，仅解析前 {pageLimit} 页”（页数超限）/“已超出字符上限，仅保留前段内容”（字符超限），两者同时成立时用“；”拼接。
- **涉及文件**：`Extraction/Formats/PowerPointFormatExtractor.cs`。测试 `FormatExtractorTests.cs`。
- **验收断言**：含空页的 PPT 在 `MaxPdfPages` 计数下正确截断；既有 `Pptx按页序提取文本`/`Pptx无幻灯片时…` 零 diff。
- **风险**：低。

#### P2-3 乱码页 OCR 无产出保留原文（IMP-3）

- **现状**：`garbled && CanOcrRepresent=true` 清空文字层走 OCR；`ocr.Text` 为空直接 `None`（丢原文）。预算跳过/超时已保留原文。
- **目标**：OCR 无产出且 `originalText` 非空（乱码）时，保底以 `TextLayer` 返回原文并注记 `garbled-kept-original`。
- **实施步骤**（按 D11）：
  1. 抽取私有辅助 `KeepGarbledTextLayer(originalText, pageNumber, start, tally, timeout = false, budgetSkipped = 0)`，统一登记 `GarbledKept`/`garbled-kept-original`/`TextSource` 并返回 `TextLayer`；`SkipForBudget`/`TimeoutFallback` 改用它（净减行数）。
  2. `garbled-cleared` 从 OCR 执行前移到 OCR 成功产出之后登记（`if (garbled) tally.Reason("garbled-cleared");`）。
  3. `:104-110` 的空产出分支内先判 `if (garbled && originalText.Length > 0)` → 调 `KeepGarbledTextLayer(...)` 保底原文；否则维持 `None`（含 `corrupted` 标记）。
- **涉及文件**：`Extraction/Pdf/PdfPageProcessor.cs`。测试 `PdfPageProcessorTests.cs`。
- **验收断言**：乱码页 + OCR 返回空 → 产出原文字层且注记；乱码页 + OCR 成功 → 走 OCR（既有行为）；正常 OCR 页无文本 → 仍 `None`（既有行为）。
- **风险**：低。仅补一条保底分支，不改变成功路径。

#### P2-4 缓存并发单飞（IMP-4，v1.1 决定实施）

- **现状**：并发相同 key 请求重复触发 `_inner`（重 OCR）。
- **目标**：同一 key 首次解析在途时，其余请求等待同一结果。
- **实施步骤**（按 D12）：新增 `ConcurrentDictionary<string, Lazy<Task<DocumentTextResult>>> _inFlight`；命中缓存直接返回；未命中时以 `_inFlight.GetOrAdd(key, 工厂, 状态)` 拿到共享 `Lazy`（`LazyThreadSafetyMode.ExecutionAndPublication`），`try { await pending.Value; Store(key, result); return result; } finally { _inFlight.TryRemove(带值键值对); }`。异常经 `finally` 移除条目并透传，后续调用可重试。多等待方重复 `Store` 走同键替换差值路径，`_size` 统计收敛；共享首位调用方的 `CancellationToken`，需在注释中标明该语义。
- **涉及文件**：`Extraction/CachedDocumentTextExtractor.cs`。测试 `CachedDocumentTextExtractorTests.cs`。
- **验收断言**：并发 N 个相同请求 → inner 只被调用 1 次；异常传播且可重试；既有缓存用例零 diff。
- **风险**：中。并发正确性由 `Lazy` 单执行 + `finally` 移除保证；共享首位调用方取消令牌的语义代价已在注释标明。

#### P2-5 解析异常文案收敛（IMP-5）

- **现状**：`$"文件解析失败：{ex.Message}"` 透传底层消息。
- **目标**：对已知异常类别映射稳定中文（如加密/损坏/不支持版本），未知给通用文案；详细异常仅进日志（`Log.ExtractionFailed` 已记）。
- **实施步骤**：catch 内保留 `Log.ExtractionFailed(logger, ex)`，用户文案改由 `BuildParseError(ex)` 生成：① 类型优先（`System.IO.IOException`/`InvalidDataException`/`CryptographicException` 等归入损坏/加密类）；② 关键字兜底——`password/encrypted/加密/密码` → “文件已加密或受密码保护，请先解除保护后再上传”；`corrupt/invalid/损坏/无法读取` → “文件已损坏或格式不受支持，请重新导出后再上传”；③ 其余一律 “文件解析失败，请确认文件完整后重试或改用其他格式”。任何分支都不得包含 `ex.Message`。
- **涉及文件**：`Extraction/DocumentExtractionDispatcher.cs`。测试 `DocumentExtractionDispatcherTests.cs`。
- **验收断言**：既有 `第三方解析异常收口为可读失败文本` 用例按新文案调整并断言不透传 `ex.Message`；日志仍记录原始异常。
- **风险**：低。用户可见文案变更需与产品确认措辞。

### 第四批（贯穿各批）：语义版本提升（D2）

- 在 P0/P1/P2 全部"改变抽取结果"的修复合并后、发布前，将 `Api.Contracts/Documents/DocumentTextContracts.cs` 的 `DocumentExtractionPipeline.Version` 由 `3` 递增为 `4`，并补一行注释说明"第 4 版：修复页数截断失效、多页表格续接与超大图解码守卫"。此递增一次性完成，令 `CachedDocumentTextExtractor` 缓存键与 `IndexDigest.PipelineVersion` 同步失效、触发重新抽取与重索引。
- **涉及文件**：`Api.Contracts/Documents/DocumentTextContracts.cs`（仅常量值 + 注释）。
- **验收断言**：`DocumentTextExtractorStructureTests`（相对断言 `diagnostics.PipelineVersion == Version`）零 diff 通过；索引侧全量重抽取后可观察 digest 变化（人工/集成）。

---

## §7 测试矩阵

| 批次 | 用例层级 | 关键用例 | 守护目标 |
| --- | --- | --- | --- |
| P0-1 | 单元 + 端到端 | `PdfOutcomeMergerTests` 新增“页数截断仍产出前 N 页且 Truncated=true、Note 含提示、overflowCts 不取消”；`PdfOcrLadderTests` 新增“BuildNote 截断提示”；`DocumentTextExtractorPipelineTests` 新增“3 页 PDF 上限 2 页成功且 Note 提示”；既有截断/失败分类用例零 diff | 页数截断正确性 |
| P1-1 | 单元 | 新增 `BitmapOpsTests`：`Decode(ReadOnlySpan)` 超小阈值返回 null 且不分配原图、默认尺寸不变/空与非法字节返回 null 不抛、`ReadSize` 坏数据为 `(0,0)`；`OcrImageSize` 可选 `maxPixels` 与非正上限边界；既有 `PaddleOcrEngineTests` 像素守卫用例零 diff | 解压炸弹防线 |
| P1-2 | 单元 | `PdfParsingEnhancementTests` 新增"三页/四页连续表格合并为一段且 Page 取起始页"；既有跨页用例零 diff | 多页表格续接 |
| P2-1 | 单元 + 端到端 | `FormatExtractorTests` 新增"段—表—段顺序保留"；既有 Word 用例零 diff | Word 顺序 |
| P2-2 | 单元 | `FormatExtractorTests` 新增"含空页 PPT 页数上限截断"；既有 PPT 用例零 diff | PPT 页数口径 |
| P2-3 | 单元 | `PdfPageProcessorTests` 新增“乱码页 OCR 无产出保留原文”（断言不含 `garbled-cleared`）；`DocumentTextExtractorPipelineTests` 乱码成功用例断言 `garbled-cleared` 仍在；既有预算/超时用例零 diff | 内容保底 + 诊断一致 |
| P2-4 | 单元（并发） | `CachedDocumentTextExtractorTests` 并发相同请求 inner 仅 1 次；异常传播且后续可重试；既有缓存用例零 diff | 缓存单飞 |
| P2-5 | 单元 | `DocumentExtractionDispatcherTests` 加密/损坏/未知文案映射且不透传 `ex.Message` | 文案稳定 |
| 全批 | 回归 | `dotnet build MudAdmin.slnx` 0 error；`./tools/gate.ps1`（Fast）全绿；`tests/MudAdmin.ArchTests` 全绿 | 无回潮 |

> 说明：涉及 PaddleOCR 推理的用例沿用 `Skip.If(...)`；纯逻辑/纯函数用例必须实跑断言；像素守卫测试通过**可选 `maxPixels` 小阈值**验证，不构造真实 40MP 图（避免慢/内存）。行数类结构门禁沿用 PRD-28 的 `CountEffectiveLines` 与 `DocumentsMethodLengthWhitelist`，本方案新增方法均远低于 120 行，不需要登记白名单。

---

## §8 风险与回滚

| 风险 | 触发点 | 缓解 | 回滚 |
| --- | --- | --- | --- |
| P0 拆分变量后字符截断止损语义漂移 | P0-1 | 保留 `overflowCts.Cancel()` 与 `charTruncated` 分支；既有"超出字符上限应截断并通知流水线停止渲染"用例锁死 | revert `PdfOutcomeMerger` |
| 超限图片不再可读（由 OOM 变为拒绝） | P1-1 | SkiaSharp 无法在不分配全图的前提下缩放解码；`MaxPixels` 常量语义本就是“允许解码的最大像素数”；必要时后续评估分块解码另案 | 还原 `BitmapOps.Decode`/`OcrImageSize` 可选参数 |
| 多页表格游标修正引入跨表误合并 | P1-2 | 表头完全一致（阈值 1.0）才续接；用例覆盖三/四页与"不同表不合并" | revert `CrossPageSectionMerger` |
| Word `BodyElements` 顺序在个别文档与 `Paragraphs` 不一致 | P2-1 | 以端到端样例锁顺序；异常可回退到"段落优先"旧策略 | revert `WordFormatExtractor` |
| 缓存单飞竞态/死锁 | P2-4 | 用 `Lazy<Task>` + `TryRemove`；评审时若不达标可判定不实施 | revert `CachedDocumentTextExtractor` |
| 语义版本递增导致全量重索引成本 | D2 | 集中一次递增（非每 PR）；未发布窗口成本可接受 | 回退 Version 常量（不推荐，会复用旧结果） |
| 用户可见异常文案变更未对齐产品 | P2-5 | 文案评审确认；日志保留原始异常 | 回退映射表 |
| `MaxPixels` 常量对超大扫描页误伤 | P1-1 | 40MP≈A4 600DPI，已足够；如确需可后续评估提为配置（本方案不新增配置键） | 调整常量 |

**总体回滚策略**：三批独立提交/独立 PR；`DocumentExtractionPipeline.Version` 递增放在结果类修复全部合并后的独立提交，便于定位；任一批红则 `git revert` 该批，不影响已合入批次。

---

## §9 验收清单

- [x] **P0-1（BUG-1）**：`PdfOutcomeMerger` 拆分页数/字符截断信号（零增行）；页数超上限 PDF 产出前 N 页、`Truncated=true`、`Note` 含“仅解析前 N 页”，字符超限 `Note` 含字符上限提示；新增 `PdfOutcomeMergerTests`/`PdfOcrLadderTests`/端到端用例全绿。
- [x] **P1-1（SEC-1）**：`BitmapOps.Decode(ReadOnlySpan)` 与 `Decode(SKCodec,...)` 回退分支像素守卫下沉并共用 `maxPixels`；超限直接返回 null、不抛且不分配全图；`OcrImageSize` 可选 `maxPixels`；新增 `BitmapOpsTests` 全绿，既有 OCR 像素用例零 diff。
- [x] **P1-2（BUG-2）**：`CrossPageSectionMerger` 游标推进；三/四页连续表格合并为一段且 `Page` 取起始页；跨页用例全绿。
- [x] **P2-1（IMP-1）**：Word 表格保留原位顺序；新增用例全绿。
- [x] **P2-2（IMP-2）**：PPT 页数口径按页计数、去 O(n²)；新增用例全绿。
- [x] **P2-3（IMP-3）**：乱码页 OCR 无产出保留原文；新增用例全绿。
- [x] **P2-4（IMP-4）**：缓存并发单飞已实施（v1.1 决定）；并发用例 inner 仅 1 次、异常可重试。
- [x] **P2-5（IMP-5）**：异常文案映射且不透传 `ex.Message`；用例全绿。
- [x] **D2**：`DocumentExtractionPipeline.Version` 3→4 并补注释；缓存键与索引 digest 随之失效。
- [x] 每批 `dotnet build MudAdmin.slnx` 0 error；`./tools/gate.ps1`（Fast）全绿；`tests/MudAdmin.ArchTests` 全绿。
- [x] **结构预算同步**：`DocumentsTypeBudgets` 按修复后实测更新，逐项核对（实施后回填下表实际值）：

| 类型 | 原预算 | 实施后登记 | 原因 |
| --- | --- | --- | --- |
| `PdfOutcomeMerger` | 92 | 93（实测） | 拆分数截断信号后仍微增 1 行 |
| `BitmapOps` | 116 | 121（实测） | 守卫下沉方法体增长 |
| `OcrImageSize` | 20 | 20（未超限） | 签名加可选参数与非正上限守卫 |
| `CrossPageSectionMerger` | 190 | 192（实测） | 游标变量与推进 |
| `PdfPageProcessor` | 200 | 200（未超限） | 保底分支 + 辅助方法抽取 |
| `CachedDocumentTextExtractor` | 103 | 115（实测） | 单飞字典/工厂/移除占位 |
| `PdfOcrLadder` / `DocumentExtractionDispatcher` / `WordFormatExtractor` / `PowerPointFormatExtractor` | 350 / 200 / 450 / 450 | 原值（余量充足） | BuildNote 与映射表均落在余量内 |

> 预算上调必须伴随注释说明增量来源，且不得以删除注释/压缩换行抵扣；若最终实测超出上表预期，先拆协作者再放行。
- [x] 无对外契约/配置/DB/权限/i18n 变更（§5 复核）；未改 `Api.Contracts` 端口签名、`appsettings.*`、`db/`、种子、前端。
- [x] 无新增第三方包、无依赖面变化；`InfrastructureBoundaryTests` 随 ArchTests 通过。

---

## 附录 A 取证清单（文件:行）

| 项 | 位置 | 说明 |
| --- | --- | --- |
| BUG-1 | `Formats/PdfOutcomeMerger.cs:20,31-35,40-44,90-98` | `truncated` 语义复用致整篇失败 |
| BUG-2 | `CrossPageSectionMerger.cs:56-81,102,119-136` | 页码游标恒为起始页 |
| SEC-1 | `Layout/BitmapOps.cs:17-26`；调用 `Layout/DocumentLayoutAnalyzer.cs:69`、`Layout/PageNormalizer.cs:46`、`Pdf/PdfSealRecognizer.cs:80`、`Pdf/PdfRegionSemanticDescriber.cs:49`；守卫 `PaddleOcrEngine.cs:79,84`、`OcrImageSize.cs:11` | 解码无像素上限 |
| IMP-1 | `Formats/WordFormatExtractor.cs:41-65` | 表格统一追加文末 |
| IMP-2 | `Formats/PowerPointFormatExtractor.cs:41,62` | 页数按正文段计、Sum O(n²) |
| IMP-3 | `Pdf/PdfPageProcessor.cs:104-110` | 乱码页 OCR 空丢原文 |
| IMP-4 | `CachedDocumentTextExtractor.cs:48-59` | 无并发单飞 |
| IMP-5 | `DocumentExtractionDispatcher.cs:63-68` | 透传 `ex.Message` |
| D2 | `Api.Contracts/Documents/DocumentTextContracts.cs:140-147`；`CachedDocumentTextExtractor.cs:67`；`modules/AIKnowledge/Core/Application/Indexing/IndexDigest.cs:47` | 版本双出口 |
| TST-1 | `tests/.../PdfOutcomeMergerTests.cs`（4 用例均 `PageCountTruncated=false`） | 页数截断无测 |
| TST-2 | `tests/.../PdfParsingEnhancementTests.cs:183`（仅两页） | 多页表格无测 |
| TST-3 | `tests/.../PaddleOcrEngineTests.cs:29-44`（仅 OCR 路径守卫） | BitmapOps 无直测 |

## 附录 B 修复前后行为对照

| 场景 | 修复前 | 修复后 |
| --- | --- | --- |
| 3 页 PDF，`MaxPdfPages=2` | 整篇失败："未包含可提取文本" | 成功：前 2 页文本 + `Truncated=true` + "仅解析前 2 页"提示 |
| 上传 30000×30000 PNG（几 MB） | 版面/归一化解码阶段内存暴涨，可能 OOM | 头部守卫识别超限后直接放弃该页，不分配全图（无可读文本/该页不可读），进程安全 |
| 连续表格跨 3 页 | 合并成"2 页 + 1 页" | 合并成 1 段，`Page` 取起始页 |
| docx：段—表—段 | 表格被移到文末 | 保留原位顺序 |
| 含 5 空页的 10 页 PPT，`MaxPdfPages=8` | 按正文页计，可能多解析 | 按页计数，前 8 页截断 |
| 乱码页 OCR 无产出 | 丢原文，该页不可读 | 保留原文字层并注记 |
| 并发相同附件抽取 | 重复解析/重 OCR | 单飞共享同一结果（如实施） |
| 损坏 docx 解析异常 | 透传底层 `ex.Message` | 稳定中文文案，详情仅日志 |