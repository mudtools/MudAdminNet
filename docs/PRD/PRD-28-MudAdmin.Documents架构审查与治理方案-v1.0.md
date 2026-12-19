# PRD-28 MudAdmin.Documents 架构审查与治理方案 v1.1

| 项目 | 内容 |
| --- | --- |
| 文档编号 | PRD-28 |
| 文档版本 | v1.1（v1.0 经产品/架构师/高级程序员/测试四视角复核后修订） |
| 审查日期 | 2026-12-19（v1.1 复核同日） |
| 审查对象 | `backend/framework/MudAdmin.Documents`（文档能力统一入口适配器：Excel / Word / PDF / 图片 OCR / 打印渲染 / docx 生成） |
| 审查视角 | 上帝类 / 模块化幻象 / 无架构意识 / 代码膨胀 / 架构腐化 |
| 审查规模 | 65 个 `.cs` 文件、约 8600 行（`wc -l` 8637 / PowerShell `Get-Content` 8572，差异来自末行换行计数；门禁同口径有效行 **6903**，两口径一致，已排除 `bin`/`obj`） |
| 审查方法 | 全量人工通读 + 行号取证 + 脚本按 `GodClassArchitectureTests` 同口径统计有效行 + 交叉比对 `Api.Contracts.Documents` 端口与现有门禁；v1.1 增加产品/架构师/程序员/测试四视角独立复核（脚本复现量化论断 + 通读 5 个核心热点文件 + 比对 PRD-27 已落地范式） |
| 产出性质 | **方案文档**（v1.1 已复核修订）；**P0、P1-1、P1-2、P1-3、P1-4、P1-5、P1-6、P1-7、P2-3 已实施并全绿**（`MudAdmin.ArchTests` 268 通过；`ModelProvider<T>` 经净收益判定不引入），P2-2/P2-3/P2-4 已实施、P2-1 经判定不实施（方法 115≤120）；分 P0/P1/P2 三批可独立交付、可独立回滚 |
| 对外契约影响 | 零 HTTP/OpenAPI、零 `MudAdmin.Api.Contracts` 端口签名、零配置键、零 DB Schema、零权限/菜单/i18n 变更（详见 §5） |

## 变更记录

| 版本 | 日期 | 修订人 | 说明 |
| --- | --- | --- | --- |
| v1.0 | 2026-12-19 | 架构审查（AI 辅助，资深架构师视角） | 首版：五维审查结论 + P0/P1/P2 分级治理方案 + 测试矩阵 + 风险回滚 + 验收清单；按 `GodClassArchitectureTests` 同口径给出精确有效行取证 |
| v1.1 | 2026-12-19 | 四视角复核（产品 / 架构师 / 高级程序员 / 测试）+ 妙手实施 | 修正 6 处事实偏差（`IDocumentFormatExtractor` 归属、`PdfPageOutcome` 构造点 11→16、单测口径、印章方法参数、`BitmapOps.Crop` 现状、`MapLabel` 测试引用面）；新增 §0.0 复核结论；P0 对齐知识库 G-GOD-8 范式；P1-5 通用件降级收敛；P1-2/P1-6 补测试迁移步骤；测试矩阵补黄金样本 diff 与编译面风险 |
| v1.1（实施完成） | 2026-12-19 | 妙手实施 | P0 门禁 + P1-1~P1-7 + P2-2/P2-3/P2-4 全部落地并逐批推送 gitee master；P2-1 经实测判定不实施；`ModelProvider<T>` 经净收益判定不引入；全部批次本地 `gate.ps1`（Fast）全绿，ArchTests 268 通过 |

---

## §0.0 四视角验证结论（v1.1 新增）

**总判定：问题真实存在（量化论断全部复现），方案方向正确且必要；但 v1.0 存在 6 处事实性偏差与 2 处范围过大风险，测试方案有 3 个缺口。按本节修订后分三批实施。**

| 视角 | 结论 |
| --- | --- |
| 产品经理 | ① **问题是否存在：是。** 8 大类型未登记 G-GOD-4、Documents 无方法级门禁、`Assemble` 258 行 / `FromPdfAsync` 173 行 / `TryConvert` 130 行均脚本复现（§1.3 修订值）。② **是否必要：必要。** 项目未发布、无历史数据兼容负担，`git status` 干净、`master` 基线 ArchTests 292 全绿，是「一次到位」的合适窗口。③ **业务逻辑链条：无风险。** 本方案是纯内部技术治理，不触碰任何业务流程、HTTP 契约、配置、DB、权限，业务侧零感知；方案中不存在需要产品确认的业务分支。④ **是否最优：P0 门禁先行正确**；但 v1.0 把「7 项拆分 + 4 个载体对象 + 2 个通用件」打包成一批，爆炸半径偏大。v1.1 将「补直测」设为拆分硬前置（D7），并把通用件抽象降级为可选（见 D5 修订），缩小单次交付面。 |
| 系统架构师 | ① **前后端逻辑链条：完整且不越界。** 改动全部落在 Documents 适配器内部，前端/契约夹具零同步；端口被 Api / Workflow / DocumentLibrary / AiKnowledge 广泛注入，冻结签名（D1）正确。② **与现有架构冲突：无。** 分层白名单（`InfrastructureBoundaryTests` L38：Documents 仅 SharedKernel + Api.Contracts；L66-67：NPOI/PDFsharp 归 Documents）不受影响；新增 internal 协作者仍在程序集内。③ **发现事实错误：** `IDocumentFormatExtractor` **不是** `Api.Contracts` 端口，它定义在适配器内（`Extraction/Formats/IDocumentFormatExtractor.cs`），v1.0 D1/§0.1/§1.2 误列，已修正。④ **DI 约束：** 新协作者若注册进 `DocumentsServiceCollectionExtensions`，会进入既有构造依赖门禁（≤8，门面 ≤6）；优先「内部 `new`」，确需注入者提升 `public sealed`（CS0051）。⑤ **范式复用：** 知识库切片已有 G-GOD-8「新增类型必须显式登记预算」（`GodClassArchitectureTests` L1017-1033），P0 直接对齐，不自创机制。 |
| 高级程序员 | ① **重复/冗余：净删重为主。** D4 载体对象、D6 策略表、CB-1 if 链均为等价替换，不产生重复代码。② **过度抽象风险（已修订）：** D5 的 `ModelProvider<T>` 面向 3 处使用，但三处语义不同——`DocumentLayoutAnalyzer` 是「三模型部分失败」（layout 失败整体不可用，table/classifier 失败仅降级），`PaddleOcrEngine` / `PageNormalizer` 是「整体失败」；强行统一反而复杂化。v1.1 收敛为：`ConcurrencyGate` 必做（两处闸门完全同构），`ModelProvider<T>` 仅限「懒加载 + 失败原因 + 幂等 Dispose」最小公共，允许 `LayoutLoad` 这类聚合 load 自持组合。③ **表述不准（已修订）：** AC-3 说「裁剪/缩放未统一到 BitmapOps」，实际 `BitmapOps.Crop`（bbox 裁剪）已存在且被 `PdfRegionSemanticDescriber` 使用；真正未收口的是 `PaddleOcrEngine.RecognizeTextCoreAsync` 手写 Canvas 转 Bgra8888，以及 `CropTable` 的 Rectifier 路径（语义不同，不应强行并入 `Crop`）。④ **编译面遗漏（已补）：** `DocumentLayoutAnalyzer.MapLabel/TitleLevel/RelabelFigureTitles` 已被 `PdfLayoutTests.cs:184/197`、`RegionOrdererTests.cs:89` 直接引用，拆分到 `LayoutLabelMapper` 必须同步迁移测试引用，否则测试工程编译红。 |
| 测试 | ① **口径纠正：** Documents 测试目录为 36 个 `.cs`（35 个测试类 + 1 个 `DocumentExtractorFactory` helper），用例标注共 **221** 个（Fact 206 / Theory 13 / SkippableFact 2）；v1.0 的「36 个单测」把文件数误当用例数。② **覆盖现状：** `PdfRegionAssembler` 无直测（`internal static`，`InternalsVisibleTo("MudAdmin.UnitTests")` 已开）、`ExcelImporter.TryConvert` 无直测（`private static`）、`PaddleOcrEngine` / `DocumentLayoutAnalyzer` 有直测。③ **测试方案缺口（已补）：** v1.0 只说「零 diff」，缺少可执行的等价性判据——v1.1 增加「重构前后抽取结果黄金样本 diff」；P1-2/P1-6 增加测试引用迁移；P0 金丝雀已有（保留）。④ **缺环境跳过规范：** 现有 2 处 `Skip.If`（`OcrSmokeTests` / `PdfLayoutTests`）合规，新增推理用例须沿用。 |

**v1.1 修订清单（对应章节）：**

1. `IDocumentFormatExtractor` 归属修正 → D1、§0.1、§1.2、§4.1。
2. `PdfPageOutcome` 构造点 11 → **16**（`PdfPageProcessor` 14 + `ImageFormatExtractor` 1 + `PdfPageRun.Failed` 1，另有测试 3 处）→ MM-2、NA-2、§1.3、P1-6。
3. 「36 个单测」→ 35 个测试类 / 221 个用例标注 → §0.1、§3.1、§7、§9。
4. `AppendWholePageSealAsync` 8 参 → **7 参** → NA-5、P2-4。
5. AC-3 修正 `BitmapOps.Crop` 已存在的事实 → AC-3、P2-3。
6. 新增 AC-5（测试编译面）与 §8 编译面风险 → §2.5、§8。
7. P0 对齐知识库 G-GOD-8 范式；P1-5 降级；P1-2/P1-6 补测试迁移；§7 增黄金样本 diff。

---

## §0 结论与决策记录

### 0.1 总体结论

`MudAdmin.Documents` 的**整体结构健康度显著高于其体量给人的第一印象**：作为 8 个适配器中最复杂的一个，它已经过多轮治理，形成了若干真实、可复用的良好拆分——

- **PDF 抽取协作群**（`PdfOcrLadder` / `PdfLayoutTablePipeline` / `PdfExtractionBudget` / `PdfPageTally` / `PdfPageRun` / `PdfSealRecognizer` / `PdfRegionSemanticDescriber`）职责单一、命名清晰、协作链干净；
- **Print 子域**（`PrintDocumentRenderer` 薄门面 + `PrintRequestValidator` / `PrintFieldValueResolver` / `PrintFileNameBuilder` 纯函数 + `WordPrintRenderer` / `HtmlPrintRenderer` 引擎渲染器分离）；
- **表格渲染**（`TableGeometryGrid` 纯几何 / `TableHtmlText` 唯一 HTML→Text / `TableOfficialRenderer` 唯一 Sdcb 适配 / `TableWirelessText` 聚类回退）；
- **Contracts 端口**（`IDocumentLayoutAnalyzer` 光栅入/结构出、`IDocumentTextExtractor`、`IDocumentDocxGenerator`）均简洁、无边参数、符合接口隔离。（`IDocumentFormatExtractor` 虽名为端口，实际定义在适配器 `Extraction/Formats/` 内，不属 Contracts，见 D1 修正。）

因此本方案**不做推倒重写**，只做"补齐门禁盲区 + 拆分 3 个上帝方法 + 参数对象化 + 去重同构骨架 + 类型转换策略化"的定向治理。

但审查确认了 **1 类必须优先修复（P0）的元层风险** 与 **7 个 P1 结构热点**：

