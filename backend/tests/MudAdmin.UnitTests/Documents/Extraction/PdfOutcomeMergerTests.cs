using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// PDF 结果归并器：字符截断点、可读页统计与全篇无文本的失败分类。
/// </summary>
public sealed class PdfOutcomeMergerTests
{
    private static readonly DocumentExtractionLimits Limits = new(10_000, 10);

    [Fact]
    public void 未超字符上限不应标记截断()
    {
        using var overflow = new CancellationTokenSource();
        var run = new PdfPipelineRun([Outcome(1, "一页文本")], [1], false);

        var result = Merge(run, overflow, maxChars: 100);

        Assert.True(result.Success);
        Assert.False(result.Truncated);
        Assert.Contains("一页文本", result.Text);
        Assert.False(overflow.IsCancellationRequested);
    }

    [Fact]
    public void 超出字符上限应截断并通知流水线停止渲染()
    {
        using var overflow = new CancellationTokenSource();
        var run = new PdfPipelineRun([Outcome(1, "第一页内容"), Outcome(2, "第二页内容")], [1, 2], false);

        var result = Merge(run, overflow, maxChars: 5);

        Assert.True(result.Success);
        Assert.True(result.Truncated);
        Assert.True(overflow.IsCancellationRequested);
        Assert.Contains("字符上限", result.Note);
    }

    [Fact]
    public void 页数截断仍应产出前N页并标记提示()
    {
        using var overflow = new CancellationTokenSource();
        var run = new PdfPipelineRun([Outcome(1, "第一页内容"), Outcome(2, "第二页内容")], [1, 2], true);

        var result = Merge(run, overflow, maxPdfPages: 2);

        Assert.True(result.Success);
        Assert.Contains("第一页内容", result.Text);
        Assert.Contains("第二页内容", result.Text);
        Assert.True(result.Truncated);
        Assert.Contains("仅解析前 2 页", result.Note);
        // 页数截断不得触发字符止损，否则流水线会被误取消
        Assert.False(overflow.IsCancellationRequested);
    }

    [Fact]
    public void 全篇无文本且引擎不可用应按引擎不可用失败()
    {
        using var overflow = new CancellationTokenSource();
        var run = new PdfPipelineRun([Outcome(1, ""), Outcome(2, "")], [1, 2], false);

        var result = Merge(run, overflow, engineAvailable: false);

        Assert.False(result.Success);
        Assert.Equal(DocumentOcrFailureKind.EngineUnavailable, result.OcrFailureKind);
        Assert.Equal([1, 2], result.UnreadablePages);
    }

    [Fact]
    public void 全篇无文本但预算耗尽应按预算耗尽失败()
    {
        using var overflow = new CancellationTokenSource();
        var run = new PdfPipelineRun([Skipped(1)], [1], false);

        var result = Merge(run, overflow, engineAvailable: true);

        Assert.False(result.Success);
        Assert.Equal(DocumentOcrFailureKind.BudgetExhausted, result.OcrFailureKind);
    }

    private static DocumentTextResult Merge(PdfPipelineRun run, CancellationTokenSource overflow,
        int maxChars = 10_000, bool engineAvailable = true, int maxPdfPages = 10)
    {
        var clock = TimeProvider.System;
        var merger = new PdfOutcomeMerger(clock, NullLogger.Instance);
        return merger.Merge(run, Limits with { MaxChars = maxChars, MaxPdfPages = maxPdfPages },
            engineAvailable, clock.GetTimestamp(), overflow);
    }

    private static PdfPageOutcome Outcome(int page, string text)
        => new(page, "TextLayer",
            string.IsNullOrWhiteSpace(text) ? [] : [new DocumentSection(text, Page: page)],
            0, 1, null, false, false, new PdfPageTally());

    private static PdfPageOutcome Skipped(int page)
        => new(page, "None", [], 1, 0, "budget-skipped", false, false, new PdfPageTally());
}
