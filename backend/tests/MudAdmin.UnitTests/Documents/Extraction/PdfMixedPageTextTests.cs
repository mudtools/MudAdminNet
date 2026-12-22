using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class PdfMixedPageTextTests
{
    // 私有区码位即 PdfGarbledTextDetector 认定的乱码字符，这里显式转义避免源码混入不可见字符
    private const string Garbled = "\uE000\uE001";

    [Fact]
    public void 全部行可信或全部乱码都不算混合页()
    {
        var reliable = new List<TextSpan> { Span("可信正文", 10, 10), Span("第二行", 10, 40) };
        var garbled = new List<TextSpan> { Span(Garbled, 10, 10), Span(Garbled, 10, 40) };

        Assert.False(PdfMixedPageText.IsMixed(reliable));
        Assert.False(PdfMixedPageText.IsMixed(garbled));
        Assert.False(PdfMixedPageText.IsMixed([]));
    }

    [Fact]
    public void 可信与乱码并存即混合页()
    {
        var spans = new List<TextSpan> { Span("可信正文", 10, 10), Span(Garbled, 10, 40) };

        Assert.True(PdfMixedPageText.IsMixed(spans));
    }

    [Fact]
    public void 合并保留可信行并把识别行补进乱码区域()
    {
        var textLayer = new List<TextSpan>
        {
            Span("可信", 10, 10),
            Span("正文", 40, 10),
            Span(Garbled, 10, 40),
        };
        var ocr = new List<TextSpan> { Span("识别补充", 10, 70) };

        var merged = PdfMixedPageText.Merge(textLayer, ocr);

        Assert.Contains(merged, span => span.Text == "可信");
        Assert.Contains(merged, span => span.Text == "正文");
        Assert.DoesNotContain(merged, span => span.Text == Garbled);
        Assert.Contains(merged, span => span.Text == "识别补充");
    }

    [Fact]
    public void 与可信文字同位的识别行不重复收录()
    {
        var textLayer = new List<TextSpan>
        {
            Span("可信正文", 10, 10, 90, 20),
            Span(Garbled, 10, 40),
        };
        var ocr = new List<TextSpan> { Span("重复识别", 12, 12, 88, 18), Span("别处识别", 10, 80, 70, 90) };

        var merged = PdfMixedPageText.Merge(textLayer, ocr);

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, span => span.Text == "可信正文");
        Assert.Contains(merged, span => span.Text == "别处识别");
        Assert.DoesNotContain(merged, span => span.Text == "重复识别");
    }

    [Fact]
    public void 无乱码块时原样返回可信片段()
    {
        var textLayer = new List<TextSpan> { Span("可信正文", 10, 10) };

        var merged = PdfMixedPageText.Merge(textLayer, [Span("识别行", 10, 60)]);

        Assert.Equal(["可信正文"], merged.Select(span => span.Text));
    }

    [Fact]
    public void 页文本按自上而下自左而右拼行()
    {
        var spans = new List<TextSpan>
        {
            Span("右", 80, 10),
            Span("下", 10, 40),
            Span("左", 10, 10),
        };

        Assert.Equal("左右\n下", PdfMixedPageText.BuildPageText(spans));
    }

    private static TextSpan Span(string text, double left, double top, double right = 60, double? bottom = null)
        => new(text, left, top, right, bottom ?? top + 10);
}
