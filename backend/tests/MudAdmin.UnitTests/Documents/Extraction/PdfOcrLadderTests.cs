using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class PdfOcrLadderTests
{
    [Fact]
    public void 无文字失败分类按优先级收敛()
    {
        var run = new PdfPageRun();

        Assert.Equal(DocumentOcrFailureKind.EngineUnavailable,
            PdfOcrLadder.ResolveNoTextFailureKind(false, 1, [], run));
        Assert.Equal(DocumentOcrFailureKind.BudgetExhausted,
            PdfOcrLadder.ResolveNoTextFailureKind(true, 1, [], run));
        Assert.Equal(DocumentOcrFailureKind.NoTextFound,
            PdfOcrLadder.ResolveNoTextFailureKind(true, 0, [], run));

        run.Merge(PdfPageOutcome.None(1, 10, "ocr-page-timeout", new PdfPageTally(),
            timeout: true, corrupted: true));
        Assert.Equal(DocumentOcrFailureKind.PageTimeout,
            PdfOcrLadder.ResolveNoTextFailureKind(true, 0, [], run));
    }

    [Fact]
    public void 损坏页在无超时页时归类为损坏()
    {
        var run = new PdfPageRun();
        run.Merge(PdfPageOutcome.None(1, 10, "ocr-failed", new PdfPageTally(), corrupted: true));

        Assert.Equal(DocumentOcrFailureKind.Corrupted,
            PdfOcrLadder.ResolveNoTextFailureKind(true, 0, [], run));
    }

    [Fact]
    public void 已有识别页时不按引擎不可用或预算耗尽归类()
    {
        var run = new PdfPageRun();

        Assert.Equal(DocumentOcrFailureKind.NoTextFound,
            PdfOcrLadder.ResolveNoTextFailureKind(false, 1, [1], run));
    }

    [Theory]
    [InlineData(DocumentOcrFailureKind.EngineUnavailable, "本地 OCR 组件不可用")]
    [InlineData(DocumentOcrFailureKind.BudgetExhausted, "OCR 识别预算已用尽")]
    [InlineData(DocumentOcrFailureKind.PageTimeout, "部分页面识别超时")]
    [InlineData(DocumentOcrFailureKind.Corrupted, "无法解码的页面")]
    [InlineData(DocumentOcrFailureKind.NoTextFound, "已尝试整页识别")]
    public void 失败文案对应用户可操作原因(DocumentOcrFailureKind kind, string expected)
    {
        Assert.Contains(expected, PdfOcrLadder.BuildNoTextError(kind));
    }

    [Fact]
    public void 无异常页时附加提示为空()
    {
        Assert.Null(PdfOcrLadder.BuildNote([], 0, new PdfPageRun()));
    }

    [Fact]
    public void 不可读页提示区分预算跳过与普通失败()
    {
        var run = new PdfPageRun();

        var plain = PdfOcrLadder.BuildNote([2, 3], 0, run);
        var budget = PdfOcrLadder.BuildNote([2, 3], 1, run);

        Assert.Equal("第 2、3 页未能识别文字，内容可能不完整", plain);
        Assert.Equal("第 2、3 页未能识别文字（其中 1 页超出识别预算未处理），内容可能不完整", budget);
    }

    [Fact]
    public void 页数截断提示单独成句且指向实际页数上限()
    {
        var note = PdfOcrLadder.BuildNote([], 0, new PdfPageRun(), pageCountTruncated: true,
            pageCountLimit: 2);

        Assert.Equal("文档页数超出上限，仅解析前 2 页", note);
    }

    [Fact]
    public void 字符截断与页数截断并存时截断提示置于最前()
    {
        var note = PdfOcrLadder.BuildNote([3], 0, new PdfPageRun(), pageCountTruncated: true,
            pageCountLimit: 2, charTruncated: true);

        Assert.StartsWith("文档页数超出上限，仅解析前 2 页；已超出字符上限，仅保留前段内容", note);
        Assert.EndsWith("第 3 页未能识别文字，内容可能不完整", note);
    }

    [Fact]
    public void 乱码页提示区分已改用图像识别与保留原文字层()
    {
        var run = new PdfPageRun();
        run.Merge(PdfPageOutcome.Ocr(1, [], 10, null,
            new PdfPageTally { GarbledCleared = { 1 }, GarbledKept = { 2 } }));

        var note = PdfOcrLadder.BuildNote([], 0, run);

        Assert.Equal(
            "第 1 页检测到字体编码异常，已改用图像识别；第 2 页检测到字体编码异常，但本地 OCR 不可用或无法表达该文字，已保留原文字层",
            note);
    }
}