1. **【P0】GodClass 门禁本身存在结构性盲区**：现有 `GodClassArchitectureTests` 的 G-GOD-4 行预算采用**硬编码 28 类型白名单**，恰好**遗漏了本程序集最大的 8 个类型**（`PdfRegionAssembler` 442 有效行、`DocumentLayoutAnalyzer` 374、`PaddleOcrEngine` 365、`ExcelImporter` 279、`ExcelExporter` 237、`OfficeDocumentDocxGenerator` 218、`PdfExporter` 209、`PageNormalizer` 198）；且该门禁只统计**类型级有效行**，**完全没有方法级行数约束**——而工作流模块早已有独立的方法级行数门禁（`WorkflowStructureArchitectureTests.MaxMethodLines=120` + 只降不升白名单）。结果是：`PdfRegionAssembler.Assemble` 高达 **258 有效行**、`PdfFormatExtractor.FromPdfAsync` **173 行**、`ExcelImporter.TryConvert` **130 行**，全部游离于门禁之外。这是"两套标准并存 + 清单式漏网"的架构腐化，也是本方案最高优先级——因为若无方法级门禁兜底，任何拆分都会在下次迭代重新膨胀。（v1.1 注：知识库切片已有 G-GOD-8「新增类型必须显式登记预算」现成范式，P0 直接对齐，不自创机制，详见 §6 P0-1。）
2. **【P1】三个上帝方法 / 多职责类**：`PdfRegionAssembler.Assemble`（258 行单方法，5 类装配策略 + 巨型 `switch`）、`PdfFormatExtractor.FromPdfAsync`（173 行，生产-消费流水线全塞一个方法）、`PaddleOcrEngine` / `DocumentLayoutAnalyzer`（模型加载 + 像素编解码 + 推理编排 + 标签映射混合）。
3. **【P1】长参数扩散**：`PdfRegionAssembler.Assemble` 10 参 × 3 调用点；`PdfPageOutcome` 9 位置参数 × **16 构造点**（v1.1 修正，含测试 3 处）；`DocumentLayoutAnalyzer.DetectTables` 10 参；`TableOfficialRenderer.TryRender` 8 入参 + 2 `out`。
4. **【P1】同构骨架重复（模块化幻象）**：`PaddleOcrEngine` / `DocumentLayoutAnalyzer` / `PageNormalizer` 各自实现"Lazy 模型懒加载 + 失败原因 + Dispose + SemaphoreSlim 闸门"同一套模板。
5. **【P1】类型转换 if-else 巨链**：`ExcelImporter.TryConvert` 对 19 种目标类型逐一 `if (type==typeof(...))`，130 行，是策略表化的教科书样本。

其余为 P2（可维护性打磨）。**结论：本程序集"底子好、热点集中"，治理投入产出比高，且是未发布窗口一次到位的合适时机。**

### 0.2 决策记录（D）

| 编号 | 决策 | 理由 / 约束 |
| --- | --- | --- |
| D1 | **契约冻结**：`MudAdmin.Api.Contracts` 下所有端口签名（`IDocumentLayoutAnalyzer`/`IDocumentTextExtractor`/`IDocumentDocxGenerator`/`IExcelImporter`/`IExcelExporter`/`IPdfExporter`/`IDocumentRenderer`）**一字不改**；注意 `IDocumentFormatExtractor` **不在 Contracts**（定义在适配器 `Extraction/Formats/` 内），属实现内部接口，同样不改但不受契约层约束 | 契约被 `MudAdmin.Ai`、控制器、ContractTests 共享，爆炸半径大。本次治理只改**实现内部**（`internal` 协作者 / `private` 方法 / `internal` record）。 |
| D2 | **门禁对齐（P0）**：为 Documents 增加"单方法有效行"门禁（复用 `WorkflowStructureArchitectureTests.FindOversizedMethods` 判据），`MaxMethodLines` 先取 **120** 并登记存量超限方法白名单（只降不升）；同时把 G-GOD-4 类型行预算由"清单枚举 28 类型"改为"**扫描 Documents 全量类型 + 白名单登记存量**"，杜绝新增大类型逃逸 | 这是"先建基线、不逼停存量"的克制做法，与 PRD-27 `D9`「先建基线，不擅自改阈值」一致：不一次性把阈值压到让全仓变红，而是登记现值、只降不升。 |
| D3 | **上帝方法拆分范式**：`Assemble` 按"区域语义（`SectionKind`）策略"拆；`FromPdfAsync` 按"生产-消费流水线编排 + 结果归并器"拆；遵循 `backend/AGENTS.md`「工作流引擎纯门面 + 协作者编排」与 PRD-27「薄门面 + 载体对象」经验 | 复用既有已验证的拆分范式，避免另创风格导致结构不连贯。 |
| D4 | **参数对象化**：新增 `internal sealed record` 载体（`RegionAssemblyContext`、`TableDetectionContext`、`PageGeometry`），替代 7~10 参数；`PdfPageOutcome` 由位置参数构造改为**工厂方法**（`TextLayer`/`None`/`EmbeddedImage`/`SkippedForBudget`/`Failed`）保留不可变语义 | 降低 9 位置参数（含 `false, false` 裸 bool）错位风险；载体默认放适配器 `internal`，不进 Contracts。 |
| D5 | **去重同构骨架（收敛版）**：`ConcurrencyGate`（`SemaphoreSlim` 包装）必做，供 `PaddleOcrEngine` / `DocumentLayoutAnalyzer` 复用；`ModelProvider<T>` 仅限「懒加载 + 失败原因 + 幂等 Dispose」最小公共，允许 `DocumentLayoutAnalyzer` 的 `LayoutLoad` 这类聚合 load 自持组合（其三模型为部分失败语义，不强行并入整体失败模型）；图像手写 Bgra 转换统一到既有 `BitmapOps`（`CropTable` 的 Rectifier 路径保留，不并入 `BitmapOps.Crop`） | 三处 `Load*` 结构同构但失败语义不同，抽到最小公共即可覆盖未来新模型；不新增依赖（仅 BCL）。v1.0 的“统一抽象”会过度设计。 |
| D6 | **类型转换策略化**：`ExcelImporter.TryConvert` 改 `IReadOnlyDictionary<Type, Func<string, object>>` 注册表 + enum 特判 + 统一异常收口 | 把 130 行 if 链压到 ~30 行 + 一张表；新增类型只加一行注册，不再改控制流。 |
| D7 | **行为等价优先**：每批以现有 Documents 测试目录 **35 个测试类 / 221 个用例标注**（另含 2 处合规 `Skip.If`）+ 端到端 extractor 测试为等价护栏；**并补** `PdfRegionAssembler`、`ExcelImporter.TryConvert`、`ConcurrencyGate` 及流水线/工厂/表头拆分件的直接单测（当前最大类无直测）；拆分类若已被单测直接引用（如 `MapLabel`）须同步迁移测试引用 | 拆分最大的类若缺直测，等价性无法证明；补测是重构前置条件；测试编译面是拆分的硬约束。 |
| D8 | **不新增第三方包、不改依赖面** | 维持 `InfrastructureBoundaryTests` 白名单（Documents 仅 SharedKernel + Api.Contracts；NPOI/PDFsharp 归 Documents）；全部治理在现有依赖内完成。 |
| D9 | 三批（P0/P1/P2）独立提交、独立 PR；每批单独跑 `./tools/gate.ps1`（Fast）全绿后才进下一批 | 小步、可回滚、可审计。 |

---

## §1 背景与复核证据

### 1.1 项目定位

`MudAdmin.Documents` 是 `backend/AGENTS.md` 架构分层中"**文档能力统一入口**"的适配器程序集（非 Excel 专用）。CSProj 仅引用 `MudAdmin.SharedKernel`、`MudAdmin.Api.Contracts` 两程序集，依赖 NPOI / PDFsharp-MigraDoc / PdfPig / SimdPaddleOCR 系列（PaddleOCR/GPL 类 ONNX 模型随包内置）。对外能力：

- **抽取（Extraction）**：txt/md/csv/json/log/docx/xlsx/pptx/pdf/图片 → 纯文本 + 结构化片段（对话附件 / 知识库索引 / AI 文档读取共用）；
- **导入导出（Excel/Pdf）**：`IExcelImporter` / `IExcelExporter` / `IPdfExporter`（共用 `ExcelColumnAttribute`、字典解析、展示时区、行数闸门）；
- **打印渲染（Print）**：Word 模板填充 + Word/HTML → PDF / DOCX；
- **生成（Generation）**：受控 Markdown → docx。

### 1.2 目录职责盘点

| 目录 | 文件数 | 职责 | 本方案关注度 |
| --- | ---: | --- | --- |
| `Extraction/`（根） | 6 | 门面、分发、结果构建、缓存装饰器、OCR 引擎、乱码检测 | ★★ 引擎多职责 |
| `Extraction/Pdf/` | 10 | 单页处理、OCR 阶梯、版面表格流水线、预算、计数、运行态、印章、区域描述、**区域装配** | ★★★ 装配上帝方法 |
| `Extraction/Layout/` | 10 | 版面分析、页面归一化、阅读序、文字行、位图工具、页码守卫 | ★★★ 版面多职责 |
| `Extraction/Formats/` | 8 | 各格式抽取策略（txt/word/excel/ppt/pdf/图片/注册表） | ★★ Excel 表头混杂 |
| `Extraction/Tables/` | 4 | 表格几何网格、HTML→Text、无线表、官方渲染 | ☆ 正例 |
| `Extraction/Regions/` | 2 | 区域描述端口与适配器 | ☆ 正例 |
| `Print/` | 11 | 打印门面、校验、取值、命名、Word/HTML 渲染、PDF 输出、模板填充、HTML 解析 | ☆ 正例 |
| `Excel/` | 5 | 导入、导出、值格式化、日期格式、列映射 | ★★ 导入 if 链 |
| `Pdf/` | 2 | PDF 导出、字体解析 | ☆ 正例 |
| `Generation/` | 1 | docx 生成 | ☆ 正例 |
| `Common/` | 2 | 导出取值解析、命名 | ☆ 正例 |

### 1.3 复核证据（可复现）

- **规模**：`find backend/framework/MudAdmin.Documents -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*' | wc -l` → 65；`xargs wc -l` 合计 8637 行。按门禁口径 **`CountEffectiveLines`**（剔除块注释与字符串，`GodClassArchitectureTests.cs:1906+`）统计**有效行 6903**（v1.1 注：`EffectiveCodeLines` 为另一套不含块注释剔除的口径，P0-1 统一后不再单独使用）。
- **最大单文件**：`Extraction/Pdf/PdfRegionAssembler.cs`（513 总行 / **442 有效行**）。
- **最大单方法**：`PdfRegionAssembler.cs:18-304` `Assemble(...)` = **258 有效行**、**10 个形参**。
- **次大方法**：`Extraction/Formats/PdfFormatExtractor.cs:29-230` `FromPdfAsync(...)` = **173 有效行**。
- **类型 if 链**：`Excel/ExcelImporter.cs:197-350` `TryConvert(...)` = **130 有效行**，19 个 `if (type == typeof(...))` 分支。
- **长参数构造扩散**：`grep -n "new PdfPageOutcome("` → **16 处**（`PdfPageProcessor` **14** + `ImageFormatExtractor` 1 + `PdfPageRun.Failed` 1；另有测试 `PdfOcrLadderTests` 3 处），每次 9 位置实参。
- **长参数方法调用**：`grep -n "PdfRegionAssembler.Assemble("` → **3 处**（`PdfPageProcessor:59`、`PdfPageProcessor:140`、`ImageFormatExtractor:70`），每次 10 实参。
- **拆分测试编译面**：`DocumentLayoutAnalyzer.MapLabel` / `TitleLevel` / `RelabelFigureTitles` 已被 `PdfLayoutTests.cs:184,197`、`RegionOrdererTests.cs:89` 直接引用，搬移须同步迁移测试（v1.1 新增 AC-5）。
- **单测口径（v1.1 修正）**：Documents 测试目录为 36 个 `.cs`（35 个测试类 + 1 个 helper），用例标注 **221** 个（Fact 206 / Theory 13 / SkippableFact 2）；`PdfRegionAssembler` 与 `ExcelImporter.TryConvert` 无直测，`PaddleOcrEngine`/`DocumentLayoutAnalyzer` 有直测。
- **门禁清单遗漏**：`GodClassArchitectureTests.cs:467-501` G-GOD-4 的 `[InlineData]` 清单共 28 类型，**不含** `PdfRegionAssembler` / `DocumentLayoutAnalyzer` / `PaddleOcrEngine` / `ExcelImporter` / `ExcelExporter` / `OfficeDocumentDocxGenerator` / `PdfExporter` / `PageNormalizer`。
- **类型级统计口径**：`GodClassArchitectureTests.cs:1747-1764` `EffectiveCodeLines` 只对"文件名归属该类型"的整文件计有效行，**无方法级切片**。
- **工作流已有方法级门禁**：`WorkflowStructureArchitectureTests.cs:143-264` `MaxMethodLines=120` + `MethodLengthWhitelist` 只减不增 + `FindOversizedMethods`。Documents **无对等门禁**。

