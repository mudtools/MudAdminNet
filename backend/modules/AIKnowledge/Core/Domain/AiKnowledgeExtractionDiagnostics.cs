using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 索引抽取诊断：把 OCR 覆盖页与不可读页随完成命令落到文档行，
/// 治理端据此展示「OCR ×N」徽标与不可读页提示。
/// </summary>
/// <param name="OcrApplied">本次是否由 OCR 产出文本。</param>
/// <param name="OcrPages">OCR 产出文本的页号清单。</param>
/// <param name="UnreadablePages">未能识别文字的页号清单。</param>
/// <param name="OcrFailureKind">最近一次 OCR/解析失败分类。</param>
/// <param name="OcrAverageConfidence">OCR 平均置信度。</param>
/// <param name="LowConfidenceLines">低于阈值的识别行数。</param>
/// <param name="LowConfidencePages">低置信页码清单。</param>
/// <param name="DegradedReasons">降级原因汇总。</param>
[NonPersistentDomainType]
public sealed record AiKnowledgeExtractionDiagnostics(
    bool OcrApplied,
    string? OcrPages = null,
    string? UnreadablePages = null,
    DocumentOcrFailureKind OcrFailureKind = DocumentOcrFailureKind.None,
    double? OcrAverageConfidence = null,
    int LowConfidenceLines = 0,
    string? LowConfidencePages = null,
    string? DegradedReasons = null)
{
    /// <summary>由 OCR 页号清单与流水线诊断构造抽取诊断。</summary>
    public static AiKnowledgeExtractionDiagnostics FromPages(IReadOnlyList<int> ocrPages,
        IReadOnlyList<int> unreadablePages, DocumentOcrFailureKind ocrFailureKind =
            DocumentOcrFailureKind.None, DocumentExtractionDiagnostics? pipeline = null)
        => new(ocrPages.Count > 0, Join(ocrPages), Join(unreadablePages), ocrFailureKind,
            pipeline?.OcrAverageConfidence, pipeline?.LowConfidenceLines ?? 0,
            Join(pipeline?.LowConfidencePages),
            pipeline?.DegradedReasons is { Count: > 0 } reasons ? string.Join(';', reasons) : null);

    /// <summary>从已落库的文档行还原抽取诊断。</summary>
    public static AiKnowledgeExtractionDiagnostics FromDocument(AiKnowledgeDocument document)
        => new(document.OcrApplied, document.OcrPages, document.UnreadablePages,
            ParseFailureKind(document.OcrFailureKind), document.OcrAverageConfidence, document.LowConfidenceLines,
            document.LowConfidencePages, document.DegradedReasons);

    /// <summary>解析失败分类字符串；非法值按 <c>None</c> 处理。</summary>
    private static DocumentOcrFailureKind ParseFailureKind(string? value)
        => value is not null && Enum.TryParse<DocumentOcrFailureKind>(value, out var parsed) ? parsed
            : DocumentOcrFailureKind.None;

    /// <summary>页号去重升序后拼成逗号分隔清单；空清单返回 <c>null</c>。</summary>
    private static string? Join(IReadOnlyList<int>? pages)
        => pages is not { Count: > 0 } ? null : string.Join(',', pages.Distinct().Order());
}
