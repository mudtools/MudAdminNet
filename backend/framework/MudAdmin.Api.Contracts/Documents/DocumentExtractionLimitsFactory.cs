using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 配置 → <see cref="DocumentExtractionLimits"/> 的<b>唯一</b>映射点（docs/需求说明-06-AI知识库.md §7.2）。
/// <para>
/// 为什么必须单点：抽取结果缓存键与索引 digest 都按“生效值”计算。
/// 一旦附件路径、索引路径各自映射一遍，很容易出现“索引器以为版面开着、抽取器按关闭执行”，
/// 于是改了开关 digest 不变、旧分段被静默复用（比崩溃更难查）。
/// 因此这里只做两件事：<b>体积/页数/DPI 的来源选择</b> 与 <b>Rag 开关 + 模型规格的统一附加</b>。
/// </para>
/// <para>
/// 放在 Contracts 而不是 Documents：索引模块只允许引用 SharedKernel / Api.Contracts /
/// Infrastructure.Abstractions（ArchTests 门禁），拿不到 Documents 内部类型；
/// 而映射需要同时读 <see cref="AiAttachmentOptions"/> 与 <see cref="AiRagOptions"/>，
/// 只有 Contracts 这一层能同时看见二者。
/// </para>
/// </summary>
public static class DocumentExtractionLimitsFactory
{
    /// <summary>
    /// 对话附件 / 文档工具路径：体积、页数、DPI 取附件配置（元数据上更贴近用户单次上传）。
    /// </summary>
    public static DocumentExtractionLimits ForAttachment(AiAttachmentOptions attachment, AiRagOptions rag)
        // 附件链路只用 Text（对话上下文），绝不为它付视觉模型成本：区域描述强制关闭。
        => ApplyRagSwitches(new DocumentExtractionLimits(attachment.MaxFileChars, attachment.MaxPdfPages,
            MaxOcrPages: attachment.PdfOcrMaxPages,
            OcrBudgetSeconds: attachment.PdfOcrBudgetSeconds,
            RenderDpi: attachment.PdfRenderDpi), rag) with { RegionDescriptionEnabled = false };

    /// <summary>
    /// 知识库索引路径：页数/时长/DPI 由文档解析档位（Basic/Enhanced/Vision）决定，
    /// 由调用方算好传入；<b>开关与模型规格仍来自同一份全局配置</b>，不许各写一套。
    /// </summary>
    public static DocumentExtractionLimits ForIndex(AiRagOptions rag, int maxOcrPages, int ocrBudgetSeconds,
        int renderDpi)
        => ApplyRagSwitches(new DocumentExtractionLimits(rag.MaxDocumentChars, rag.MaxPdfPages,
            MaxOcrPages: maxOcrPages, OcrBudgetSeconds: ocrBudgetSeconds, RenderDpi: renderDpi), rag);

    /// <summary>
    /// 追加 Rag 侧抽取语义开关与模型规格（所有路径共用，保证 digest 口径一致）。
    /// <para>
    /// 自带体积/页数策略的调用方（如远程文件工具的 <c>RemoteFile:MaxChars</c>）必须经本方法附加开关，
    /// 否则“配置里关了版面/印章，工具路径却照旧打开”这类不一致只能靠读代码才能发现。
    /// </para>
    /// </summary>
    public static DocumentExtractionLimits ApplyRagSwitches(DocumentExtractionLimits limits, AiRagOptions rag)
        => limits with
        {
            OcrModelSize = DocumentOcrModelSizeParser.Parse(rag.OcrModelSize),
            Ocr = BuildOcrProfile(rag),
            Layout = BuildLayoutProfile(rag),
            LayoutAnalysisEnabled = rag.LayoutAnalysisEnabled,
            OrientationCorrectionEnabled = rag.OrientationCorrectionEnabled,
            UnwarpEnabled = rag.UnwarpEnabled,
            SealRecognitionEnabled = rag.SealRecognitionEnabled,
            RegionDescriptionEnabled = rag.RegionDescriptionEnabled,
            RegionDescribeModel = rag.RegionDescribeModel,
            RegionDescribeMaxCount = rag.RegionDescribeMaxCount,
            RegionDescribeBudgetSeconds = rag.RegionDescribeBudgetSeconds,
        };