---

## §2 问题清单与分级

> 编号规则：`GC`=上帝类，`MM`=模块化幻象，`NA`=无架构意识（长参数），`CB`=代码膨胀，`AC`=架构腐化。等级：P0 必修 / P1 应修 / P2 可修。行号区间为源文件行，括号内"有效行"按门禁同口径。

### 2.1 上帝类（GC）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| GC-1 | `Extraction/Pdf/PdfRegionAssembler.cs:18-304` `Assemble(...)`（258 有效行 / 10 参）；方法内 ①表格装配 `45-118`、②印章去重 `126-143`、③图注吸附 `145-187`、④主脊顺序 + 巨型 `switch` `189-273`（`HeaderFooter/PageNumber/Table/Figure/Seal/Title/default` 6+ 分支）、⑤孤儿兜底 + 质量指标 `275-301` | **上帝方法**：一个方法承载 5 类互不相关的装配策略，分支 40+，嵌套最深 4 层（`foreach`→`if`→`switch`→`if`）。虽已拆多个 `static` 辅助（`SpansInRegion`/`WithConfidence`/`WithOutputPoint`…），但主方法仍过载。 | **P1** |
| GC-2 | `Extraction/Layout/DocumentLayoutAnalyzer.cs`（452 总行 / 374 有效行）：模型生命周期 `LoadModels`/`_load`/`Dispose` `371-421`、并发闸门 `27-40`、区域检测 `Detect` `76-124`、表格检测 `DetectTables` `134-202`、图像裁剪 `CropTable`（含 `Marshal.Copy` 非托管内存）`209-248`、分类 `ClassifyTable`、网格构建 `BuildTable`、标签映射 `MapLabel`/`TitleLevel`/`RelabelFigureTitles` `315-362` | **多职责类**：把"模型注册表 + 图像裁剪工具 + 版面推理 + 标签映射"四类职责挤在一个类。 | **P1** |
| GC-3 | `Extraction/PaddleOcrEngine.cs`（434 总行 / 365 有效行）：模型加载 `LoadEngine`/`LoadSeal`/`BuildSet`/`ReadAll` `268-388`、解码缩放 `Decode` `123-152`、并发闸门、文本/印章识别 `67-240`、行归一化 `ExtractLines`、档位映射 `BuildOptions`/`BuildDetector`/`MapBackend` `313-359` | **多职责类**：模型生命周期 + 像素编解码 + 推理编排混合；`BuildOptions` `313-341` 两个分支仅 `RecBatchLines` 一行差异却整段重复 ~14 行。 | **P1** |
| GC-4 | `Extraction/Formats/PdfFormatExtractor.cs:29-230` `FromPdfAsync(...)`（173 有效行）：PDF 打开 + 页范围 + `Channel` 生产/消费双 `Task.Run` + 预算 + 渲染失败补齐 + 有序归并 + 可读页统计 + 跨页合并 + 日志 + 失败/成功结果 | **上帝方法**：一个方法同时是"并发流水线调度器 + 结果归并器 + 诊断构建器"。 | **P1** |
| GC-5 | `Extraction/Pdf/PdfPageProcessor.cs:23-154` `ProcessRenderedPageAsync`（112 有效行，6 个编号阶段内联 + 乱码分支 + 超时/预算分支） | **局部上帝方法**：已拆 `SkipForBudget`/`TimeoutFallback`，可读性尚可，故降 P2。 | P2 |

### 2.2 模块化幻象（MM）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| MM-1 | `PaddleOcrEngine.cs:31-45`（`_load`/`_seal` 两个 `Lazy` + `_gate`）、`390-401` `Dispose`；`DocumentLayoutAnalyzer.cs:27-40`（`_load` + `_gate`）、`411-421` `Dispose`；`PageNormalizer.cs:21-25`（`_orientation`/`_unwarp` 两个 `Lazy`）、`189-221` `Load*` | **同构骨架三份**：三个类各写一遍"`Lazy<T>` 懒加载 + 失败原因字符串 + 幂等 Dispose"，`LoadOrientation`/`LoadUnwarp`/`LoadEngine`/`LoadSeal`/`LoadModels` 结构完全同构（`try OpenRead→new→catch 记原因`）。看似三个类型，实为同一职责重复，未抽 `ModelProvider<T>`。 | **P1** |
| MM-2 | `PdfPageProcessor.cs` **14** 处 + `ImageFormatExtractor.cs:77` + `PdfPageRun.cs:11-12`（`Failed`）共 **16 处** `new PdfPageOutcome(pageNumber, "…", [], n, elapsed, reason, false, false, tally)`（另有测试 `PdfOcrLadderTests` 3 处） | **载体幻象**：`PdfPageOutcome` 表面封装了"单页结果"，但构造点扩散到 16 处、且两个裸 `bool`（Timeout/Corrupted）极易错位；封装名存实亡。归入 NA-2。 | **P1** |
| MM-3（正例） | `PdfOcrLadder` / `PdfLayoutTablePipeline` / `PdfExtractionBudget` / `PdfPageTally` / `PdfPageRun` / `PdfSealRecognizer` / `PdfRegionSemanticDescriber` 均单一职责；`Print/` 全子域门面 + 纯函数 + 渲染器分离；`Tables/` 四件套职责分明 | **真实拆分**：可作为 P0/P1 重构的**范式参照，不需治理**。 | — |

### 2.3 无架构意识（长参数 / 跨模块数据长参数传递）（NA）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| NA-1 | `PdfRegionAssembler.cs:18-21` `Assemble` 10 参（`pageText, spans, layout, normalized, pageNumber, pageImage, limits, sealTexts, tally, regionDescriptions`），调用点 `PdfPageProcessor.cs:59`、`:140`、`ImageFormatExtractor.cs:70` 各拼 10 实参 | 跨方法传递整页上下文，漏传/错位风险高；应封 `RegionAssemblyContext`。 | **P1** |
| NA-2 | `PdfPageRun.cs:8-9` `PdfPageOutcome` 9 位置参数；`PdfPageProcessor.cs` **14** 处 + `ImageFormatExtractor.cs:77` + `PdfPageRun.cs:11-12` 共 **16 处**构造 | 两个尾部裸 `bool` 无语义；应改工厂方法（`TextLayer`/`None`/`EmbeddedImage`/`SkippedForBudget`/`Failed`）。 | **P1** |
| NA-3 | `DocumentLayoutAnalyzer.cs:134-137` `DetectTables(...)` 10 参（`load, pixels, bitmap, regions, rawRegions, ptPerPixel, deformation, pageNumber, notes, ct`） | 像素/位图/形变/备注等上下文与逻辑参数混杂；应封 `TableDetectionContext`。 | **P1** |
| NA-4 | `Extraction/Tables/TableOfficialRenderer.cs:21-23` `TryRender(table, spans, pageWidthPt, pageHeightPt, pixelWidth, pixelHeight, out html, out text)` = 8 入参 + 2 `out` | 4 个页面几何参数（`pageWidthPt/pageHeightPt/pixelWidth/pixelHeight`）应封 `PageGeometry` 对象。 | **P1** |
| NA-5 | `PdfSealRecognizer.cs:43-45` `AppendWholePageSealAsync(...)` **7 参**（v1.1 修正，非 8）；`PdfRegionSemanticDescriber.cs:18-20` `DescribeAsync` 6 参 | 调用点少、尚可读；可随批次顺带收敛。 | P2 |

### 2.4 代码膨胀（CB）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| CB-1 | `Excel/ExcelImporter.cs:197-350` `TryConvert`（130 有效行）对 19 类型（string/enum/bool/DateTime/DateOnly/TimeOnly/TimeSpan/Guid/int/uint/long/ulong/short/ushort/byte/sbyte/decimal/double/float）逐一 `if (type==typeof(X)) { value = X.Parse(...); return true; }` | 巨型 if-else 类型链；**完美适合策略表** `IReadOnlyDictionary<Type, Func<string,object>>`（enum 特判 + 统一异常），可压至 ~30 行。 | **P1** |
| CB-2 | `Extraction/Formats/ExcelFormatExtractor.cs:84-155` `AppendExcelSheet`（66 有效行）用 `ref int totalChars, ref bool truncated` 传可变状态；表头启发式 `HasComplexHeader`/`DetectHeaderRows`/`RowLooksLikeHeader`/`LooksLikeHeader`/`LooksLikeData`/`BuildHierarchicalHeaders` 与"格式抽取"耦合同类 | `ref` 可变状态 + 独立算法（表头识别）内嵌；应抽 `ExcelHeaderDetector` + `ExtractionAccumulator` 对象。 | P2 |
| CB-3 | `PaddleOcrEngine.cs:313-341` `BuildOptions`：两个分支仅 `RecBatchLines` 差异，重复 ~14 行对象初始化 | 可用"先构造公共部分 → 条件赋 `RecBatchLines`"或 `with` 消除重复。 | P2 |
| CB-4 | `PdfFormatExtractor.cs:65-176` producer/worker 双 `Task.Run` + 嵌套 `try/catch` + `lock(renderedPages)` | 控制流复杂、认知负担高；与 GC-4 同源，抽 `PdfPagePipeline` 后自然消除。 | **P1**（随 GC-4） |

### 2.5 架构腐化（AC）

| 编号 | 证据（文件:行） | 判定 | 等级 |
| --- | --- | --- | --- |
| AC-1 | `GodClassArchitectureTests.cs:467-501`（G-GOD-4 行预算清单 28 类型，遗漏本程序集最大 8 类型）；`:1747-1764`（`EffectiveCodeLines` 只算类型级、无方法级）；对照 `WorkflowStructureArchitectureTests.cs:143-264`（工作流已有 `MaxMethodLines=120` 方法级门禁 + 只降不升白名单） | **门禁元层缺口**：① 清单式行预算 → 新增大类型只要不登记就逃逸；② Documents 无方法级门禁，而工作流有 → **同仓两套标准**，`Assemble`(258)/`FromPdfAsync`(173)/`TryConvert`(130) 三个超长方法无处拦截。破坏"拆分形态与后端总则一致"的结构连贯性。 | **P0** |
| AC-2 | 同 MM-1：三份同构模型加载骨架 | **重复实现**：新增 OCR/版面/方向模型需同步改三处 `Load*`，未来易漂移。 | P1（与 MM-1 合并） |
| AC-3 | 图像操作多处并存：`DocumentLayoutAnalyzer.CropTable`（SkiaSharp Rectifier 裁剪+缩放，`209-248`）、`PaddleOcrEngine.Decode`（`123-152`）、`BitmapOps`（`Decode/ToOpaqueBgra/RotateClockwise/Crop/EncodePng`） | **部分收口**（v1.1 修正）：`BitmapOps.Crop`（bbox 裁剪）已存在且被 `PdfRegionSemanticDescriber` 使用；真正未收口的是 `PaddleOcrEngine.RecognizeTextCoreAsync:158-168` 手写 Canvas 转 Bgra8888，而 `CropTable` 的 Rectifier 矫正路径语义不同，不强行并入 `Crop`。 | P2 |
| AC-4（正例） | `Api.Contracts.Documents/IDocumentLayoutAnalyzer.cs`（光栅入/结构出，注释明确"渲染是渲染端口唯一职责"）；`InfrastructureBoundaryTests.cs:38`（Documents 仅 SharedKernel+Api.Contracts）、`:66-67`（NPOI/PDFsharp 归 Documents）；`DocumentsServiceCollectionExtensions.cs` 全程 `RemoveAll` 覆盖 Null 兜底 | **分层与端口健康**：依赖方向正确、无越界、DI 治理合规、端口符合 ISP。**不需治理**，是对象化/接口化的正面参照。 | — |
| AC-5 | `DocumentLayoutAnalyzer.MapLabel:315` / `TitleLevel:332` / `RelabelFigureTitles:338` 为 `internal static`，已被 `PdfLayoutTests.cs:184,197`、`RegionOrdererTests.cs:89` 直接引用；`PdfPageOutcome` 构造点含测试 3 处 | **测试编译面**：拆分/工厂化必须同步迁移测试引用，否则测试工程编译红。v1.0 未提及，v1.1 补。 | **P1**（随 P1-2/P1-6） |

