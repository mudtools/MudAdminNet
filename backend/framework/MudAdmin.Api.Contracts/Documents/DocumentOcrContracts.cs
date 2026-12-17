namespace MudAdmin.Api.Contracts.Documents;

/// <summary>OCR 失败分类：让消费方按原因给出可操作文案，而不是混成一句。</summary>
public enum DocumentOcrFailureKind
{
    /// <summary>非 OCR 原因（成功、格式不支持、与识别无关的解析失败）。</summary>
    None = 0,

    /// <summary>本地 OCR 引擎不可用（模型资产缺失/加载失败），<b>不应消费任何预算</b>。</summary>
    EngineUnavailable = 1,

    /// <summary>OCR 页数或时长预算耗尽，仍有页面未处理。</summary>
    BudgetExhausted = 2,

    /// <summary>OCR 已执行但没有产出文本（图片质量/扫描内容不含文字）。</summary>
    NoTextFound = 3,

    /// <summary>图片格式暂不支持（旧版 TIFF 等解码器缺失）。</summary>
    Unsupported = 4,

    /// <summary>图片/位图无法解码（损坏、加密或像素规模超出安全上限）。</summary>
    Corrupted = 5,

    /// <summary>单页处理超过 <see cref="OcrExecutionProfile.PageTimeoutSeconds"/> 未完成（协作式超时，阶段间生效）。</summary>
    PageTimeout = 6,
}

/// <summary>
/// OCR 文本行框：归一化到图片宽高、左上角原点。区域归属、单元格填充与阅读顺序的唯一坐标来源。
/// </summary>
public sealed record OcrTextLine(string Text, double Left, double Top, double Right, double Bottom, double Score);

/// <summary>单张图片的识别结果；<see cref="Text"/> 非空即成功，否则由 <see cref="FailureKind"/> 说明原因。</summary>
public sealed record OcrRecognitionResult(string? Text, DocumentOcrFailureKind FailureKind = DocumentOcrFailureKind.None,
    IReadOnlyList<OcrTextLine>? Lines = null);

/// <summary>
/// 本地 OCR 引擎端口：解码与推理失败一律以 <see cref="OcrRecognitionResult.FailureKind"/> 返回，仅取消向上抛。
/// </summary>
public interface IDocumentOcrEngine
{
    /// <summary>引擎是否可用；false 时调用方不得尝试 OCR，也不得消费预算。</summary>
    bool IsAvailable { get; }

    /// <summary>不可用原因（已加载成功时为 null），供日志与诊断。</summary>
    string? UnavailableReason { get; }

    /// <summary>识别图片字节中的文字（整页文本 + 行框）。</summary>
    Task<OcrRecognitionResult> RecognizeAsync(ReadOnlyMemory<byte> imageBytes, CancellationToken ct = default);

    /// <summary>
    /// 识别印章图片中的文字（弧形排布）：结果只经此方法产出，<b>绝不追加到</b>
    /// <see cref="RecognizeAsync"/> 的文本末尾。
    /// </summary>
    Task<OcrRecognitionResult> RecognizeSealAsync(ReadOnlyMemory<byte> imageBytes, CancellationToken ct = default);
}
