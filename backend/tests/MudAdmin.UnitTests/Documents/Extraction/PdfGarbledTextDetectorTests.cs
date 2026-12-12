using MudAdmin.Documents.Extraction;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// PDF 乱码检测（FR-A3）：字符级、文本级与子集字体编码三类判定。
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

    [Fact]
    public void 中文与ASCII混排应判定为OCR可表达()
    {
        Assert.True(PdfGarbledTextDetector.CanOcrRepresent("第一章 概述 Introduction 2026"));
    }

    [Fact]
    public void 空白与空文本应判定为OCR可表达()
    {
        Assert.True(PdfGarbledTextDetector.CanOcrRepresent(null));
        Assert.True(PdfGarbledTextDetector.CanOcrRepresent("   \r\n\t "));
    }

    [Fact]
    public void 西里尔与谚文占比过高应判定为OCR不可表达()
    {
        // 本地模型是中文 OCR：西里尔/谚文不在字母表内，覆盖率远低于 0.8。
        Assert.False(PdfGarbledTextDetector.CanOcrRepresent("Привет мир 안녕하세요"));
    }

    [Fact]
    public void 少量不可表达字符不应放弃整页文字层()
    {
        // 覆盖率仍高于阈值时保留"可 OCR 表达"，避免为几个外来字符清空整页文字层。
        Assert.True(PdfGarbledTextDetector.CanOcrRepresent("这是一段中文正文，其中夹杂 Ω 与 π 两个符号。"));
    }

    [Fact]
    public void 覆盖率阈值可调且低于阈值时不可表达()
    {
        const string text = "中文中文中文Ω";
        Assert.True(PdfGarbledTextDetector.CanOcrRepresent(text));
        Assert.False(PdfGarbledTextDetector.CanOcrRepresent(text, 0.95));
    }
}