### 2.6 分级汇总

| 等级 | 条目 | 目标落地批次 |
| --- | --- | --- |
| **P0**（1） | AC-1（门禁元层缺口：方法级门禁缺失 + 行预算清单遗漏） | 第一批 |
| **P1**（8） | GC-1、GC-2、GC-3、GC-4(+CB-4)、MM-1(+AC-2)、NA-1/NA-2/NA-3/NA-4、CB-1、AC-5 | 第二批（可分 2~3 个 PR） |
| **P2**（5） | GC-5、CB-2、CB-3、AC-3、NA-5 | 第三批 |

> 说明：P0 先行，因为门禁是后续所有拆分的"防回潮护栏"；P1 的拆分若先于门禁落地，则新增的协作者同样缺乏方法级约束，下次迭代仍会膨胀。

---

## §3 目标与非目标

### 3.1 目标

1. **门禁对齐（P0）**：Documents 拥有与工作流对等的"单方法有效行"门禁；类型行预算从"清单枚举"改为"全量扫描 + 白名单登记存量"，新增大类型不再逃逸。
2. **上帝方法拆分**：`Assemble` 258 行 → 按 `SectionKind` 策略分派的薄装配器；`FromPdfAsync` 173 行 → 流水线编排 + 归并器；`DetectTables`/`TryConvert` 控制流化简。
3. **参数对象化**：`Assemble` 10 参 → `RegionAssemblyContext`；`PdfPageOutcome` 9 参 → 工厂方法；`DetectTables` 10 参 → `TableDetectionContext`；`TryRender` 8 参 → `PageGeometry`。
4. **去重同构骨架**：`ConcurrencyGate` 统一同构闸门，`OcrModelRegistry` / `LayoutModelRegistry` 各自承接模型生命周期；`BuildOptions` 去重；图像操作归一 `BitmapOps`。（v1.1 实施判定：`ModelProvider<T>` 形状不合、强抽反增分支，**不引入**。）
5. **行为等价**：以现有 Documents 测试目录 **35 个测试类 / 221 个用例标注** + 端到端用例为护栏，并补 `PdfRegionAssembler` / `ExcelImporter.TryConvert` / `ConcurrencyGate` / `PdfPagePipeline` / `PdfOutcomeMerger` / `PdfPageOutcome` / `ExcelHeaderDetector` 直测；拆分前对样例 PDF/Excel 录「黄金输出快照」，重构后逐字对比；**零对外契约变更**。

### 3.2 非目标

- ❌ 不改 `MudAdmin.Api.Contracts` 任何端口签名（D1）。
- ❌ 不改 OCR / 版面 / 表格识别算法本身、不换模型、不改预算常量语义（`UnwarpReserve` 等时序阈值不变）。
- ❌ 不改任何 HTTP 接口、OpenAPI 分组、权限码、配置键、种子数据、DB 表结构。
- ❌ 不新增第三方包、不改变程序集依赖面（`InfrastructureBoundaryTests` 白名单不动）。
- ❌ 不优化无关 warning / 格式，不做无关重构扩大 diff（遵循 AGENTS「不要顺手修无关 warning」）。
- ❌ 不自创风格：新增代码遵守注释位置预算 / G-1 / G-2 与 `[LoggerMessage]` 日志硬约束；搬移日志不得改为手写 `LogXxx`。
- ❌ 不在 P0 一次性收紧到让其他模块变红；只登记 Documents 存量基线，只降不升。

---

## §4 架构能力盘点与总体方案

### 4.1 已有良好结构（保留并复用）

| 结构 | 现状 | 复用方式 |
| --- | --- | --- |
| PDF 抽取协作群（7 类） | 单一职责、协作链清晰 | **P1 拆分的范式参照**（`PdfPageProcessor` 委派 `PdfLayoutTablePipeline`/`PdfOcrLadder`/`PdfSealRecognizer`） |
| Print 子域（门面 + 纯函数 + 渲染器） | 干净分层 | 保持，`PrintDocumentRenderer` 作"薄门面"样板 |
| `TableGeometryGrid` / `TableHtmlText` / `TableOfficialRenderer` / `TableWirelessText` | 唯一职责来源 | 保持；`TableOfficialRenderer` 仅参数对象化 |
| `DocumentResultBuilder` / `CrossPageSectionMerger` / `HeadingGuards` / `PdfTextLines` 等纯函数 | 无状态算法件（G-GOD-6 已强制保留） | 保持不动 |
| Contracts 端口（ISP） | 光栅入/结构出、策略接口（`IDocumentFormatExtractor` 实际在适配器内） | **对象化/接口化正面参照**，不改 |
| G-GOD-1/2/3/6 门禁（构造依赖/服务定位/门面/辅助保留） | 已生效 | 继续作为护栏 |
| 工作流 `MaxMethodLines=120` 方法级门禁、PRD-27 治理经验 | 已验证范式 | **P0 直接对齐/借鉴** |

### 4.2 目标组件结构（治理后）

```
Extraction/Pdf/
  PdfRegionAssembler              （薄装配：按 SectionKind 分派）
    ├── RegionAssemblyContext     （record，替代 10 参）
    ├── TableSectionAssembler     （①表格：官方 Merge/无线回退/降级）
    ├── SealSectionAssembler      （②印章去重定位）
    ├── FigureCaptionBinder       （③图注吸附）
    └── SectionOrderEmitter       （④主脊顺序 + HeaderFooter/PageNumber 守卫）
  PdfFormatExtractor
    ├── PdfPagePipeline           （producer/worker Channel 编排）
    └── PdfOutcomeMerger          （有序归并 + 可读页统计 + 截断判定）
  PdfPageOutcome                  （工厂方法：TextLayer/None/EmbeddedImage/SkippedForBudget/Failed）
Extraction/Layout/
  DocumentLayoutAnalyzer          （薄：编排 Detect；构造签名不变）
    ├── LayoutModelRegistry       （聚合 LayoutLoad：三模型部分失败语义自持）
    ├── LayoutLabelMapper         （MapLabel/TitleLevel/RelabelFigureTitles；测试引用同步迁移）
    └── TableDetector             （DetectTables/BuildTable/CropTable + TableDetectionContext）
Extraction/
  PaddleOcrEngine                 （薄：编排）
    └── （解码统一走 BitmapOps；RecognizeTextCoreAsync 手写 Bgra 转换消除）
  ConcurrencyGate                 （通用件：OCR/Layout 闸门复用）
  ModelProvider<T>                （可选最小公共：懒加载 + 失败原因 + 幂等 Dispose；v1.1 判定不引入）
Excel/
  ExcelImporter                   （编排）
    └── CellTypeConverter         （类型转换策略表，替代 TryConvert if 链）
  ExcelFormatExtractor
    └── ExcelHeaderDetector       （表头启发式算法 + ExtractionAccumulator）
Tables/
  TableOfficialRenderer.TryRender(PageGeometry, ...)   （几何对象化）
```

> 可见性约定：被 `public` 类型（`PaddleOcrEngine`/`DocumentLayoutAnalyzer`）**构造注入**的协作者必须 `public`（`CS0051`，参考 PRD-27 P1-1）；仅在内部 `new` 或作为 `internal` 类型的协作者保持 `internal sealed`。`ConcurrencyGate` 以字段内部 `new` 方式使用，避免提升可见性。`LayoutLabelMapper` 为 `internal static`，需同步把 `PdfLayoutTests`/`RegionOrdererTests` 的引用改为新类型（AC-5）。

### 4.3 治理原则

1. **契约冻结**：改动限于实现程序集内部（`internal`/`private`），`Api.Contracts` 零变更。
2. **行为等价优先**：每次拆分以现有单测 + 端到端抽取用例为绿灯基线，先等价后优化；补测先行。
3. **门禁驱动**：每批 `dotnet build MudAdmin.slnx` 0 error + `./tools/gate.ps1`（Fast）全绿；触及门禁时跑 `tests/MudAdmin.ArchTests`。
4. **只降不升**：方法级 / 类型级预算仅登记存量基线，不做阈值放宽。
5. **不扩面**：不为拆而拆；若某方法拆分净收益为负（如 `PdfPageProcessor` 6 阶段已足够清晰），保持现状仅做参数对象化。

---

## §5 数据与契约变更

| 变更面 | 结论 | 说明 |
| --- | --- | --- |
| HTTP / OpenAPI | **无** | 不新增/修改控制器动作；OpenAPI 分组覆盖不变，`ContractTests` 基线零 diff。 |
| `Api.Contracts.Documents` 端口签名 | **无** | 全部端口签名冻结（D1）。 |
| 新增内部类型 | 有（默认 `internal`，不进契约） | `RegionAssemblyContext`、`TableDetectionContext`、`PageGeometry`、`PdfPagePipeline`、`PdfOutcomeMerger`、`TableSectionAssembler`/`SealSectionAssembler`/`FigureCaptionBinder`/`SectionOrderEmitter`、`LayoutModelRegistry`/`LayoutLabelMapper`/`TableDetector`、`OcrModelRegistry`、`ConcurrencyGate`、`CellTypeConverter`、`ExcelHeaderDetector`/`ExtractionAccumulator`。被公共类型构造注入者按 `CS0051` 提升为 `public sealed`。 |
| `PdfPageOutcome`（`internal sealed record`） | **构造方式变更**（位置参数 → 工厂方法） | 属实现内部类型，非契约；不可变语义、字段集不变。 |
| 配置键（`config.manifest.json`） | **无** | 不新增/删除配置键。 |
| 数据库 Schema / 种子 | **无** | 不触碰。 |
| 依赖面 / 包版本 | **无** | 不新增包；`Directory.Packages.props` 不动。 |
| 权限码 / 菜单 / i18n | **无** | 纯后端内部治理。 |
| 测试工程 | 有 | 新增 `PdfRegionAssemblerTests`、`CellTypeConverterTests`、`ConcurrencyGateTests`、`PdfPagePipelineTests`、`PdfOutcomeMergerTests`、`PdfPageOutcomeTests`、`ExcelHeaderDetectorTests`、门禁金丝雀；扩展现有端到端抽取用例。 |

> 结论：**本方案是"零对外契约变更"的内部架构治理**，可用现有测试套件 + 补齐的直测回归兜底，无需前端/契约夹具同步。

---

## §6 详细修复方案

### 第一批（P0）：门禁对齐（AC-1）

#### P0-1 为 Documents 补齐"方法级有效行"门禁 + 类型行预算全量扫描

