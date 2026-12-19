using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// <see cref="PdfPageOutcome"/> 具名工厂直测：来源标记与 timeout/corrupted/budgetSkipped 三个布尔语义不得张冠李戴。
/// </summary>
public sealed class PdfPageOutcomeTests
{
    private static readonly PdfPageTally Tally = new();

    [Fact]
    public void 文字层工厂应标记来源且不带跳过标记()
    {
        var outcome = PdfPageOutcome.TextLayer(3, [new DocumentSection("正文", Page: 3)], 12, null, Tally);

        Assert.Equal(3, outcome.Page);
        Assert.Equal("TextLayer", outcome.TextSource);
        Assert.Equal(0, outcome.BudgetSkipped);
        Assert.False(outcome.Timeout);
        Assert.False(outcome.Corrupted);
        Assert.Equal(12, outcome.ElapsedMs);
    }

    [Fact]
    public void 无正文工厂应支持超时与损坏具名标记()
    {
        var timeout = PdfPageOutcome.None(1, 5, "ocr-page-timeout", Tally, timeout: true);
        var corrupted = PdfPageOutcome.None(2, 6, "ocr-failed", Tally, corrupted: true);

        Assert.True(timeout.Timeout);
        Assert.False(timeout.Corrupted);
        Assert.False(corrupted.Timeout);
        Assert.True(corrupted.Corrupted);
        Assert.Equal("None", timeout.TextSource);
    }

    [Fact]
    public void OCR与内嵌位图工厂应各标记自身来源()
    {
        var ocr = PdfPageOutcome.Ocr(1, [], 7, null, Tally);
        var embedded = PdfPageOutcome.EmbeddedImage(2, [], 8, "structure-unavailable", Tally);

        Assert.Equal("Ocr", ocr.TextSource);
        Assert.Equal("EmbeddedImage", embedded.TextSource);
        Assert.False(ocr.Timeout);
        Assert.False(embedded.Corrupted);
    }

    [Fact]
    public void 预算跳过工厂应置跳过计数且来源为无正文()
    {
        var outcome = PdfPageOutcome.SkippedForBudget(4, 9, "budget-exhausted", Tally);

        Assert.Equal("None", outcome.TextSource);
        Assert.Equal(1, outcome.BudgetSkipped);
        Assert.False(outcome.Timeout);
    }

    [Fact]
    public void 失败工厂应固定原因且不产出正文()
    {
        var outcome = PdfPageOutcome.Failed(5);

        Assert.Equal("None", outcome.TextSource);
        Assert.Equal("page-failed", outcome.Reason);
        Assert.Empty(outcome.Sections);
        Assert.NotNull(outcome.Tally);
    }
}