    /// <summary>
    /// OCR 执行档位（docs/需求说明-06-AI知识库.md §4.2）：新旋钮取 <c>Ai:Rag:Ocr</c>，模型规格取既有扁平键
    /// <c>Ai:Rag:OcrModelSize</c>；空配置回退 <see cref="OcrExecutionProfile"/> 默认值。
    /// <para>
    /// <b>公开给引擎复用</b>：<c>PaddleOcrEngine</c> 是进程级单例、启动即固定旋钮，
    /// 必须与抽取 limits 用同一份映射，否则会出现“引擎按 A 档加载、缓存键按 B 档计算”。
    /// </para>
    /// </summary>
    public static OcrExecutionProfile BuildOcrProfile(AiRagOptions rag)
    {
        var ocr = rag.Ocr ?? new AiRagOcrOptions();
        return new OcrExecutionProfile(
            ModelSize: DocumentOcrModelSizeParser.Parse(rag.OcrModelSize),
            Backend: OcrBackendKindParser.Parse(ocr.Backend),
            Concurrency: ocr.Concurrency,
            LineWorkerCount: ocr.LineWorkerCount,
            DetIntraOpThreads: ocr.DetIntraOpThreads,
            PreprocessWorkerCount: ocr.PreprocessWorkerCount,
            DetLimitSideLength: ocr.DetLimitSideLength,
            DetBoxThreshold: ocr.DetBoxThreshold,
            DetUnclipRatio: ocr.DetUnclipRatio,
            DetMaxCandidates: ocr.DetMaxCandidates,
            RecBatchLines: ocr.RecBatchLines,
            SpaceGapRatio: ocr.SpaceGapRatio,
            PageTimeoutSeconds: ocr.PageTimeoutSeconds,
            LowConfidenceThreshold: ocr.LowConfidenceThreshold);
    }

    /// <summary>
    /// 版面/表格执行档位：取 <c>Ai:Rag:Layout</c>，空配置回退 <see cref="DocumentLayoutProfile"/> 默认值。
    /// 同样公开给版面分析器复用，保证闸门与阈值口径一致。
    /// </summary>
    public static DocumentLayoutProfile BuildLayoutProfile(AiRagOptions rag)
    {
        var layout = rag.Layout ?? new AiRagLayoutOptions();
        return new DocumentLayoutProfile(layout.ScoreThreshold, layout.Concurrency, layout.MaxTablesPerPage);
    }
}

/// <summary>
/// <see cref="OcrBackendKind"/> 解析的唯一入口（docs/需求说明-06-AI知识库.md §6.2）：
/// 非法值不在此吞掉（回退默认会让“配置写错”变成静默降级），由
/// <c>ConfigConsistencyValidator</c> 在启动期拒绝；此处只做大小写无关匹配，无法识别即抛。
/// </summary>
public static class OcrBackendKindParser
{
    /// <summary>严格解析；<paramref name="value"/> 为空时取默认 <see cref="OcrBackendKind.Cpu"/>。</summary>
    /// <exception cref="ArgumentOutOfRangeException">取值不在 Cpu/Auto/Vulkan/Metal 内。</exception>
    public static OcrBackendKind Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return OcrBackendKind.Cpu;
        }
        return Enum.TryParse<OcrBackendKind>(value.Trim(), ignoreCase: true, out var backend)
               && Enum.IsDefined(backend)
            ? backend
            : throw new ArgumentOutOfRangeException(nameof(value), value,
                "Ocr:Backend 只能是 Cpu / Auto / Vulkan / Metal");
    }

    /// <summary>宽松判定（配置校验用）：能否解析为合法后端。</summary>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }
        return Enum.TryParse<OcrBackendKind>(value.Trim(), ignoreCase: true, out var backend)
               && Enum.IsDefined(backend);
    }
}