- **现状**：
  - `GodClassArchitectureTests` G-GOD-4 用硬编码 28 类型 `[InlineData]` 做类型行预算，遗漏本程序集最大 8 类型；
  - `EffectiveCodeLines`（L1747-1764）仅统计类型级整文件有效行、无方法级切片，且不剔除块注释/字符串，与 `CountEffectiveLines`（L1906+）是**两套口径**；
  - 工作流模块已有 `WorkflowStructureArchitectureTests` 的 `MaxMethodLines=120` + `MethodLengthWhitelist`（只减不增）+ `FindOversizedMethodsInSource`，Documents 无对等物；
  - 知识库切片已有 **G-GOD-8**（L1017-1033）「切片内每个类型必须显式登记预算，未登记即红」的现成范式。
- **目标**：
  1. **统一口径**：`EffectiveCodeLines` 改为委托 `CountEffectiveLines`（剔除空行、整行注释与块注释），消除两套统计；`FindOversizedMethodsInSource` 系列由 `private` 提升为 ArchTests 共享件 `MethodLengthScan`（供工作流与文档模块共用，避免复制）。
  2. **方法级门禁**：新增 `DocumentsMaxMethodLines = 120` + `DocumentsMethodLengthWhitelist`（键 `文件相对路径#方法名`，值=登记时有效行，只降不升；降到 ≤120 强制移除；白名单项不存在强制清理）。**已落地实测登记**：`PdfRegionAssembler.cs#Assemble=259`、`PdfFormatExtractor.cs#FromPdfAsync=174`、`ExcelImporter.cs#TryConvert=131`（§1.3 复核期的 258/173/130 为另一套“非空且非 //”口径，差 1 行属同一量级；门禁统一采用 `CountEffectiveLines` 后的实测值，下同）。
  3. **类型级门禁**：把 G-GOD-4 的 28 条 `[InlineData]` 迁入手册式 `DocumentsTypeBudgets` 字典（保留各自更紧的预算值），并新增 **G-GOD-8 同构用例**「Documents 新增类型必须显式登记预算」：`DocumentsSourceFiles()` 全量推导类型名（同名 partial 合并），**未登记即红**；默认预算 350，8 大类型登记现值（442/374/365/279/237/218/209/198），随 P1 拆分逐步下调。
  4. **金丝雀自证**：方法级（131 行方法命中 / 合规不误报）+ 类型级（未登记类型命中 / 已登记不误报）各一对。
- **实施步骤**：
  1. 统一 `EffectiveCodeLines` 口径并提升方法解析为共享件；
  2. 全量扫描 Documents，生成 `DocumentsTypeBudgets` 初始表 + `DocumentsMethodLengthWhitelist` 初始表（实测值）；
  3. 新增/改造用例：`文档模块单类型有效代码行不超过预算`（遍历字典 + 全量推导）、`文档模块新增类型必须显式登记预算`、`文档模块单方法有效行数不超过上限且白名单只减不增`，以及金丝雀；
  4. 先在 `master` 基线跑一次，确认除已登记项外无新增红。
- **涉及文件**：`tests/MudAdmin.ArchTests/SourceHygiene/GodClassArchitectureTests.cs`、`tests/MudAdmin.ArchTests/ArchScanSupport.cs`（共享判据）、视情况 `Workflow/WorkflowStructureArchitectureTests.cs`（改为调用共享件）。
- **验收断言**：`dotnet test tests/MudAdmin.ArchTests` 全绿（基线 292 + 新增）；故意临时给 `PdfRegionAssembler` 加 10 行 → 门禁红（人工验证后还原）；新增一个未登记类型文件 → 门禁红（人工验证后还原）。
- **风险**：低。仅测试工程改动，不影响生产代码；先建基线不逼停存量。

### 第二批（P1）：上帝方法拆分 + 参数对象化 + 去重

#### P1-1 `PdfRegionAssembler.Assemble` 按区域语义策略化 + `RegionAssemblyContext`（GC-1 / NA-1）

> **实施状态：已完成（2026-12-19）**。新增 5 个 `internal` 类型（`RegionAssemblyContext`/`RegionAssemblyDraft`、`TableSectionAssembler`、`SealSectionAssembler`、`FigureCaptionBinder`、`SectionOrderEmitter`）均已登记行预算；`PdfRegionAssembler` 预算更新为实测 221；原 `Assemble` 白名单项已移除；`Assemble` 变薄编排后远低于上限 120。`PdfRegionAssemblerTests` 30 例（net10+net11）全绿，`PdfLayoutTests`/`DocumentTextExtractorSectionsTests` 零 diff，`./tools/gate.ps1`（Fast）全绿。

- **现状**：`Assemble` 258 行 / 10 参，顺序执行①表格②印章③图注④主脊 switch⑤孤儿五段；调用点 3 处各拼 10 实参。
- **目标**：
  - 新增 `internal sealed record RegionAssemblyContext(string PageText, IReadOnlyList<TextSpan> Spans, DocumentLayoutPage? Layout, DocumentNormalizedPage? Normalized, int PageNumber, DocumentPageImage PageImage, DocumentExtractionLimits Limits, IReadOnlyDictionary<int,string> SealTexts, PdfPageTally Tally, Dictionary<DocumentLayoutRegion,string>? RegionDescriptions)`；`Assemble(ctx)` 单参。
  - 拆 4 个协作者（`internal static`，无状态）：`TableSectionAssembler`（①表格，含 `TableOfficialRenderer`/`TableWirelessText`/降级）、`SealSectionAssembler`（②印章）、`FigureCaptionBinder`（③图注）、`SectionOrderEmitter`（④主脊 + ⑤孤儿 + `HeaderFooter`/`PageNumber` 守卫）。`Assemble` 保留为**薄编排**（~30 行），按 `region.Kind` 分派。
  - `switch (region.Kind)` 的 6+ 分支改为"`SectionKind → 产出器`"策略表或 `switch` 委派到各产出器方法（每个方法 ≤20 行），消除单方法巨型 switch。
- **实施步骤**：先抽 `RegionAssemblyContext`（纯提取构造，零行为变化）→ 抽 `TableSectionAssembler`（最大块，先做）→ `SealSectionAssembler`/`FigureCaptionBinder` → `SectionOrderEmitter`。每步跑 `PdfLayoutTests` / `DocumentTextExtractorSectionsTests` 等价。
- **涉及文件**：`Extraction/Pdf/PdfRegionAssembler.cs`、新增 4 协作者 + `RegionAssemblyContext`、`PdfPageProcessor.cs`、`ImageFormatExtractor.cs`（调用点改传 `ctx`）。
- **验收断言**：新增 `PdfRegionAssemblerTests`（表格有线/无线/降级、印章去重、图注吸附、页眉页脚丢弃、页码守卫、孤儿兜底、Kind 映射 8 组）；既有 `PdfLayoutTests` 零 diff 全绿；`Assemble` 有效行 ≤120。
- **风险**：中。`Assemble` 无直测是最大风险 → **必须先补 `PdfRegionAssemblerTests` 再拆**（D7）。坐标逆映射/图注吸附等细节须以现有端到端用例为黄金样本。

#### P1-2 `DocumentLayoutAnalyzer` 职责拆分 + `TableDetectionContext`（GC-2 / NA-3）

> **实施状态：已完成（2026-12-19）**。`LayoutLabelMapper`（标签映射纯函数）、`TableDetector` + `TableDetectionContext`（含 `LayoutLoad` 提升为顶层内部类型）已落地；`DocumentLayoutAnalyzer` 降至 163 有效行，`DetectTables` 10 参方法消失；测试引用已迁至新类型，`PdfLayoutTests`/`RegionOrdererTests` 零 diff。`LayoutModelRegistry` 按方案步骤④并入 P1-5。

- **现状**：`DocumentLayoutAnalyzer` 374 有效行，混合模型注册/图像裁剪/推理/标签映射；`DetectTables` 10 参。
- **目标**：
  - `LayoutModelRegistry`：承接 `LoadModels` + `Lazy<LayoutLoad>` + `Dispose`；**保持 `LayoutLoad` 聚合三个模型的部分失败语义**（layout 失败→整体不可用；table/classifier 失败→仅降级），可选用 P1-5 的最小公共件组合，不强行套「整体失败」模型。
  - `LayoutLabelMapper`（`internal static`）：`MapLabel`/`TitleLevel`/`RelabelFigureTitles`/`CenterDistance`。
  - `TableDetector`：承接 `DetectTables`/`CropTable`/`ClassifyTable`/`BuildTable`；入参改 `TableDetectionContext(ReadOnlySpan<byte> Pixels, SKBitmap Bitmap, PaddleOcrLayoutRegion[] RawRegions, double PtPerPixel, PaddleOcrPageDeformation? Deformation, List<string> Notes)`。
  - `DocumentLayoutAnalyzer` 保留 `AnalyzeAsync`/`Detect` 薄编排 + `IsAvailable`/`UnavailableReason`，构造签名不变。
- **可见性**：`DocumentLayoutAnalyzer` 为 `public sealed`，若协作者经其构造注入，须 `public sealed`（`CS0051`）；更优做法是协作者在其内部 `new`，`DocumentLayoutAnalyzer` 构造签名不变，避免影响 DI。
- **实施步骤**：① `LayoutLabelMapper`（纯静态、零风险）→ ② **同步迁移测试引用**（`PdfLayoutTests.cs:184,197`、`RegionOrdererTests.cs:89` 改为 `LayoutLabelMapper.MapLabel/RelabelFigureTitles`，AC-5）→ ③ `TableDetector`（含上下文对象）→ ④ `LayoutModelRegistry`（并入 P1-5）。
- **涉及文件**：`Extraction/Layout/DocumentLayoutAnalyzer.cs`、新增 `LayoutLabelMapper`/`TableDetector`/`TableDetectionContext`、`tests/MudAdmin.UnitTests/Documents/Extraction/PdfLayoutTests.cs`、`.../Layout/RegionOrdererTests.cs`。
- **验收断言**：`PdfLayoutTests` 与版面/表格相关端到端用例全绿；`MapLabel` 25 类映射、`RelabelFigureTitles` 表注改判补直测；测试工程编译通过；样例 PDF 版面输出与重构前黄金快照逐字一致。
- **风险**：中。裁剪含非托管内存（`Marshal.Copy`），搬移时保持内存所有权/释放语义不变；测试引用漏迁会直接编译红（AC-5）。

#### P1-3 `PaddleOcrEngine` 职责拆分 + `BuildOptions` 去重（GC-3 / CB-3）

> **实施状态：已完成（2026-12-19）**。`OcrModelRegistry`（`LoadEngine`/`LoadSeal`/`BuildSet`/`ReadAll` + 双 `Lazy` + 幂等 `Dispose`，`EngineLoaded`/`EngineLoadFailed`/`SealLoadFailed` 日志随之迁入）落地；按目标尺寸解码收口到 `BitmapOps.Decode(SKCodec,int,int)`。`PaddleOcrEngine` 降至 201 有效行、`BitmapOps` 116。`BuildOptions` 因 `RecBatchLines` 是 init-only 且 `PaddleOcrOptions` 已 `sealed`，无法“先构造公共对象再补写”，条件只能落在初始化器；公共值已单点抽取，`RecBatchLines=0` 保持未显式设置语义由直测（组件私有显式标记 + 默认值）锁死。`PaddleOcrEngineTests` 13 例全绿，`Documents` 单测与 ArchTests 268 全绿，`./tools/gate.ps1`（Fast）全绿。

