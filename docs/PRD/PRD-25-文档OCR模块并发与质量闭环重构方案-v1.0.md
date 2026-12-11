# PRD-25 文档 OCR 模块缺陷修复与能力完善方案（v1.1）

> 前置文档：`docs/PRD/PRD-24-文档OCR能力缺陷修复与能力完善方案-v1.0.md`（结构流水线，已落地，`DocumentExtractionPipeline.Version = 2`）。
> 本方案是 PRD-24 的**后续重构**：不再讨论"要不要结构"，而是解决"结构流水线已就位后，OCR 组件能力没用满、并发被自己锁死、质量信号被丢弃、预算策略不可控"的问题。
> 项目未发布：**不保留兼容层、不做双实现、不迁移旧数据/旧缓存**，允许一步到位替换契约与实现。
>
> **v1.1 说明**：本版已完成四视角评审并就地修订（见 §0）。评审前的 v1.0 表述凡与 §0 冲突者一律作废；正文已同步更新，未发布约束不变。

---

## 0. 四视角评审与修订记录（v1.1）

| 视角 | 结论 | 处理 |
| --- | --- | --- |
| 产品 | 问题真实（逐条比对代码证据成立）。本期是当前能力下的最优解：改执行框架与质量可见性，不动模型选型。配套落库/接口透出构成完整业务闭环。 | 新增 §0.1 可感知收益与验收口径 |
| 架构 | 方向正确，但原稿有 4 处硬伤：① D7 降级顺序与 §4.3 执行顺序矛盾且印章依赖版面；② 官方 `Merge` 只产 HTML，自研匹配→官方对齐缺中性契约 seam；③ DigestKey 漏 `OcrModelSize`，换模型缓存/索引摘要不失效；④ 扁平键与新配置节双落点未声明归并策略。 | §4.1/§4.2/§4.3/§4.5/§5.3/§6 就地修订 |
| 程序 | 冗余明确：官方 `Merge` 接入后，`TableGridBuilder`/`TableHtmlWriter`/`TableMarkdownWriter`/`TableGridText` 全部失去调用方。 | §4.5/§7.1/§7.2 删除清单扩为 4 类 |
| QA | 方案可落地，但基线定义错误（串行基线必须是 `Concurrency=1`）、桩件无并发观测、Merge 替换缺 golden 前置门禁。 | §8 修订 |

### 0.1 本期用户可感知收益（验收口径）

- 同一份扫描 PDF：耗时下降（并发）且**不再整篇丢页**（分级预算）；
- 每篇文档可在运维查询接口看到 `OcrMode / OcrFailureKind / UnreadablePages / OcrAverageConfidence / LowConfidenceLines / DegradedReasons`；
- 表格 HTML 使用官方 PP-StructureV3 重建结果，跨页表头/空单元格语义不再漂移。

本期不含管理端 UI 改造；所有新增字段为增量，后端可独立交付。

### 0.2 逐条裁决

1. **问题真实性**：已对照代码核实——引擎 `SemaphoreSlim(1,1)` 且 `Singleton` 注册（全局串行）、`Score` 恒写 0、乱码分支直接清空文本、`HashSet<int>` 预算跳过页、`MaxTableCropsPerPage=8`。证据链属实。
2. **最优解判断**：在 Sdcb.PaddleOCR 3.x 的线程安全边界内，**并发流水线 + 分级预算 + 质量闭环**优于“多引擎实例分片”（模型内存×N）与“多进程隔离”（部署复杂）。维持本方案。
3. **执行顺序 vs 降级优先级分离**（修订 D7）：降级优先级固定「印章 → 表格结构 → 版面 → 整页 OCR」；执行顺序固定「方向校正 → 展平 → 整页 OCR → 版面 → 印章 → 表格结构」。印章依赖版面区域，必须排在版面之后；每阶段开始前检查剩余预算。
4. **配置归并**：保留现有扁平键 `Ai:Rag:OcrModelSize/OrientationCorrectionEnabled/UnwarpEnabled/SealRecognitionEnabled/LayoutAnalysisEnabled`（存量消费方不动），新增 `Ai:Rag:Ocr` / `Ai:Rag:Layout` 只承载新旋钮；`OcrExecutionProfile.DigestKey` 必须包含 `ModelSize`（由工厂从扁平键映射，避免双落点歧义）。
5. **PageNormalizer 免闸门证据**：Sdcb 组件源码对方向分类器/展平器声明 “Thread-safe: one shared compiled model, pooled per-call sessions”，故无需额外闸门；理由以组件证据为准，不写成“推测无状态”。
6. **QA 基线**：串行基线 = `Ocr:Concurrency=1` 跑同一夹具；并发吞吐对比用 `Concurrency≥2`。删除自研匹配前必须先过官方 `Merge` 与自研输出的 golden 对照用例。

---

## 摘要

本次审查对照 `Sdcb.SimdPaddleOCR 3.0.0`（源码仓库 `D:\Repos\SimdPaddleOCR-3.0.0`）确认：

1. **功能面接入较好**：PP-OCRv6 Tiny/Small/Medium、PP-DocLayoutV4、SLANet_plus 表格结构、有线/无线表格分类、整页 4 类朝向、UVDoc 展平、印章检测+识别均已接线（`MudAdmin.Documents.csproj:20-32`、`DocumentLayoutAnalyzer.cs:330-368`、`PageNormalizer.cs:198-226`、`PaddleOcrEngine.cs:288-317`）。
2. **使用深度不足**：OCR 主流水线用裸 `new PaddleOcrOptions()`（`PaddleOcrEngine.cs:310`），det/rec 阈值、行并行、批处理、空格恢复、推理后端全部为默认；组件明确声明 `PaddleOcrAll` 线程安全且支持并发 `Run`，系统却用 `SemaphoreSlim(1,1)`（`PaddleOcrEngine.cs:47,178`）加逐页串行（`DocumentTextExtractor.cs:735-753`）把并发能力完全锁死。
3. **质量闭环缺失**：组件逐行给出 `RecognitionScore`，引擎在构造 `OcrTextLine` 时把它硬编码为 `0`（`PaddleOcrEngine.cs:282`），下游从不读取，既无法提示低质量页，也无法衡量模型档位是否够用。
4. **链路存在内容丢失风险**：乱码页先把文字层清空再走 OCR（`DocumentTextExtractor.cs:835-847`），若 OCR 因预算耗尽被跳过，该页内容直接消失；表格数量超过硬编码 `MaxTableCropsPerPage = 8`（`DocumentLayoutAnalyzer.cs:36`）时静默退化为区域文本，且不记录降级原因。
5. **并发安全债务被串行掩盖**：`PageRun` 的 `List/HashSet`、`ExtractBudget` 的 `HashSet`、印章模型的懒加载标志 `_sealUnavailable` 都不是线程安全的；一旦放开并发就会出数据竞争。这是本次重构必须先修的地基。

