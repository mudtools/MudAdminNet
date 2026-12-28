namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 文档抽取上限与预算：<see cref="MaxChars"/> 字符硬上限、<see cref="MaxPdfPages"/> 解析页数上限；
/// <see cref="MaxOcrPages"/>/<see cref="OcrBudgetSeconds"/> 约束识别页数与时长，耗尽后剩余页直接不可读而非超时。
/// 全部开关必须进入索引 digest 与抽取缓存键。
/// </summary>
public sealed record DocumentExtractionLimits(int MaxChars, int MaxPdfPages, int MaxBytes = 0,
    int MaxTableRows = 20_000, int MaxOcrPages = 30, int OcrBudgetSeconds = 20, int RenderDpi = 150,
    DocumentOcrModelSize OcrModelSize = DocumentOcrModelSize.Small,
    bool LayoutAnalysisEnabled = true,
    bool OrientationCorrectionEnabled = true,
    bool UnwarpEnabled = false,
    bool SealRecognitionEnabled = true,
    bool RegionDescriptionEnabled = false,
    /// <summary>多模态引用总开关：开启后图形区域裁剪图进媒体引用，并驱动视觉描述产出。</summary>
    bool MediaRefsEnabled = false,
    string? RegionDescribeModel = null,
    int RegionDescribeMaxCount = 20,
    int RegionDescribeBudgetSeconds = 30)
{
    /// <summary>
    /// 实际生效的 OCR 执行档位：由
    /// <see cref="DocumentExtractionLimitsFactory"/> 唯一写入，必须进入缓存键与索引摘要。
    /// </summary>
    public OcrExecutionProfile Ocr { get; init; } = new();

    /// <summary>
    /// 实际生效的版面/表格执行档位（分数阈值、并发、单页表格上限）；同样进入缓存键与索引摘要。
    /// </summary>
    public DocumentLayoutProfile Layout { get; init; } = new();
}