- **现状**：365 有效行；`BuildOptions` 两分支仅 `RecBatchLines` 差异却重复 ~14 行。
- **目标**：
  - `OcrModelRegistry`（P1-5 判定不套 `ModelProvider<T>`，自持 `EngineLoad`/`SealLoad` 聚合）：承接 `LoadEngine`/`LoadSeal`/`BuildSet`/`ReadAll` + `Dispose`。
  - 解码统一走 `BitmapOps`（P2-3 一并处理 `Decode`）。
  - `BuildOptions`：先构造公共 `PaddleOcrOptions`（`LineWorkerCount`/`DetIntraOpThreads`/`PreprocessWorkerCount`/`SpaceGapRatio`/`Detector`/`Classifier`/`Recognizer`），仅当 `RecBatchLines > 0` 时再赋该字段；消除双份对象初始化。
- **实施步骤**：先去重 `BuildOptions`（纯函数等价，最小风险）→ 抽 `OcrModelRegistry` → 解码迁 `BitmapOps`。
- **涉及文件**：`Extraction/PaddleOcrEngine.cs`、新增 `OcrModelRegistry`、`Extraction/Layout/BitmapOps.cs`。
- **验收断言**：`PaddleOcrEngineTests` 全绿（含档位→选项映射、引擎不可用降级、像素超限缩放）；`BuildOptions` 直测断言三档位 `RecBatchLines` 行为不变。
- **风险**：低-中。`RecBatchLines=0` 不赋值语义有注释约束（"显式 0 被组件拒绝"），去重后必须保留该分支语义。

#### P1-4 `PdfFormatExtractor.FromPdfAsync` 抽流水线 + 归并器（GC-4 / CB-4）

> **实施状态：已完成（2026-12-19）**。`PdfPagePipeline`（打开文档 → 页范围 → Channel 生产/worker 消费 → 渲染缺失页主线程补齐，产出 `PdfPipelineRun`）与 `PdfOutcomeMerger`（按页号有序归并 → 字符截断判定 → 可读页统计 → 跨页合并 → 诊断/日志/结果构建）落地；`FromPdfAsync` 降为薄编排（30 有效行），白名单项 `FromPdfAsync=174` 已摘除。新增 `PdfPagePipelineTests`（单页/多页并发页序/渲染缺失补齐/页数上限截断）与 `PdfOutcomeMergerTests`（截断点与取消信号、引擎不可用/预算耗尽失败分类）；`DocumentTextExtractorPipelineTests`/`PdfParsingEnhancementTests` 零 diff，`./tools/gate.ps1`（Fast）全绿。

- **现状**：`FromPdfAsync` 173 行，producer/worker Channel + 归并 + 诊断全塞一个方法。
- **目标**：
  - `PdfPagePipeline`：承接"打开文档→页范围→Channel 生产（`RenderPagesAsync`）→N worker 消费（`ProcessRenderedPageAsync`）→渲染失败页补齐"的并发编排，产出 `PdfPageOutcome?[]` + `renderedPages`。
  - `PdfOutcomeMerger`：承接"按页号有序归并→截断判定（`MaxChars`/`overflowCts`）→可读页统计→跨页合并→诊断/日志/结果构建"。
  - `FromPdfAsync` 保留为薄编排（~40 行）：`pipeline.RunAsync(...)` → `merger.Merge(...)`。
- **实施步骤**：先抽 `PdfOutcomeMerger`（纯归并，先做，端到端最易验证）→ 抽 `PdfPagePipeline`（并发编排）。
- **涉及文件**：`Extraction/Formats/PdfFormatExtractor.cs`、新增 `PdfPagePipeline`/`PdfOutcomeMerger`。
- **验收断言**：`DocumentTextExtractorPipelineTests`/`PdfParsingEnhancementTests` 全绿（顺序、截断点、可读页、跨页合并与串行一致）；新增 `PdfPagePipelineTests`（无页/单页/多页并发顺序/渲染失败补齐）。
- **风险**：中。并发语义（`overflowCts`、`lock(renderedPages)`、按页号归并保序）是核心，必须有等价用例锁死。

#### P1-5 模型加载骨架统一 `ModelProvider<T>` + `ConcurrencyGate`（MM-1 / AC-2）

> **实施状态：已完成（2026-12-19，判定为「仅 `ConcurrencyGate` + `LayoutModelRegistry`」）**。`ConcurrencyGate`（包装 `SemaphoreSlim`，提供 `WaitAsync`/`Release` 与同步 `Run`/异步 `RunAsync` 两族重载，异常/取消路径自动归还额度）落地，替换 `PaddleOcrEngine` 与 `DocumentLayoutAnalyzer` 两处同构闸门；`LayoutModelRegistry` 承接 `Lazy<LayoutLoad>` 与三个模型的释放（P1-2 步骤④），部分失败语义不变，`DocumentLayoutAnalyzer` 降至 103 有效行。新增 `ConcurrencyGateTests` 7 例（并发上限、多档位峰值、异常/取消释放平衡、超额释放拦截、重复 Dispose 安全）。`ModelProvider<T>` 经净收益判定**不引入**：现有 `OcrModelRegistry`（聚合 `EngineLoad` 多模型 + 可用性语义）与 `LayoutModelRegistry`（部分失败语义 + 逐模型释放）形状不同，通用化需为两者各加适配分支，反而增加复杂度（遵循 §4.3-5「不为拆而拆」）。

- **现状**：三处各写 `Lazy<T>` 懒加载 + 失败原因 + `Dispose`；两处各写 `SemaphoreSlim` 闸门（`PaddleOcrEngine._gate:33` / `DocumentLayoutAnalyzer._gate:27`）。
- **目标（v1.1 收敛）**：
  - `ConcurrencyGate`（必做）：`internal sealed class ConcurrencyGate : IDisposable` 包装 `SemaphoreSlim`，提供 `RunAsync`/`WaitAsync(ct)`/`Release`；两处闸门完全同构，抽一次到位。
  - `ModelProvider<T>`（可选最小公共）：仅当确认能覆盖多处时才引入，且只抽「`Lazy` 懒加载 + 失败原因 + 幂等 Dispose」；**允许 `DocumentLayoutAnalyzer` 继续自持 `LayoutLoad`**（部分失败语义），不强求三类统一。
  - 判定标准：若抽完反而增加分支/适配代码，则回退为「仅 `ConcurrencyGate` + 各自保留 `Lazy`」（不为拆而拆，遵循 §4.3-5）。
- **实施步骤**：先实现 `ConcurrencyGate` + 直测 → 替换两处闸门（每次替换跑该类单测）；`ModelProvider<T>` 仅在净收益为正时实施。
- **涉及文件**：新增 `Extraction/ConcurrencyGate.cs`（必要时 `Extraction/ModelProvider.cs`），改 `PaddleOcrEngine.cs`、`DocumentLayoutAnalyzer.cs`（可选 `PageNormalizer.cs`）。
- **验收断言**：`ConcurrencyGateTests`（并发上限、释放平衡、重复 Dispose 安全）；三类既有单测零 diff 全绿。
- **风险**：低。注意 `LazyThreadSafetyMode.ExecutionAndPublication` 语义须等价保留；`ConcurrencyGate.Dispose` 后不得再 WaitAsync。

#### P1-6 `PdfPageOutcome` 工厂化 + `TableOfficialRenderer.TryRender` 几何对象化（NA-2 / NA-4）

> **实施状态：已完成（2026-12-19）**。`PdfPageOutcome` 新增五个具名工厂（`TextLayer`/`None`/`Ocr`/`EmbeddedImage`/`SkippedForBudget`）+ `Failed`，`timeout:`/`corrupted:`/`budgetSkipped:` 改具名可选参；**16 处生产构造点 + 3 处测试构造点全部改用工厂**。偏差：方案建议的 `BudgetSkipped(...)` 与记录位置属性 `BudgetSkipped` 同名冲突（CS0102），实际命名为 `SkippedForBudget`。新增 `PageGeometry`（页面 pt + 位图像素）作为 `TryRender` 首参，两个调用点同步改造。新增 `PdfPageOutcomeTests` 5 例覆盖五种来源语义；`Documents` 单测双目标框架 341 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。

- **现状**：`PdfPageOutcome` 9 位置参数 × **16 构造点**（`PdfPageProcessor` 14 + `ImageFormatExtractor` 1 + `PdfPageRun.Failed` 1，含裸 `false,false`；另有测试 `PdfOcrLadderTests` 3 处）；`TryRender` 8 入参 + 2 `out`。
- **目标**：
  - `PdfPageOutcome` 增加静态工厂：`TextLayer(page, sections, tally, …)`、`None(page, tally, …)`、`EmbeddedImage(...)`、`BudgetSkipped(...)`、`Failed(page)`，把 `false/true` 具名化（`timeout:`/`corrupted:` 命名参数或专属工厂）。16 处生产构造点 + 3 处测试构造点一并改用工厂。
  - `TableOfficialRenderer.TryRender` 首参改 `PageGeometry(double PageWidthPt, double PageHeightPt, int PixelWidth, int PixelHeight)`。
- **实施步骤**：先定义 `PageGeometry` 并替换 `TryRender` 调用（`PdfRegionAssembler` + 测试）→ 再加工厂（一次性替换，不保留旧构造歧义）→ 替换 16+3 处。
- **涉及文件**：`Extraction/Pdf/PdfPageRun.cs`、`PdfPageProcessor.cs`、`ImageFormatExtractor.cs`、`Extraction/Tables/TableOfficialRenderer.cs`、`PdfRegionAssembler.cs`、`tests/MudAdmin.UnitTests/Documents/Extraction/PdfOcrLadderTests.cs`。
- **验收断言**：既有 `PdfPageProcessorTests`/`FormatExtractorTests` 全绿；编译期无位置错位；工厂用例覆盖五种来源语义。
- **风险**：低。纯结构替换，行为等价；注意 `Timeout`/`Corrupted` 两个 bool 在各构造点的真实取值不得张冠李戴。

#### P1-7 `ExcelImporter.TryConvert` 策略表化（CB-1）

> **实施状态：已完成（2026-12-19）**。新增 `CellTypeConverter`（`Converters` 表登记 17 种「按不变区域解析」类型，统一 `CultureInfo.InvariantCulture`）；bool（是/否、1/0）与 enum（名称/数值、忽略大小写）保留为 `TryConvertBoolean`/`TryConvertEnum` 特判，异常文案逐字不变；`TryConvert` 从 130 有效行降至 36（≤40），白名单项 `Excel/ExcelImporter.cs#TryConvert=131` 已摘除且当前无登记项。新增 `CellTypeConverterTests`（17 类型正例 + 非法/溢出反例 + bool/enum 不入表断言），`ExcelImporterTests` 零 diff 全绿，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。

- **现状**：130 行 if 链，19 类型逐一判断。
- **目标**：新增 `internal static class CellTypeConverter`：
  - `IReadOnlyDictionary<Type, Func<string, object>> Converters`（string/DateOnly/TimeOnly/DateTime/TimeSpan/Guid/各数值类型…，统一 `CultureInfo.InvariantCulture`）；
  - enum / bool 特判保留（enum 无法用简单 `Parse` 泛型入表；bool 支持 `是/否/1/0`）；
  - 统一 `try/catch` 收口为"数据格式不正确：{text}"；未登记类型返回"该类型未支持导入转换"。
  - `TryConvert` 缩为：取 `Nullable` 底层类型 → 空串直返 → 查表/enum/bool → 异常收口。
- **实施步骤**：建 `CellTypeConverter` + 表 + 直测（19 类型 × 正/负/空/溢出）→ `ExcelImporter.TryConvert` 改调用。
- **涉及文件**：`Excel/ExcelImporter.cs`、新增 `Excel/CellTypeConverter.cs`。
- **验收断言**：新增 `CellTypeConverterTests`（每类型正/负/空/边界）；既有 `ExcelImporterTests`（`SharedKernel/Excel`）零 diff 全绿；`TryConvert` 有效行 ≤40。
- **风险**：低。异常消息文案须逐字保持（对用户可见，`ExcelRowError`）。

### 第三批（P2）：可维护性打磨