结论：本方案按"**先修地基（并发与线程安全）→ 再补能力（参数化与 GPU）→ 再做质量闭环（置信度与诊断）→ 最后对齐表格实现**"的顺序推进，一次替换到位。

---

## 一、审查结论与缺陷清单

### 1.1 能力使用矩阵

| 3.0 能力 | 系统现状 | 证据 |
| --- | --- | --- |
| PP-OCRv6 Tiny/Small/Medium + 行方向 CLS | 已用，档位可配 | `PaddleOcrEngine.cs:288-317` |
| PP-DocLayoutV4（25 类 + 阅读顺序 + 页面形变） | 已用 | `DocumentLayoutAnalyzer.cs:330-343` |
| LayoutRectifier（形变矫正裁剪） | 已用 | `DocumentLayoutAnalyzer.cs:133-134` |
| SLANet_plus 表格结构 | 已用 | `DocumentLayoutAnalyzer.cs:345-354` |
| 有线/无线表格分类 | 已用，但只做诊断 | `DocumentLayoutAnalyzer.cs:225-249` |
| 整页 4 类朝向 | 已用 | `PageNormalizer.cs:198-211` |
| UVDoc 展平 | 已接线，默认关闭 | `AiOptions.cs:563-564` |
| 印章检测 + 弧形识别 | 已用，区域级 | `DocumentTextExtractor.cs:1372-1432` |
| 行级置信度 | **丢弃（硬编码 0）** | `PaddleOcrEngine.cs:282` |
| det/rec 参数（阈值、长边、候选数） | **全默认** | `PaddleOcrEngine.cs:310` |
| 行并行 / 预处理并行预算 | **全默认** | 同上 |
| 并发 `Run`（组件声明线程安全） | **被全局信号量串行** | `PaddleOcrEngine.cs:47,178` |
| 推理后端（CPU / Vulkan / Metal） | **不可配，固定 CPU** | 同上 |
| 同行宽批处理 `RecBatchLines` | **未配** | 同上 |
| 空格恢复 `SpaceGapRatio` | **未配** | 同上 |
| 字符过滤 `CharacterFilter` | 未用 | 全仓无引用 |
| 逐字符框 `ReturnCtcAlignment` | 未用（PRD-24 有意放弃） | 全仓无引用 |
| 官方表格合并 `PaddleOcrTableRecognition.Merge` | 未用，自研匹配 | `DocumentTextExtractor.cs:987-1034` |
| 多语种 v5 模型包 | 未接 | `Directory.Packages.props:50-61` |

### 1.2 缺陷与断点清单

| ID | 级别 | 现象 | 证据 | 影响 |
| --- | --- | --- | --- | --- |
| B1 | 严重 | 全局 OCR 串行 + 页面串行：单例引擎上所有文档（索引、对话附件、文档库 AI 阅读）共用 `SemaphoreSlim(1,1)` | `PaddleOcrEngine.cs:47,178`；`DocumentsServiceCollectionExtensions.cs:48-52`；`DocumentTextExtractor.cs:735-753` | 一个 300 页索引作业会头阻塞所有交互式 OCR；多核 CPU 吞吐只有单页水平 |
| B2 | 严重 | OCR 全参数默认，无法按部署/文档类型调优；`OcrBackend` 无法配置 | `PaddleOcrEngine.cs:310` | 密集小字漏检无法通过参数修正；服务器 GPU 永远闲置 |
| B3 | 高 | 行级置信度被丢弃，`OcrTextLine.Score` 恒为 0 | `PaddleOcrEngine.cs:280-282` | 无法标记低质量页、无法评估模型档位、无法做人工复核队列 |
| B4 | 高 | 乱码页先清空文字层再等 OCR；OCR 因预算/失败跳过时原内容丢失 | `DocumentTextExtractor.cs:835-847,872-878` | 有文字层的乱码页（常见于字体嵌入异常）会整页变"不可读" |
| B5 | 高 | 表格匹配与 HTML 生成自研，未与组件官方 `Merge`（IoU/L1 匹配 + colspan/rowspan）对照 | `DocumentTextExtractor.cs:987-1034`；`DocumentLayoutAnalyzer.cs:252-271` | 合并单元格、无线表、表头续接的正确性无基准，等于自维护一份后处理 |
| B6 | 中 | `MaxTableCropsPerPage = 8` 硬编码，超出部分静默退化，且不记录降级原因 | `DocumentLayoutAnalyzer.cs:36,123-127` | 报表类文档第 9 张表开始丢失结构，诊断里查不到原因 |
| B7 | 中 | 有线/无线分类结果不驱动任何策略，只写诊断 | `DocumentLayoutAnalyzer.cs:227-249` | 无线表没有针对性的行/列聚类回退 |
| B8 | 中 | 诊断只到文档级聚合（OcrPages / UnreadablePages / FailureKind），页级降级原因只在日志 | `AiKnowledgeDocument.cs:474-495`；`DocumentTextExtractor.cs:1745-1747` | 治理端无法回答"第 7 页为什么没有结构 / 哪张表降级了" |
| B9 | 中 | 失败分类在页级被压平：分页处理中的 `ocr-no-text` / `ocr-failed` 最终统一归为 `NoTextFound` | `DocumentTextExtractor.cs:796-809` | 损坏页/引擎故障可能被提示成"图片不含文字"，文案不可操作 |
| B10 | 中 | 并发安全债务：`PageRun` 的 List/HashSet、`ExtractBudget` 的 HashSet、`_sealUnavailable` 与印章懒加载均非线程安全 | `DocumentTextExtractor.cs:1694-1791`；`PaddleOcrEngine.cs:48,208-228` | 当前靠串行掩盖；放开并发即数据竞争 |
| B11 | 低 | 预算只有"总秒数 + 总页数"，没有页级超时与阶段优先级；表格/印章可能挤掉正文 | `DocumentTextExtractor.cs:1757-1791` | 多表格扫描件预算会被结构性推理吃光，正文反而没识别 |
| B12 | 低 | 有效执行档位（并发、后端、线程、阈值）从不记录 | 全仓无相关日志 | 线上问题无法复现"当时用的什么参数" |

---

## 二、目标与非目标

### 2.1 目标

1. **并发可用**：在组件声明的线程安全边界内，把"全局串行 + 页串行"改为"全局并发上限 + 文档内页面流水线"，且输出与串行逐字节一致（页序、片段序、截断行为不变）。
2. **参数可配**：OCR 执行档位（后端、并发、线程预算、det 阈值、批处理、空格恢复）与版面/表格档位（分数阈值、并发、单页表格上限）全部进入配置、校验、缓存键与索引摘要。
3. **质量可观测**：行级置信度贯通到片段与文档诊断；低置信页可查询；降级原因可按页追溯。
4. **内容不丢**：乱码页保底、预算降级按"正文优先"排序、表格超限与结构失败必须留痕并保留区域文本。
5. **表格有基准**：以组件官方 `PaddleOcrTableRecognition.Merge` 作为单元格-文本匹配与 HTML 的唯一实现；无线表在结构退化时走行/列聚类回退。
6. **一步到位**：删除旧的串行闸门、审计式初始值、自研表格匹配与无效重载；契约、缓存键、流水线版本一次性升级，不留兼容分支。

