using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.UnitTests.TestDoubles;

/// <summary>
/// 版面分析桩：模型资产缺失时的降级语义（未应用、无诊断注记）。
/// </summary>
internal sealed class NoopPdfLayoutAnalyzer : IPdfLayoutAnalyzer
{
    public bool IsAvailable => false;

    public PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, int maxPages,
        IReadOnlyCollection<int> pages, CancellationToken ct = default)
        => new(false);
}