- **P2-1** `PdfPageProcessor.ProcessRenderedPageAsync` 6 阶段：若 P1-4 后仍需瘦身，把"方向+展平 / OCR / 版面 / 印章 / 表格"抽为私有阶段方法（每个 ≤25 行），主方法退化为阶段顺序编排（GC-5）。

> **实施状态：判定不实施（2026-12-19）**。P1-4/P1-6 已把该方法降到 **115 有效行 ≤ 方法上限 120**，`PdfPageProcessor` 类型级 **200 有效行 = 预算 200**，ArchTests 全绿；「若 P1-4 后仍需瘦身」前提不成立。方案建议的「每阶段方法 ≤25 行」是 GC-5 软性目标而非门禁，强拆会新增 5 个仅被调用一次的私有方法并加深调用栈，违背 §4.3-5「不为拆而拆」与 P1-5 同类判定。若后续加入新阶段致方法超 120 或类型超 200，再按门禁触发时拆。

- **P2-2** `ExcelFormatExtractor` 表头启发式抽 `ExcelHeaderDetector`（`HasComplexHeader`/`DetectHeaderRows`/`RowLooksLikeHeader`/`LooksLikeHeader`/`LooksLikeData`/`BuildHierarchicalHeaders`），`ref totalChars/truncated` 改 `ExtractionAccumulator` 对象（CB-2）。

> **实施状态：已完成（2026-12-19）**。新增 `Extraction/Formats/ExcelHeaderDetector.cs`（纯函数集 + `ExcelRow`/`ExcelMergedRange` 两个载体提升为 internal 顶层类型，供装配方构造）；新增 `Extraction/ExtractionAccumulator.cs`（`TotalChars`/`Truncated`/`Add(chars)`/`MarkTruncated()`，统一「> MaxChars×2 即截断」口径），`AppendExcelSheet` 的 `ref` 双参消失。`ExcelFormatExtractor` 有效行 450→130（预算同步降），新增 `ExcelHeaderDetectorTests` 11 例（合并表头判定、连续探测、数据行停止、中文表头/数字数据判别、层级列名拼接、空列回退、累加器阈值/独立标记、真实 xlsx 端到端）；`Documents` 单测双目标框架 381 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。

- **P2-3** 消除 `PaddleOcrEngine.RecognizeTextCoreAsync:158-168` 手写 Canvas 转 Bgra8888，改走 `BitmapOps.ToOpaqueBgra`；`Decode` 的缩放解码与 `CropTable` 的 Rectifier 矫正路径语义不同，**保持原样**，不强行并入 `BitmapOps.Crop`（AC-3 已修正）。

> **实施状态：已完成（2026-12-19）**。`RecognizeTextCoreAsync` 删去手写 `SKCanvas` 转换（仅处理非 Bgra 情形且不铺白底、透明像素会污染推理），统一改走 `BitmapOps.ToOpaqueBgra(decoded)`（白底不透明 + 已是目标格式时 `Copy`），语义等价性由 `RecognizeSealCoreAsync` 既有路径佐证；`Decode` 缩放解码与 `CropTable`/`Rectifier` 路径未动。`PaddleOcrEngine` 有效行 193→176，ArchTests 预算同步更新为 176；`Documents` 单测双目标框架 370 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。

- **P2-4** `PdfSealRecognizer.AppendWholePageSealAsync` 8 参 / `PdfRegionSemanticDescriber.DescribeAsync` 6 参：随 P1 批次顺带以 `SealAppendContext`/命名参数收敛（NA-5）。

> **实施状态：已完成（2026-12-19）**。新增 `Extraction/Pdf/SealAppendContext.cs`（打包 sections/pageText/page/pageNumber/tally），`AppendWholePageSealAsync` 由 8 参收敛为 4 参（上下文 + layout + regionSeals + ct）；两处调用点（`PdfPageProcessor`/`ImageFormatExtractor`）内联构造。`DescribeAsync` 生产调用点全部改命名参数（不新增类型，保持 6 参）。预算同步：`PdfSealRecognizer` 350→110、新增 `SealAppendContext`=15、`PdfRegionSemanticDescriber` 350→99（实测收紧）；`PdfPageProcessor`/`ImageFormatExtractor` 经内联写法保持 200/86 不上升。`Documents` 单测双目标框架 381 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。

---

## §7 测试矩阵

| 批次 | 用例层级 | 关键用例 | 守护目标 |
| --- | --- | --- | --- |
| P0-1 | 架构门禁 + 金丝雀 | ① 统一口径：`EffectiveCodeLines` 委托 `CountEffectiveLines`（已实施）；② 方法级：`DocumentsMaxMethodLines=120` + `DocumentsMethodLengthWhitelist`（初版实测登记 `Assemble=259`/`FromPdfAsync=174`/`TryConvert=131`，随拆分均已摘除，当前白名单为空）；③ 类型级：`DocumentsTypeBudgets`（84 类型全量登记，G-GOD-8 同构，未登记即红，已实施）；④ 超限样本命中、合规样本不误报（已实施） | 防回潮护栏 |
| P1-1（已实施） | 单元 + 端到端 | 新增 `PdfRegionAssemblerTests`（表格有线/无线/降级、印章去重、图注吸附、页眉页脚丢弃、页码守卫、孤儿兜底、Kind 映射、空表格诊断、页眉带页码）；`PdfLayoutTests`/`DocumentTextExtractorSectionsTests` 零 diff | 装配等价 |
| P1-2（已实施） | 单元 + 端到端 | `MapLabel` 25 类映射、`RelabelFigureTitles` 表注改判、`TableDetector` 裁剪/分类/网格；**同步迁移** `PdfLayoutTests.cs:184,197`、`RegionOrdererTests.cs:89` 对 `internal static` 的引用（AC-5）；样例版面输出与重构前黄金快照逐字一致 | 版面拆分等价 |
| P1-3（已实施） | 单元 | `PaddleOcrEngineTests`（档位→选项映射、三档 `RecBatchLines` 含“未显式设置”断言、按目标尺寸解码）；`OcrSmokeTests`/既有推理冒烟零 diff | OCR 拆分等价 |
| P1-4（已实施） | 单元 + 端到端 | 新增 `PdfPagePipelineTests`（单页/多页并发保序/渲染缺失补齐/页数上限截断）与 `PdfOutcomeMergerTests`（截断点与 overflow 取消、失败分类）；`DocumentTextExtractorPipelineTests`/`PdfParsingEnhancementTests` 顺序/截断/可读页/跨页合并零 diff | 流水线等价 |
| P1-5（已实施） | 单元 | 新增 `ConcurrencyGateTests`（并发上限、多档位峰值、异常/取消释放平衡、超额释放拦截、重复 Dispose 安全）；`PaddleOcrEngineTests`/`PdfLayoutTests` 零 diff | 骨架统一（判定仅 `ConcurrencyGate` + `LayoutModelRegistry`） |
| P1-6（已实施） | 单元 | 新增 `PdfPageOutcomeTests`（五种工厂来源/标记语义）；`PdfPageProcessorTests`/`FormatExtractorTests`/`PdfParsingEnhancementTests` 零 diff；16 生产 + 3 测试构造点均改工厂 | 载体对象化 |
| P1-7（已实施） | 单元（参数化） | 新增 `CellTypeConverterTests`（17 类型正例 + 非法/溢出反例 + bool/enum 不入表）；`ExcelImporterTests` 零 diff；`TryConvert` 36 有效行且白名单已清空 | 转换策略化 |
| P2-3（已实施） | 单元 + 端到端 | `RecognizeTextCoreAsync` 改走 `BitmapOps.ToOpaqueBgra` 后既有 `PaddleOcrEngineTests`/`OcrSmokeTests` 零 diff；`Documents` 单测双目标框架 370 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿 | 图像操作归一 |
| P2-1（判定不实施） | — | 前置条件「P1-4 后仍需瘦身」不成立：方法 115≤120、类型 200=预算 200；保留现有端到端用例即可，新增阶段时由门禁触发再拆 | 可维护性 |
| P2-2（已实施） | 单元 + 端到端 | 新增 `ExcelHeaderDetectorTests` 11 例（合并表头判定、连续探测、数据行停止、中文表头/数字数据判别、层级列名拼接、空列回退、累加器阈值/独立标记、真实 xlsx 多级表头）；`FormatExtractorTests`/`DocumentTextExtractorSectionsTests` 零 diff；`ExcelFormatExtractor` 450→130 有效行 | 启发式归一 |
| P2-4（已实施） | 端到端 + 编译面 | `AppendWholePageSealAsync` 8→4 参（`SealAppendContext`）；`PdfRegionSemanticDescriberTests`/`PdfPageProcessorTests`/`FormatExtractorTests` 零 diff；`PdfSealRecognizer` 350→110、`PdfRegionSemanticDescriber` 350→99 | 参数收敛 |

> 说明：所有涉及 PaddleOCR 模型推理的用例遵守「缺环境必须 `Skip.If(...)` 显式跳过，禁止 `if (!ready) return;` 假绿」；纯结构/纯函数用例必须实跑断言。行数类门禁唯一口径为 **`CountEffectiveLines`**（剔除空行、整行注释与块注释，`GodClassArchitectureTests.cs:1906+`）；方法级扫描额外清空字符串字面量以避免花括号误计。P0-1 落地后 `EffectiveCodeLines` 不再独立存在。

---

## §8 风险与回滚

| 风险 | 触发点 | 缓解 | 回滚 |
| --- | --- | --- | --- |
| `Assemble` 无直测，拆分引入坐标/图注吸附行为漂移 | P1-1 | **先补 `PdfRegionAssemblerTests` 再拆**（D7）；以 `PdfLayoutTests` 端到端为黄金样本逐步等价 | 逐协作者独立提交，单独 revert |
| 并发流水线保序/截断语义偏差 | P1-4 | `PdfPagePipelineTests` 锁死"按页号归并、`MaxChars` 截断点、`overflowCts`"；与串行结果对比 | 保留旧 `FromPdfAsync` 临时双跑对照 |
| `BuildOptions` 去重改动 `RecBatchLines=0` 语义 | P1-3 | 保留"0 不赋值"分支；直测三档位行为 | revert 该文件 |
| 非托管内存释放（`Marshal.Copy`）搬移后泄漏 | P1-2/P2-3 | 保持 `SKBitmap` `using` 所有权；`OcrModelRegistry`/`LayoutModelRegistry` 的 `Dispose` 幂等；内存测试观察 | revert 协作者 |
| 门禁阈值误伤其他模块变红 | P0-1 | 只登记 Documents 存量、"只降不升"；阈值先取宽（120/350）；不一次性收紧 | 调整白名单/回退门禁提交 |
| 可见性 `CS0051`（public 类型注入 internal 协作者） | P1-2/P1-3/P1-5 | 协作者优先内部 `new`；确需注入者提升 `public sealed`（PRD-27 P1-1 经验） | 编译期即拦截，定点修复 |
| 异常文案（用户可见）漂移 | P1-7 | 逐字对齐现有 `ExcelRowError` 文案；直测断言 | revert `CellTypeConverter` |
| **行数口径不一**（`EffectiveCodeLines` vs `CountEffectiveLines`）导致预算失真 | P0-1 | 统一委托 `CountEffectiveLines`，消除两套口径；预算登记只降不升 | 回退口径统一提交 |
| **测试编译面**：`internal static` 成员（`MapLabel`/`TitleLevel`/`RelabelFigureTitles`/`DescribeAsync`）迁移后测试引用未同步 | P1-2/P2-4 | 迁移与生产代码同一提交；先改测试引用再删旧成员；每批 `dotnet build MudAdmin.slnx` 0 error | 编译期即拦截，定点修复 |
| **新增协作者未登记预算** → P0「文档模块新增类型必须显式登记预算」红 | P1 各批 | 拆分产生的新类型（`RegionAssemblyContext`/`LayoutLabelMapper`/`TableDetector`/`CellTypeConverter`…）在同一提交内登记 `DocumentsTypeBudgets`，值取实测 | 门禁期即拦截，补登记 |
| **方法降到上限内却忘摘白名单** → P0 方法级门禁红 | P1-1/P1-4/P1-7 | 拆分后原白名单项（`Assemble`/`FromPdfAsync`/`TryConvert`）若 ≤120 行，必须同时从 `DocumentsMethodLengthWhitelist` 移除 | 门禁期即拦截，移除登记 |