### 2.2 非目标

- 公式转 LaTeX、手写体专项优化、表格跨页复杂合并算法升级（保留现有表头续接）。
- 多语种路由（韩/俄/阿等 v5 模型包）与 `PaddleOcrBidi` 专项适配：本期只保留“可加装”的扩展点，不接语言探测。
- 字符过滤 `CharacterFilter`：它是**字段级**能力，PDF 摄入是整页识别，整页白名单会误伤正文；留给后续票据/发票字段抽取场景。
- 逐字符坐标 `ReturnCtcAlignment`：继续维持 PRD-24 的结论（成本大于收益），引用定位仍用行框首坐标。
- 视觉转录（`Vision` 档位）链路改造：只消费本次新增的诊断字段，不改其编排。
- 管理端完整诊断页面：本期只把字段透出到运维查询接口，页面可视化另行排期。

---

## 三、关键决策

| 编号 | 决策 | 理由 |
| --- | --- | --- |
| D1 | 并发主单位是"页"，不是"行"；全局上限由 `Ai:Rag:Ocr:Concurrency` 控制 | 组件已在线程内部做行并行；页面级并发才是吞吐杠杆，且能限制内存峰值 |
| D2 | 页面处理改为"有界 Channel + N worker + 按页号有序归并" | 渲染是流式的，不能先物化全部页；归并保证 `Sections` 顺序与串行一致 |
| D3 | 引擎闸门从 1 改为 `Concurrency`；版面/表格再加独立闸门 `Layout:Concurrency` | layout-v4 常驻 0.65–0.9 GB 且 CPU 密集，不能随页面 worker 线性放大 |
| D4 | OCR 执行参数放入独立 `OcrExecutionProfile`，作为 limits 的一部分进入缓存键与索引摘要 | 与 PRD-24 §7.2 的"生效值单点"原则一致，避免改参数后复用旧分段 |
| D5 | 行置信度只标记、不丢弃 | 内容优先；低置信是"提示重识别"的信号，不是删除依据 |
| D6 | 乱码页保留原文作为兜底：OCR 成功才覆盖，失败/跳过保留原文并注记 | 任何"先删后补"的写法在预算耗尽时都会丢内容 |
| D7 | **降级优先级**固定为：印章 → 表格结构 → 版面 → 整页 OCR；**执行顺序**固定为：方向校正 → 展平 → 整页 OCR → 版面 → 印章 → 表格结构。二者是不同概念：前者回答“先砍谁”，后者回答“谁先跑”；印章依赖版面区域故置于版面之后，每阶段开始前检查剩余预算与预留值。 | 正文文本是产品底线，结构是增强；两套顺序均写入代码常量并在诊断中体现 |
| D8 | 表格匹配统一改用组件 `PaddleOcrTableRecognition.Merge`；`Section.Text` 取匹配后的单元格文本，`Section.Html` 取官方 HTML | 一套匹配实现，消除自研与官方语义漂移；colspan/rowspan 由组件 token 保证 |
| D9 | 默认 `OcrBackend = Cpu`；GPU 需显式配置并在压测后启用 | 组件基准显示 `table` 在独显上反而更慢、layout 常驻近 1 GB；默认值必须保守 |
| D10 | 流水线版本升到 3，所有缓存/摘要自动失效 | 项目未发布，不需要迁移逻辑 |
| D11 | 页级诊断只落"有异常的页 + 聚合指标"，不存全量页明细 | 文档行是业务表，不能因 300 页诊断膨胀 |

---

## 四、目标架构

### 4.1 并发执行模型

```
FromPdfAsync(content, limits)
  │
  ├─ PdfDocument 打开一次 → pageNumbers（MaxPdfPages 截断）
  ├─ producer: pageRenderer.RenderPagesAsync(...) ──┐
  │                                                 ▼
  │                             Channel<DocumentPageImage>(capacity = C*2)
  │                                                 │
  │                          ┌──────────────────────┴──────────────────────┐
  │                          ▼                      ▼                      ▼
  │                    worker #1               worker #2               worker #N
  │                    ProcessPdfPageAsync →  PageOutcome（不可变，含页级计数/降级原因/耗时）
  │                                                 │
  ├─ consumer: 按 page 归并（PageOutcome?[page]），顺序拼装 Sections、累计字符数
  ├─ CrossPageSectionMerger（有序）
  └─ Diagnostics（聚合 + 异常页明细）
```

规则（必须实现，作为验收点）：

1. **N = `Ocr:Concurrency`**（默认 2），且 `N ≤ 页数`；通道容量 `2N`，渲染生产快于消费时形成背压，不物化全篇。
2. **有序归并**：worker 只写 `outcomes[page]` 槽位，消费端按页号顺序取；`Sections` 顺序、`MaxChars` 截断点、`CrossPageSectionMerger` 输入顺序必须与串行完全一致。
3. **预算线程安全**：`ExtractBudget` 改为 `lock` + `TimeProvider`（`GetTimestamp/GetElapsedTime`），`TryConsume(page)` 原子化；并发启动时最多允许 `N-1` 页的预算超额，写入文档并在诊断中注明“并发预算可能超额 ≤N 页”。`DocumentTextExtractor` 构造参数按仓库既有模式取 `TimeProvider? timeProvider = null`，为空时回退 `TimeProvider.System`（参考 `AiDocumentToolService.cs:41`、`TokenService.cs:34`），不依赖宿主是否注册该单例。
4. **页级超时**：每页 `CancellationTokenSource.CreateLinkedTokenSource(ct)` + `CancelAfter(PageTimeoutSeconds)`。因组件推理是同步 P/Invoke，**超时只能阻断阶段之间**，不能抢占正在执行的推理——这一点写进代码注释与诊断说明，避免误以为能硬中断。
5. **取消与异常**：任一页抛非取消异常时，取消通道生产、等待所有 worker 退出、按当前已完成的页归并（与串行“失败页降级、其余继续”的语义一致）；不吞取消异常。
6. **不可变 PageOutcome**：现有 `PageRun` 的 `List/HashSet` 改为 per-page 的 `PageResult`（页号、片段、OCR 支出字符数、是否消费预算、降级原因、平均置信度、耗时），消费端单线程合并。`PageRun` 只保留最终聚合职责。
7. **全局闸门**：
   - `PaddleOcrEngine`：`SemaphoreSlim(concurrency)`，印章模型改 `Lazy<SealLoad>`（与引擎加载同构），禁止再保留 `_sealUnavailable` 布尔标志。
   - `DocumentLayoutAnalyzer`：新增 `SemaphoreSlim(layoutConcurrency)` 包裹 layout / table classification / table structure 三类调用，默认 1，可配 1..4。
   - `PageNormalizer`：组件源码声明方向分类器/展平器“Thread-safe: one shared compiled model, pooled per-call sessions”（共享编译模型 + 每次调用池化会话），故无需额外闸门；但展平仅在该页剩余预算大于 `UnwarpReserve` 时执行。

