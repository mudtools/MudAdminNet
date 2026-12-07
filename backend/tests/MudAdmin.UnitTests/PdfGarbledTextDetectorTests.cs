using MudAdmin.Documents.Extraction;

namespace MudAdmin.UnitTests;

/// <summary>
/// PDF 乱码检测（FR-A3）：字符级、文本级与子集字体编码三类判定，
/// 算法口径对齐 RagFlow 0.27.x <c>deepdoc/parser/pdf_parser.py</c>。
/// </summary>
public class PdfGarbledTextDetectorTests
{
    [Fact]
    public void Cid占位应判为乱码()
    {
        Assert.True(PdfGarbledTextDetector.IsGarbledText("(cid:12)(cid:345)"));
    }

    [Fact]
    public void 私用区字符占比过半应判为乱码()
    {
        Assert.True(PdfGarbledTextDetector.IsGarbledText("\uE000\uE001\uE002"));
    }

    [Fact]
    public void 少量私用区字符不应整段判乱码()
    {
        Assert.False(PdfGarbledTextDetector.IsGarbledText("\uE000正常文本内容"));
    }

    [Fact]
    public void 子集字体且几乎全是ASCII标点应判为字体编码乱码()
    {
        var glyphs = Enumerable.Range(0, 30)
            .Select(_ => new PdfTextGlyph("!", "ABCDEF+SimSun"))
            .ToArray();
        Assert.True(PdfGarbledTextDetector.IsGarbledByFontEncoding(glyphs));
    }

    [Fact]
    public void 子集字体但有充足CJK输出不应判为乱码()
    {
        var glyphs = Enumerable.Range(0, 30)
            .Select(_ => new PdfTextGlyph("中", "ABCDEF+SimSun"))
            .ToArray();
        Assert.False(PdfGarbledTextDetector.IsGarbledByFontEncoding(glyphs));
    }

    [Fact]
    public void 非子集字体不应判为字体编码乱码()
    {
        var glyphs = Enumerable.Range(0, 30)
            .Select(_ => new PdfTextGlyph("!", "SimSun"))
            .ToArray();
        Assert.False(PdfGarbledTextDetector.IsGarbledByFontEncoding(glyphs));
    }

    [Fact]
    public void 字符数不足最小阈值时不判字体编码乱码()
    {
        var glyphs = Enumerable.Range(0, 10)
            .Select(_ => new PdfTextGlyph("!", "ABCDEF+SimSun"))
            .ToArray();
        Assert.False(PdfGarbledTextDetector.IsGarbledByFontEncoding(glyphs));
    }
}
