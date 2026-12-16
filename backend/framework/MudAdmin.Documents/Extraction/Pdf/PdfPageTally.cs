using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 单页运行计数：worker 线程独占、无锁写入；消费端 <see cref="PdfPageRun"/> 单线程归并，彻底消除跨页共享可变状态。
/// </summary>
internal sealed class PdfPageTally
{
    private readonly List<string> _reasons = [];
    private readonly HashSet<string> _reasonSet = new(StringComparer.Ordinal);

    /// <summary>该页文字来源（None / TextLayer / Ocr / EmbeddedImage）。</summary>
    public string TextSource { get; set; } = "None";

    public HashSet<int> OcrPages { get; } = [];

    public List<int> GarbledCleared { get; } = [];

    public List<int> GarbledKept { get; } = [];

    public int StructurePages { get; set; }

    public int TableCount { get; set; }

    public int FigureCount { get; set; }

    public int SealCount { get; set; }

    public int OrientationPages { get; set; }

    public int UnwarpPages { get; set; }

    public int BudgetSkipped { get; set; }

    public double ConfidenceSum { get; set; }

    public int ConfidenceChars { get; set; }

    /// <summary>低于阈值的识别行数（只报数，不删行）。</summary>
    public int LowConfidenceLines { get; set; }

    public int DescribedRegionCount { get; set; }

    public int SkippedRegionCount { get; set; }

    public List<string> Reasons => _reasons;

    /// <summary>把页内降级原因压成单个诊断串（去重、分号分隔）。</summary>
    public static string? ConsolidateReason(PdfPageTally tally)
        => tally.Reasons.Count == 0 ? null : string.Join(';', tally.Reasons);

    /// <summary>登记降级原因（去重，避免 200 页同一原因刷满诊断）。</summary>
    public void Reason(string reason)
    {
        if (reason.Length > 0 && _reasonSet.Add(reason))
        {
            _reasons.Add(reason);
        }
    }

    /// <summary>累计 OCR 行加权置信度与低置信行数（只报数，不删行）</summary>
    public void AddConfidence(IReadOnlyList<OcrTextLine>? lines, double lowConfidenceThreshold)
    {
        if (lines is null || lines.Count == 0)
        {
            return;
        }
        foreach (var line in lines)
        {
            var weight = Math.Max(1, line.Text.Length);
            ConfidenceSum += line.Score * weight;
            ConfidenceChars += weight;
            if (line.Score < lowConfidenceThreshold)
            {
                LowConfidenceLines++;
            }
        }
    }
}