### 4.2 参数化：`OcrExecutionProfile`

`OcrExecutionProfile` 定义在 `MudAdmin.Api.Contracts/Documents`，是"生效值"的唯一载体：

```csharp
public sealed record OcrExecutionProfile(
    DocumentOcrModelSize ModelSize = DocumentOcrModelSize.Small,  // 从 Ai:Rag:OcrModelSize 扁平键映射
    OcrBackendKind Backend = OcrBackendKind.Cpu,
    int Concurrency = 2,
    int LineWorkerCount = 0,
    int DetIntraOpThreads = 0,
    int PreprocessWorkerCount = 0,
    int DetLimitSideLength = 960,
    double DetBoxThreshold = 0.45,
    double DetUnclipRatio = 1.6,
    int DetMaxCandidates = 3000,
    int RecBatchLines = 0,
    double SpaceGapRatio = 0,
    int PageTimeoutSeconds = 60,
    double LowConfidenceThreshold = 0.6)
{
    /// <summary>稳定序列化（含 ModelSize 与全部旋钮）；任一字段变化即变，供缓存键与索引摘要使用。</summary>
    public string DigestKey { get; }
}
```

映射到组件（`PaddleOcrEngine.LoadEngine`）：

```csharp
var options = new PaddleOcrOptions
{
    LineWorkerCount = profile.LineWorkerCount,
    DetIntraOpThreads = profile.DetIntraOpThreads,
    PreprocessWorkerCount = profile.PreprocessWorkerCount,
    SpaceGapRatio = (float)profile.SpaceGapRatio,
    Detector = new PaddleOcrDetectorOptions
    {
        Backend = Map(profile.Backend),
        LimitSideLength = profile.DetLimitSideLength,
        BoxThreshold = (float)profile.DetBoxThreshold,
        UnclipRatio = (float)profile.DetUnclipRatio,
        MaxCandidates = profile.DetMaxCandidates,
    },
    Classifier = new PaddleOcrClassifierOptions { Backend = Map(profile.Backend) },
    Recognizer = BuildRecognizerOptions(profile),
};

// PaddleOcrOptions 是 class（init-only），不能用 with；Recognizer 在构造时一次决定。
static PaddleOcrRecognizerOptions BuildRecognizerOptions(OcrExecutionProfile profile)
    => profile.RecBatchLines > 0
        ? new PaddleOcrRecognizerOptions { Backend = Map(profile.Backend), RecBatchLines = profile.RecBatchLines }
        : new PaddleOcrRecognizerOptions { Backend = Map(profile.Backend) };
```

注意：

- **`RecBatchLines` 不能显式赋 0**：组件构造时校验 `RecBatchLines < 1` 直接抛 `ArgumentOutOfRangeException`（组件 `PaddleOcrAll.cs:117`）；只有“不设置”才会走 GPU 下的 16 行自动批处理。配置值 `0` 必须解释为“不赋值”。
- `PaddleOcrOptions` 及其子选项是 init-only，**进程启动后固定**；改配置需重启执行端（Api / JobWorker）。写进配置注释与文档。
- `Bidi` 保持组件默认 `Auto`，本期不暴露。
- `OcrBackendKind` 为 `Cpu | Vulkan | Metal | Auto`；映射到组件的 `OcrBackend`。`Metal` 仅 macOS，部署校验时对非 mac 平台给 Warning。
- `ModelSize` **必须**在 profile 内并在工厂从既有扁平键 `Ai:Rag:OcrModelSize` 映射；这是本次修订的硬要求（v1.0 漏项会导致换模型后缓存/索引摘要不失效）。

### 4.3 预算与分级降级

现有 `ExtractBudget` 重写为：

```csharp
internal sealed class ExtractBudget(
    int maxPages, TimeSpan deadline, TimeProvider clock)
{
    // lock 保护 _consumed；TryConsume 原子；Remaining 暴露给阶段决策
    public BudgetLevel Level { get; }      // Normal | Tight | Exhausted
    public bool TryConsume(int page);
    public TimeSpan Remaining { get; }
}
```

页内阶段顺序（OCR 页）与降级条件：

> 本表是**执行顺序**（谁先跑），与 D7 的**降级优先级**（先砍谁）是两个维度：降级优先级决定 `ShouldSkipStage` 的裁决顺序，执行顺序决定流水线排列。

| 顺序 | 阶段 | 何时执行 | 跳过时 |
| --- | --- | --- | --- |
| 1 | 方向校正 | `OrientationCorrectionEnabled` | 注记 `orientation-skipped` |
| 2 | UVDoc 展平 | `UnwarpEnabled && Remaining > UnwarpReserve` | 注记 `unwarp-skipped-budget` |
| 3 | **整页 OCR** | 必须；`Level == Exhausted` 则整页跳过 | 若有文字层 → 保留原文；否则不可读 |
| 4 | 版面 | `LayoutAnalysisEnabled && Remaining > LayoutReserve` | 整页单段纯文本 |
| 5 | 印章 | `SealRecognitionEnabled && Remaining > SealReserve` | 印章区域按正文保留 |
| 6 | 表格结构 | 每张表开始前 `Remaining > TableReserve`，且未超 `MaxTablesPerPage` | 该表降级为区域文本 + 记录原因 |

- 版面置于整页 OCR 之后、印章/表格之前：**文字先拿到，结构再补**；印章依赖版面给出的区域坐标，必须在版面之后；表格结构复用版面已给出的表格框，故排最后。
- 预留值（`SealReserve=2s`、`LayoutReserve=3s`、`TableReserve=1.5s`、`UnwarpReserve=5s`）定义为内部常量并在代码注释说明依据；后续可按压测调整，不进配置。
- 文字层页仍只做版面，**不占 OCR 预算**（保持 PRD-24 规则），但受 `Layout:Concurrency` 闸门约束。

### 4.4 质量信号

1. `OcrTextLine.Score` 填 `line.RecognitionScore`（0..1）。
2. `DocumentSection` 增加 `double? Confidence`：由归入该区域的 `TextSpan` 按字符数加权平均；无 OCR 行（纯文字层页）为 `null`。
3. `DocumentExtractionDiagnostics` 增加：
   - `double? OcrAverageConfidence`（全篇 OCR 行加权平均）
   - `int LowConfidenceLines`
   - `IReadOnlyList<int> LowConfidencePages`（平均置信度低于 `LowConfidenceThreshold` 的页，最多 50 个）
   - `IReadOnlyList<DocumentPageDiagnostic> PageIssues`（仅异常页：页号、文本源、耗时、降级原因、平均置信度；最多 100 条）