**总体回滚策略**：三批独立提交/独立 PR；P0 门禁先行，P1 每个热点协作者独立小提交；每批 `./tools/gate.ps1`（Fast）绿后再进下一批；任一批红则 `git revert` 该批，不影响已合入批次。

---

## §9 验收清单

- [x] **P0-1**（已实施）：Documents 拥有方法级门禁（`DocumentsMaxMethodLines=120` + `DocumentsMethodLengthWhitelist`，只降不升）与类型级全量扫描（`DocumentsTypeBudgets` 84 类型，未登记即红）；`Assemble`/`FromPdfAsync`/`TryConvert` 初版登记实测值后随拆分摘除（当前白名单为空），8 大类型已纳入类型预算；金丝雀命中/不误报；`CountEffectiveLines` 为唯一口径；`dotnet test tests/MudAdmin.ArchTests` 绿（268 通过）。
- [x] **P1-1**（已实施）：`RegionAssemblyContext` + 4 协作者（表格/印章/图注/主脊）落地，调用点 3 处改单参；`Assemble` 变薄编排且已摘除白名单项；`PdfRegionAssemblerTests` 30 例（含空表格诊断、页眉带页码）双目标框架全绿，`PdfLayoutTests`/`DocumentTextExtractorSectionsTests` 零 diff；新类型已登记预算，`./tools/gate.ps1`（Fast）全绿。
- [x] **P1-2**（已实施，`LayoutModelRegistry` 并入 P1-5）：`LayoutLabelMapper`/`TableDetector`/`TableDetectionContext`/`LayoutLoad` 落地；`DetectTables` 10 参消失，`DocumentLayoutAnalyzer` 降至 163 有效行；`PdfLayoutTests.cs:184,197`/`RegionOrdererTests.cs:89` 引用已迁到 `LayoutLabelMapper`；测试工程编译通过，`Documents` 单测双目标框架 313 通过、ArchTests 268 通过。
- [x] **P1-3**（已实施）：`OcrModelRegistry` 落地并承接模型生命周期与加载日志；解码收口 `BitmapOps`；`PaddleOcrEngine` 降至 201 有效行；新增直测覆盖三档 `RecBatchLines`（含未显式设置语义）、公共字段/后端映射、按目标尺寸解码，`PaddleOcrEngineTests` 13 例全绿。`BuildOptions` 受 `RecBatchLines` init-only + 类型 `sealed` 限制，采用条件初始化器（公共值单点抽取），语义等价由直测保证。
- [x] **P1-4**（已实施）：`PdfPagePipeline`/`PdfOutcomeMerger`/`PdfPipelineRun` 落地；`FromPdfAsync` 降至 30 有效行（≤120）且白名单项已摘除；`PdfPagePipelineTests` 4 例 + `PdfOutcomeMergerTests` 4 例双目标框架全绿，`Documents` 单测 329 通过/2 跳过，端到端流水线用例零 diff，`./tools/gate.ps1`（Fast）全绿。
- [x] **P1-5**（已实施）：`ConcurrencyGate` 落地并替换两处同构闸门；`LayoutModelRegistry` 承接版面模型懒加载与释放（P1-2 步骤④），`DocumentLayoutAnalyzer` 降至 103 有效行；`ConcurrencyGateTests` 7 例双目标框架全绿，`Documents` 单测 336 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。`ModelProvider<T>` 经净收益判定不引入（形状不合，强抽反增分支）。
- [x] **P1-6**（已实施）：五个具名工厂 + `Failed` 落地，16 处生产 + 3 处测试构造点全部改用工厂（`BudgetSkipped` 因与记录属性同名改为 `SkippedForBudget`）；`PageGeometry` 就位并成为 `TryRender` 首参；新增 `PdfPageOutcomeTests` 5 例，`Documents` 单测 341 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。
- [x] **P1-7**（已实施）：`CellTypeConverter` 策略表落地（17 类型入表，bool/enum 特判保留）；`TryConvert` 降至 36 有效行（≤40），白名单项已摘除；`CellTypeConverterTests`（17 正例 + 11 反例 + 特判断言）双目标框架全绿，`ExcelImporterTests` 零 diff，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。
- [x] **P2-3**（已实施）：`RecognizeTextCoreAsync` 手写 Canvas 转 Bgra8888 消除，统一走 `BitmapOps.ToOpaqueBgra`；`Decode`/`CropTable`/`Rectifier` 路径保持原样；`PaddleOcrEngine` 有效行 193→176，ArchTests 预算同步 176；`Documents` 单测双目标框架 370 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。
- [x] **P2-1**（判定不实施，已关闭）：`ProcessRenderedPageAsync` 115 有效行 ≤120、类型 200=预算 200，前置条件不成立；新增阶段致超门禁时再拆。
- [x] **P2-2**（已实施）：`ExcelHeaderDetector`（纯函数集 + `ExcelRow`/`ExcelMergedRange` 提升 internal）+ `ExtractionAccumulator` 落地，`AppendExcelSheet` 的 `ref totalChars/truncated` 消失；`ExcelFormatExtractor` 450→130 有效行，新增 `ExcelHeaderDetectorTests` 11 例；`Documents` 单测双目标框架 381 通过/2 跳过，ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。
- [x] **P2-4**（已实施）：新增 `SealAppendContext`，`AppendWholePageSealAsync` 8→4 参；`DescribeAsync` 调用点改命名参数；`PdfSealRecognizer` 350→110、`PdfRegionSemanticDescriber` 350→99 预算收紧，`PdfPageProcessor`/`ImageFormatExtractor` 保持 200/86 不上升；ArchTests 268 通过，`./tools/gate.ps1`（Fast）全绿。
- [x] 每批 `dotnet build MudAdmin.slnx` 0 warning/0 error；各批 `./tools/gate.ps1`（Fast）全绿（P1-7 198.1s / P2-3 196.9s / P2-2 223s / P2-4 315.1s）；`tests/MudAdmin.ContractTests` 在 gate 内全绿且本任务未改动 `MudAdmin.Api.Contracts`（零 diff）。
- [x] 无对外契约/配置/DB/权限/i18n 变更（§5 复核）：提交仅涉及 `framework/MudAdmin.Documents/**`、`tests/MudAdmin.ArchTests/GodClassArchitectureTests.cs` 与本文档，未动 `Api.Contracts`/`appsettings.*`/`db/`/种子数据/前端。
- [x] 无新增第三方包、无依赖面变化：未改任何 csproj / `Directory.Packages.props`；`InfrastructureBoundaryTests` 随 ArchTests 268 通过。

---

## 附录 A 取证清单（文件:行）

| 主题 | 位置 | 说明 |
| --- | --- | --- |
| 最大单文件 | `Extraction/Pdf/PdfRegionAssembler.cs` | 513 总行 / 442 有效行 |
| 最大单方法 | `PdfRegionAssembler.cs:18-304` `Assemble` | 258 有效行 / 10 参 |
| 巨型 switch | `PdfRegionAssembler.cs:215-272` | HeaderFooter/PageNumber/Table/Figure/Seal/Title/default |
| 次大方法 | `Extraction/Formats/PdfFormatExtractor.cs:29-230` `FromPdfAsync` | 173 有效行 |
| 类型 if 链 | `Excel/ExcelImporter.cs:197-350` `TryConvert` | 130 有效行 / 19 类型 |
| 多职责类 | `Extraction/Layout/DocumentLayoutAnalyzer.cs` | 374 有效行（模型/图像/推理/映射） |
| 多职责类 | `Extraction/PaddleOcrEngine.cs` | 365 有效行；`BuildOptions:313-341` 重复 |
| 3 模型骨架 | `PaddleOcrEngine:31-45` / `DocumentLayoutAnalyzer:27-40` / `PageNormalizer:21-25` | Lazy + 失败原因 + Dispose（+闸门） |
| 长参构造 ×16 | `grep "new PdfPageOutcome("` | `PdfPageProcessor` 14 + `ImageFormatExtractor:77` + `PdfPageRun:11-12`；另 `PdfOcrLadderTests` 3 |
| 长参调用 ×3 | `grep "PdfRegionAssembler.Assemble("` | `PdfPageProcessor:59,140`、`ImageFormatExtractor:70` |
| 长参方法 | `DocumentLayoutAnalyzer.cs:134` `DetectTables` | 10 参 |
| 长参方法 | `Tables/TableOfficialRenderer.cs:21` `TryRender` | 8 入参 + 2 `out` |
| 门禁清单遗漏 | `GodClassArchitectureTests.cs:467-501` | 28 类型 `[InlineData]` 未含 8 大类型 |
| 类型级口径 | `GodClassArchitectureTests.cs:1747-1764` `EffectiveCodeLines` / `:1906+` `CountEffectiveLines` | 前者无方法级切片，两者口径不一致（P0-1 统一） |
| 工作流方法级门禁 | `WorkflowStructureArchitectureTests.cs:143-264` | `MaxMethodLines=120` + 白名单 |
| 依赖面合规（正例） | `InfrastructureBoundaryTests.cs:38,66-67` | Documents 仅 SharedKernel+Api.Contracts；NPOI/PDFsharp 归 Documents |

## 附录 B 有效行统计（CountEffectiveLines 口径，节选）

> 口径说明：本表有效行为 `CountEffectiveLines`（剔除块注释与字符串，`GodClassArchitectureTests.cs:1906+`），即 P0-1 统一后门禁的唯一口径；"总行"为 `wc -l` 近似值，不影响门禁判定。表内数字取自本次复核实测；P0-1 落地时应以门禁实测重新登记白名单，不要凭本表直接写死阈值。

| 文件 | 总行 | 有效行 | G-GOD-4 登记 |
| --- | ---: | ---: | :---: |
| `Extraction/Pdf/PdfRegionAssembler.cs` | 513 | 442 | ❌ 遗漏 |
| `Extraction/Layout/DocumentLayoutAnalyzer.cs` | 453 | 374 | ❌ 遗漏 |
| `Extraction/PaddleOcrEngine.cs` | 434 | 365 | ❌ 遗漏 |
| `Excel/ExcelImporter.cs` | 352 | 279 | ❌ 遗漏 |
| `Extraction/Formats/ExcelFormatExtractor.cs` | 309 | 269 | ✅ 450 |
| `Excel/ExcelExporter.cs` | 304 | 237 | ❌ 遗漏 |
| `Generation/OfficeDocumentDocxGenerator.cs` | 266 | 218 | ❌ 遗漏 |
| `Extraction/Formats/PdfFormatExtractor.cs` | 257 | 209 | ✅ 450 |
| `Pdf/PdfExporter.cs` | 277 | 209 | ❌ 遗漏 |
| `Extraction/Layout/PageNormalizer.cs` | 238 | 198 | ❌ 遗漏 |
| `Extraction/Pdf/PdfPageProcessor.cs` | 237 | 197 | ✅ 350 |
| `Extraction/Pdf/PdfOcrLadder.cs` | 141 | 110 | ✅ 350 |
| `Extraction/Pdf/PdfExtractionBudget.cs` | 104 | 76 | ✅ 300 |

> 结论：G-GOD-4 恰好"覆盖了已拆分的小类型（✅），遗漏了体量最大的 8 个类型（❌）"——这精确证明了 AC-1「清单式门禁的漏网风险」，也是 P0-1 的直接动因。