4. **不因低置信删除任何行**；低置信只影响诊断与治理端提示。
5. 日志：每次抽取以 `Information` 记录一次生效档位（`OcrExecutionProfile.DigestKey`）、页数、OCR 页数、并发度、平均置信度、耗时；失败页以 `Warning` 记录页号与原因。

### 4.5 表格还原

**统一到组件官方实现，但契约不引用组件类型**（`MudAdmin.Api.Contracts` 不得依赖 Sdcb）：

0. **中性表格结构 seam**（新增于 `IDocumentTextExtractor.cs`）：

```csharp
/// <summary>表格结构快照（中性）：版面/适配器之间传递，不泄漏 Sdcb 类型。</summary>
public sealed record DocumentTableStructure(
    IReadOnlyList<string> Tokens,
    IReadOnlyList<DocumentTableCellBox> Cells,
    int ImageWidth,
    int ImageHeight)
{
    /// <summary>裁剪起点在页面位图像素中的坐标（左上原点）。</summary>
    public required int CropX { get; init; }
    public required int CropY { get; init; }
}

/// <summary>单元格框：表格裁剪图像素坐标（左上原点）。</summary>
public sealed record DocumentTableCellBox(double Left, double Top, double Right, double Bottom);
```

`DocumentLayoutTable` 追加 `DocumentTableStructure? Structure`（`null` = 结构识别失败，走聚类回退），由 `DocumentLayoutAnalyzer` 识别成功后构造并回填。

1. 结构识别仍用 `PaddleOcrTableStructureRecognizer.Recognize(crop)`，识别成功才构造 `Structure`。
2. 新增 `Documents/Extraction/Tables/TableOfficialRenderer`（适配器，唯一引用 Sdcb 的表格类）：
   - 由 `Structure` 重建组件侧 `PaddleOcrTableStructure`，由该行所属页面的 OCR 行（或文字层页的 PDF 单词）构造 `PaddleOcrTableText` 序列；
   - 调用 `PaddleOcrTableRecognition.Merge(structure, lines, tableX, tableY, imageWidth, imageHeight)`，`tableX/tableY/imageWidth/imageHeight` 取**页面位图像素坐标**，行坐标由页面 pt 按 `scaleX/scaleY` 归一到该位图后传入；
   - `Section.Html` **原样**取 `Merge` 输出；caption 不入 HTML（表题单独作为 `Heading`/正文首行，避免双重计入）。
3. `Section.Text` 口径：由**同一份官方 HTML** 经 `TableHtmlText`（纯渲染：行优先、行内 `\t`、行间 `\n`、跳过空单元格、尊重 colspan/rowspan）生成，保证 Text/Html 单元格集合一致，彻底消除两套匹配逻辑。Markdown 导出如仍需，用 `TableHtmlToMarkdown` 从该 HTML 纯渲染。
   - **跨页表头续接同步改口径**：`CrossPageSectionMerger` 的表头判定改用 `Text` 首行网格（`\t` 切分），不再要求 `| ... |` 形态；HTML 合并时跳过续页首个 `<tr>`（表头已由 Text 比对确认一致）。无线表回退（无 HTML）同样可跨页续接，仅文本网格续接。
4. **删除** `TableHtmlWriter`、`TableMarkdownWriter`、`TableGridText`（仅剩的“PaddleOcrLine→TableText 适配”职责由 `TableOfficialRenderer` 承担）；`TableGridBuilder` **拆分**：文字匹配部分随官方 `Merge` 删除，纯几何部分（cell 框起止聚类 → 行列/跨度 → `DocumentLayoutTable`）保留并改名 `TableGeometryGrid`（不做任何文字匹配，供 `DocumentLayoutAnalyzer` 构造版面表格骨架）。
5. **无线表回退**：`DocumentTableKind.Wireless` 且 `Structure == null` 或结构退化（行 ≤1 或 列 ≤1）时，按 OCR 行纵向重叠分簇成行、按列间空白切分成列，生成文本网格；`Html` 置 `null`（回退产物不伪造 HTML），`Text` 用网格文本。聚类失败再退回区域文本。
6. `MaxTablesPerPage` 进配置（默认 12）；超限时对每页记录一次 `table-limit` 降级原因，并把超限表格作为区域文本保留（内容不丢）。

### 4.6 失败语义

- `DocumentOcrFailureKind` 增加 `PageTimeout = 6`（仅用于文档级最终归类与文案；页级用降级原因字符串）。
- 全篇无文本时按以下优先级归类：`EngineUnavailable` → `BudgetExhausted` → `PageTimeout` → `Corrupted`（若任一页损坏且无其他产出）→ `NoTextFound`。
- 面向用户文案区分："识别预算耗尽，部分页未处理" / "部分页识别超时" / "文件损坏或加密" / "未识别出文字"。

---

## 五、契约变更

### 5.1 `IDocumentTextExtractor.cs`

```csharp
// 1) 行置信度：字段已存在，语义从“恒 0”改为“真实 RecognitionScore”（0..1）
public sealed record OcrTextLine(string Text, double Left, double Top, double Right, double Bottom, double Score);

// 2) 片段置信度（追加到尾部，不影响现有调用）
public sealed record DocumentSection(
    string Text, string? Heading = null, int? HeadingLevel = null, int? Page = null,
    string? Html = null, double? Top = null, double? Left = null,
    DocumentSectionKind Kind = DocumentSectionKind.Body, double? Confidence = null);

// 3) limits 增加执行档位（不要新增位置参数，避免构造调用点继续膨胀）
public sealed record DocumentExtractionLimits(int MaxChars, int MaxPdfPages, /* ... 现有参数不变 ... */)
{
    /// <summary>实际生效的 OCR 执行档位；由 DocumentExtractionLimitsFactory 唯一写入。</summary>
    public OcrExecutionProfile Ocr { get; init; } = new();
}

// 4) 诊断扩展
public sealed record DocumentExtractionDiagnostics(
    int PipelineVersion, string OcrModel, string OcrProfileDigest,
    int StructurePages, int TableCount, int FigureCount, int SealCount,
    int OrientationPages, int UnwarpPages,
    double? OcrAverageConfidence, int LowConfidenceLines,
    IReadOnlyList<int> LowConfidencePages,
    IReadOnlyList<DocumentPageDiagnostic> PageIssues,
    IReadOnlyList<string> DegradedReasons);

public sealed record DocumentPageDiagnostic(
    int Page, string TextSource, int ElapsedMs, double? Confidence, string? Reason);

// 5) 表格结构中性 seam（字段见 §4.5，不依赖 Sdcb）
public sealed record DocumentTableStructure(
    IReadOnlyList<string> Tokens, IReadOnlyList<DocumentTableCellBox> Cells,
    int ImageWidth, int ImageHeight)
{
    public required int CropX { get; init; }
    public required int CropY { get; init; }
}
public sealed record DocumentTableCellBox(double Left, double Top, double Right, double Bottom);

// 6) 流水线版本
public const int Version = 3;
```

### 5.2 `DocumentExtractionLimitsFactory.cs`

`ApplyRagSwitches` 追加 `Ocr = rag.Ocr.ToProfile()`；`Ai:Rag:Ocr:*` 与 `Ai:Rag:Layout:*` 只在本处映射一次（保持"配置 → limits 唯一出口"）。`DocumentExtractionLimits` 的构造改为命名参数，避免位置参数继续膨胀。

### 5.3 缓存与索引摘要

- `CachedDocumentTextExtractor.BuildKey`：保留现有 limits 字段（含扁平开关与 `OcrModelSize`），**追加** `OcrProfile.DigestKey`（含 `ModelSize`），并把 `DocumentExtractionPipeline.Version` 提到键首——两者都不可省（v1.0 的“替代逐字段”表述作废）。
- `AiKnowledgeIndexer.ComputeIndexDigest`：`limits.Ocr` 进入序列化对象即自动携带 profile digest；日志额外记录 `OcrProfileDigest`。`PipelineVersion=3` 使全部旧摘要失效（项目未发布，不写迁移）。
- `AiKnowledgeExtractionDiagnostics` 扩展：`OcrAverageConfidence`、`LowConfidencePages`（逗号分隔）、`DegradedReasons`（逗号分隔，去重后截断 500 字符）；`AiKnowledgeDocument` 增加对应列（CodeFirst 自动同步），运维查询 DTO 一并透出。

---

## 六、配置键与校验

### 6.1 新增配置

> **归并策略（v1.1 修订）**：既有扁平键 `Ai:Rag:OcrModelSize` / `OrientationCorrectionEnabled` / `UnwarpEnabled` / `SealRecognitionEnabled` / `LayoutAnalysisEnabled` **保留不动**（存量消费方与校验继续有效）；以下新节只承载新增旋钮，由 `DocumentExtractionLimitsFactory.ApplyRagSwitches` 单点映射进 `limits.Ocr` / `limits.Layout`。`ModelSize` 同时出现在 profile 内以保证缓存/索引摘要稳定。

`Ai:Rag:Ocr`：

| 键 | 类型 | 默认 | 说明 |
| --- | --- | --- | --- |
| `Backend` | string | `Cpu` | `Cpu`/`Vulkan`/`Metal`/`Auto`；只作用于 det/cls/rec |
| `Concurrency` | int | `2` | 全局并发 OCR 调用上限，同时作为单文档页面 worker 数 |
| `LineWorkerCount` | int | `0` | 0 = 组件默认（min(核数,4)） |
| `DetIntraOpThreads` | int | `0` | 0 = 组件自动 |
| `PreprocessWorkerCount` | int | `0` | 0 = 组件自动 |
| `DetLimitSideLength` | int | `960` | det 输入长边上限 |
| `DetBoxThreshold` | double | `0.45` | det 框阈值 |
| `DetUnclipRatio` | double | `1.6` | det 扩张比 |
| `DetMaxCandidates` | int | `3000` | det 最大候选框 |
| `RecBatchLines` | int | `0` | 0 = 组件默认（CPU 逐行、GPU 16） |
| `SpaceGapRatio` | double | `0` | 像素空格恢复；0 关闭 |
| `PageTimeoutSeconds` | int | `60` | 页级协作超时 |
| `LowConfidenceThreshold` | double | `0.6` | 低置信页判定，仅诊断 |

`Ai:Rag:Layout`：

| 键 | 类型 | 默认 | 说明 |
| --- | --- | --- | --- |
| `ScoreThreshold` | double | `0.5` | 版面区域分数阈值 |
| `Concurrency` | int | `1` | 版面/表格分类/表格结构全局并发上限 |
| `MaxTablesPerPage` | int | `12` | 单页表格结构识别上限 |

### 6.2 校验（`ConfigConsistencyValidator`）

- `Backend` 枚举合法；非 macOS 平台配置 `Metal` → Warning。
- `Concurrency` 1..16；`Layout:Concurrency` 1..4；`PageTimeoutSeconds` 5..600；阈值区间 0..1 / 1..3；`DetLimitSideLength` 32..4096；`DetMaxCandidates` 1..10000。
- 非法值一律 `Error` 拒绝启动（不允许"写错就静默用默认"，与 `OcrModelSize` 的处理一致）。
- `LayoutAnalysisEnabled=false && MaxTablesPerPage>0` 不告警（版面关时表格结构本来就不会跑）。

### 6.3 配置登记

同步修改：`backend/appsettings.Shared.json`（带中文注释的默认值）、`backend/config.manifest.json`（逐键登记消费方）、`docs/需求说明-05-AI.md`（能力与配置说明）。

---

## 七、实现落点与删除清单

### 7.1 文件级落点

| 文件 | 动作 |
| --- | --- |
| `backend/framework/MudAdmin.Api.Contracts/Documents/IDocumentTextExtractor.cs` | 修改：`OcrExecutionProfile`、limits 档位、`OcrTextLine.Score`、`DocumentSection.Confidence`、诊断扩展、`PageTimeout`、`Version=3` |
| `backend/framework/MudAdmin.Api.Contracts/Documents/DocumentExtractionLimitsFactory.cs` | 修改：映射 `Ai:Rag:Ocr` / `Ai:Rag:Layout`（含从扁平键写入 `ModelSize`） |
| `backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs` | 修改：`AiRagOcrOptions`、`AiRagLayoutOptions`（挂在 `AiRagOptions` 下） |
| `backend/framework/MudAdmin.Documents/Extraction/PaddleOcrEngine.cs` | 重写：档位映射、并发闸门、印章 `Lazy` 加载、置信度透传、档位日志 |
| `backend/framework/MudAdmin.Documents/Extraction/DocumentTextExtractor.cs` | 重写：页面流水线、`ExtractBudget`（TimeProvider + lock）、阶段降级、乱码兜底、per-page 诊断、置信度聚合 |
| `backend/framework/MudAdmin.Api.Contracts/Documents/IDocumentLayoutAnalyzer.cs` | 修改：`DocumentLayoutTable.Structure` seam |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/DocumentLayoutAnalyzer.cs` | 修改：`ScoreThreshold`、`MaxTablesPerPage`、并发闸门、降级原因返回、识别成功回填 `Structure` |
| `backend/framework/MudAdmin.Documents/Extraction/Layout/PageNormalizer.cs` | 修改：展平预算判定由调用方传入（或暴露剩余预算委托），不改变职责 |
| `backend/framework/MudAdmin.Documents/Extraction/Tables/TableGridBuilder.cs` | 拆分：文字匹配删除（移交 `TableOfficialRenderer` + 官方 `Merge`）；纯几何网格保留并改名 `TableGeometryGrid.cs` |
| `backend/framework/MudAdmin.Documents/Extraction/Tables/TableGeometryGrid.cs` | 新增：cell 框起止聚类 → 行列/跨度 → `DocumentLayoutTable`（不含文字匹配） |
| `backend/framework/MudAdmin.Documents/Extraction/Tables/TableHtmlWriter.cs` | 删除 |
| `backend/framework/MudAdmin.Documents/Extraction/Tables/TableMarkdownWriter.cs` | 删除 |
| `backend/framework/MudAdmin.Documents/Extraction/Tables/TableGridText.cs` | 删除（`PaddleOcrLine → PaddleOcrTableText` 适配并入 `TableOfficialRenderer`） |
| `backend/framework/MudAdmin.Documents/Extraction/Tables/TableOfficialRenderer.cs` | 新增：重建组件结构/文本 → 官方 `Merge` → 统一 `Section.Html`/`Text` 口径 |
| `backend/framework/MudAdmin.Documents/Extraction/Tables/TableHtmlText.cs` | 新增：官方 HTML → 行优先纯文本（可选 HTML→Markdown 纯渲染） |
| `backend/framework/MudAdmin.Documents/Extraction/CachedDocumentTextExtractor.cs` | 修改：键改 `OcrProfile.DigestKey` |
| `backend/framework/MudAdmin.Infrastructure/Configuration/ConfigConsistencyValidator.cs` | 修改：新键校验 |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Application/Indexing/AiKnowledgeIndexer.cs` | 修改：摘要追加 profile digest、诊断落库、档位日志 |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Domain/AiKnowledgeDocument.cs` | 修改：诊断记录与列扩展、`ApplyDiagnostics` |
| `backend/modules/MudAdmin.Modules.AiKnowledge/Dtos/AiKnowledgeDtos.cs` / `AiKnowledgeOpsDtos.cs` / `ReadModels/AiKnowledgeOpsQueryHandlers.cs` | 修改：透出置信度与降级原因 |
| `backend/framework/MudAdmin.Documents/DocumentsServiceCollectionExtensions.cs` | 修改：`DocumentTextExtractor` 构造注入 `TimeProvider?`（可空回退 System） |
| `backend/tests/**` | 修改/新增（见第八节） |
| `backend/appsettings.Shared.json` / `backend/config.manifest.json` | 修改：新键与说明 |
| `docs/需求说明-05-AI.md` | 修改：OCR 档位、并发、诊断口径 |

### 7.2 明确删除（不留兼容）

- `PaddleOcrEngine._gate = new SemaphoreSlim(1, 1)` 与 `_sealUnavailable` 布尔标志（改为并发信号量 + `Lazy<SealLoad>`）。
- `PaddleOcrEngine.ExtractLines` 中 `Score: 0` 的硬编码。
- `DocumentTextExtractor` 的顺序 `await foreach` 页面循环（改为 Channel + worker + 有序归并）。
- `PageRun` 中跨页共享的 `List/HashSet` 可变状态（改为 per-page `PageResult`，最终单线程合并）。
- `ExtractBudget` 基于非线程安全 `HashSet` 的实现（改为 `lock` + `TimeProvider`）。
- `DocumentLayoutAnalyzer.MaxTableCropsPerPage` 常量（改为配置）。
- 自研表格匹配链路：`TableGridBuilder` 的文字匹配部分、`TableHtmlWriter`、`TableMarkdownWriter`、`TableGridText`（Markdown 如仍需，只保留基于官方 HTML 的纯渲染器 `TableHtmlToMarkdown`）；`TableGridBuilder` 的纯几何网格部分保留为 `TableGeometryGrid`。
- 乱码页"先清空再识别"的分支写法（改为"先备份、识别成功才覆盖"）。
- `DocumentExtractionPipeline.Version = 2`（升 3，旧缓存/摘要自然失效，不写迁移代码）。

---

## 八、测试与门禁

### 8.1 单元测试（离线，假引擎/假渲染器）

新增/更新：

> 说明：并发实现允许“预取”后续页，诊断中的页明细/耗时天然与串行不同；**顺序一致性只断言用户可见产物**（`Text`、`Sections` 各字段、`Truncated`），不比对 `Diagnostics` 的页级条目。

1. **并发上限**：`FakeOcrEngine` 增加同时在途计数（`Interlocked` 峰值），断言峰值恰等于 `Concurrency`（而不是“不超过”——否则测不出闸门被改为 1）；两个并发 `ExtractAsync` 共享单例引擎时也不超。
2. **顺序一致**：基线固定为 `Ocr:Concurrency=1` 的 profile（不是默认配置），同一 fixture 分别以 `=1` 与 `=N` 抽取，断言产出**完全相同的** `Sections`（文本、顺序、Page、Kind、Top/Left）与 `Truncated`；对页耗时注入随机延迟以打乱完成顺序。
3. **预算线程安全**：多 worker 同时 `TryConsume`，断言页数不超限、无重复消费、无异常；`MaxOcrPages=1` 时恰好 1 页被识别。
4. **分级降级**：使用**手动推进的 `TimeProvider`**（`ManualTimeProvider`）让预算在“版面阶段开始前”耗尽 → 断言 OCR 已执行（执行顺序在版面之前）、版面被跳过、诊断含 `layout-skipped-budget`；把预算卡在印章前 → 印章区域按正文保留；预算耗尽在整页 OCR 前 → 有文字层页保留原文并注记。
5. **乱码兜底**：文字层乱码 + OCR 预算 0 → 原文本保留，`UnreadablePages` 为空，诊断含 `garbled-kept-original`；OCR 成功 → 使用 OCR 文本。
6. **置信度**：假引擎返回 0.9/0.4 两行 → `OcrTextLine.Score` 正确、`DocumentSection.Confidence` 加权正确、`LowConfidencePages` 命中、`OcrAverageConfidence` 精度在 1e-6。
7. **表格官方合并（M3 入口门禁）**：先用同一份 `PaddleOcrTableStructure`（含 colspan/rowspan）+ 行文本，断言新链路的 `Section.Html` 与 `PaddleOcrTableRecognition.Merge` 输出逐字符一致、`Section.Text` 行优先拼接正确；该 golden 用例必须**先于**删除自研实现通过（风险表第 4 行的前置条件）。
8. **无线表回退**：分类为 `Wireless` 且结构退化 → 走聚类分支产出表格；聚类失败 → 区域文本且 `Kind=Table`。
9. **表格上限**：`MaxTablesPerPage=1` + 两页各两张表 → 第二张降级、诊断含 `table-limit`，文本不丢。
10. **页超时**：假引擎阻塞超过 `PageTimeoutSeconds` → 该页降级 `ocr-page-timeout`，其余页正常；最终失败分类为 `PageTimeout`。
11. **配置校验**：非法 `Concurrency=0` / `Backend=Gpu` 被 `ConfigConsistencyValidator` 拒绝；`config.manifest.json` 双向校验通过。
12. **缓存/摘要**：改变任一 profile 字段 → 缓存键与索引 digest 变化；仅改无关配置 → 不变。

### 8.2 真实模型冒烟（环境门控）

保留并扩展：

- `MUDADMIN_OCR_IMAGE`：单图识别 + 置信度非零。
- `MUDADMIN_LAYOUT_MODEL_SMOKE=1`：版面区域、阅读顺序、形变对象非空。
- 新增 `MUDADMIN_TABLE_SMOKE=1`：表格样例图 → 官方 `Merge` HTML 含 `<td`、单元格文本非空。
- 新增 `MUDADMIN_OCR_CONCURRENCY_SMOKE=1`：同一批 4 张图分别以并发 1 / 4 跑，断言文本结果一致、并发 4 不超时。

### 8.3 契约与架构门禁

- `ContractTests`：诊断字段新增不破坏 OpenAPI 基线（运维查询 DTO 若为对外接口需更新 baseline）。
- `ArchTests`：`DocumentTextExtractor` 注入 `TimeProvider` 后无 `DateTime.Now`；`ConfigConsumptionArchitectureTests` 通过（新键经 `IOptions`）。
- `AiKnowledgeOpsSqliteTests`：新增诊断列的映射与查询用例。

### 8.4 门禁命令

```powershell
# backend/
./tools/gate.ps1
# 发布前
./tools/gate.ps1 -Profile Full
```

前端本期无必须改动；若运维列表展示新增字段，按 `frontend/README.md` 跑 `pnpm lint && pnpm typecheck && pnpm test:unit`。

---

## 九、里程碑与工作量

| 里程碑 | 内容 | 预估 |
| --- | --- | --- |
| M1 地基 | `OcrExecutionProfile` + 配置/校验/登记；引擎并发闸门与印章 Lazy；页面 Channel 流水线；`ExtractBudget` 重写；乱码兜底 | 6 人日 |
| M2 质量闭环 | 置信度贯通、`DocumentSection.Confidence`、诊断扩展、索引/运维落库与透出、档位日志 | 3 人日 |
| M3 表格对齐 | 官方 `Merge` 接入、`Section.Text` 口径、无线表聚类回退、表格上限配置、删除自研匹配 | 4 人日 |
| M4 门禁与文档 | 单测/冒烟/摘要与缓存、`需求说明-05-AI.md` 同步、全量门禁 | 3 人日 |
| 合计 | | **≈16 人日** |

依赖顺序：M1 → M2/M3 可并行 → M4。M1 未完成前不放开并发（避免先放并发后补线程安全）。

---

## 十、风险与应对

| 风险 | 应对 |
| --- | --- |
| 并发导致内存峰值（layout 常驻 0.65–0.9 GB + N 页位图） | 默认 `Concurrency=2`、`Layout:Concurrency=1`；按 300 页扫描件压测 RSS，超过部署预算就把默认降到 1 并在文档写明 |
| 组件并发声明与实际不符 | M1 先用 `MUDADMIN_OCR_CONCURRENCY_SMOKE` 与单测验证文本一致性；出现差异立即回退到页级 1（配置可调，不改代码） |
| 同步推理无法被页超时抢占 | 页超时只在阶段间生效；文案与诊断明确"超时用于止损而非中断"；预算仍由总时长兜底 |
| 官方 `Merge` 与现有自研输出语义不同 | 先做 golden 对照（同 fixture 输出 HTML/单元格文本），确认 colspan/rowspan 与空单元格行为后再删旧实现 |
| 并发执行改变输出顺序 | 有序归并 + 顺序一致性单测（第 8.1 节第 2 条）作为硬验收 |
| 跨文档头阻塞仍在（闸门只是限流，不是公平队列） | 本期接受；在 M1 诊断中记录每页排队耗时，为后续"交互优先队列"提供数据 |
| GPU 后端默认开启后反而更慢 | 默认 `Cpu`；GPU 只在压测通过后由部署显式开启，且只作用于 det/cls/rec |

---

## 十一、验收标准

1. **性能**：以 `Ocr:Concurrency=1` 为基线，同一份 30 页扫描件在 `=2` 下墙钟下降（目标 ≥30%，仅作参考不作硬门槛）；若默认机器未达标，以实测数据回写本文件并在风险表登记，不得用“默认配置”冒充基线。结果一致性以第 8.1 节第 2 条为准。
2. **不丢内容**：构造"乱码文字层 + OCR 预算 0"用例，文本仍可见；构造 10 张表页，第 9/10 张降级但文本保留且诊断含 `table-limit`。
3. **质量可观测**：任意一次真实抽取的诊断包含 `OcrProfileDigest`、平均置信度、低置信页；运维查询接口可读取。
4. **表格基准**：样例表 `Section.Html` 与官方 `Merge` 输出一致；无线表样例走聚类分支。
5. **配置闭环**：修改 `Ocr:Concurrency` / `DetLimitSideLength` 后，缓存键与索引摘要均变化，重索引生效；非法值启动失败。
6. **门禁全绿**：后端 `./tools/gate.ps1`；发布前 `-Profile Full`。

---

## 十二、附录：关键证据索引

| 结论 | 证据 |
| --- | --- |
| 引擎全默认参数 | `PaddleOcrEngine.cs:310` |
| 全局串行信号量 | `PaddleOcrEngine.cs:47,178-193` |
| 逐页串行处理 | `DocumentTextExtractor.cs:735-753` |
| 行置信度被硬编码 0 | `PaddleOcrEngine.cs:280-282` |
| 乱码页先清空文字层 | `DocumentTextExtractor.cs:835-847` |
| 预算耗尽直接跳过页 | `DocumentTextExtractor.cs:872-878` |
| 表格上限硬编码 | `DocumentLayoutAnalyzer.cs:36,123-127` |
| 表格自研填充与 HTML | `DocumentTextExtractor.cs:987-1034` |
| 官方表格合并契约 | `TableStructurePostprocess.cs:98-140`（组件仓库） |
| 版面模型 1 GB 级常驻 | 组件 `docs/cn/document.md:41-85`、`docs/perf.md:65` |
| GPU 基准（medium 约 10.9×） | 组件 `README.md:162-178`、`docs/perf.md:15` |
| `PaddleOcrAll` 并发安全声明 | 组件 `PaddleOcrAll.cs:15-18` |
| `LineWorkerCount` 默认 min(核数,4) | 组件 `PPOCRTypes.cs:158`、`Parallelism.cs:10,37-44` |
| `RecBatchLines` 显式 0 会关掉 GPU 自动批处理 | 组件 `PPOCRTypes.cs:183-190`、`PaddleOcrAll.cs:146-147` |
| 诊断落库现状 | `AiKnowledgeDocument.cs:474-495` |
| 配置单点映射 | `DocumentExtractionLimitsFactory.cs:20-56` |
| 配置校验现状 | `ConfigConsistencyValidator.cs:326-340` |
