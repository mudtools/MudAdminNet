using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// PDF 整页渲染（docs/需求说明-06-AI知识库.md §4.1）：
/// 文字转曲/扫描件无文字层时，渲染是第四级识别的唯一输入，必须产出合法 PNG 且失败不抛异常。
/// </summary>
public class PdfPageRendererTests
{
    private const byte PngMagic0 = 0x89;
    private const byte PngMagic1 = 0x50;
    private const byte PngMagic2 = 0x4E;
    private const byte PngMagic3 = 0x47;

    [Fact]
    public async Task 无文字层的页也应渲染出PNG()
    {
        var images = await new PdfPageRenderer(NullLogger<PdfPageRenderer>.Instance).RenderAsync(BuildPdf([null]), [1], 150);

        var image = Assert.Single(images);
        Assert.Equal(1, image.Page);
        Assert.Equal("image/png", image.MimeType);
        Assert.True(image.Bytes.Length > 8);
        Assert.Equal([PngMagic0, PngMagic1, PngMagic2, PngMagic3], image.Bytes.Take(4));
        // 几何是“文字层页也要渲染一次拿版面”的前提：缺几何的图无法把版面/行框换算回页面坐标
        Assert.True(image.HasGeometry);
        Assert.InRange(image.PageWidth, 594, 596);   // A4 显示宽 595.28pt
        Assert.InRange(image.PageHeight, 841, 843);
        Assert.InRange(image.PixelWidth, 1230, 1250);  // 595.28pt × 150/72 ≈ 1240px
    }

    [Fact]
    public async Task 非法字节应返回空集合且不抛异常()
    {
        var images = await new PdfPageRenderer(NullLogger<PdfPageRenderer>.Instance).RenderAsync(new byte[] { 1, 2, 3, 4 }, [1], 150);

        Assert.Empty(images);
    }

    [Fact]
    public async Task 越界页号应跳过()
    {
        var images = await new PdfPageRenderer(NullLogger<PdfPageRenderer>.Instance).RenderAsync(BuildPdf("hello"), [5], 150);

        Assert.Empty(images);
    }

    [Fact]
    public async Task 空页号集合不应打开文档()
    {
        var images = await new PdfPageRenderer(NullLogger<PdfPageRenderer>.Instance).RenderAsync(BuildPdf("hello"), [], 150);

        Assert.Empty(images);
    }

    [Fact]
    public async Task 多页请求应按页号升序返回()
    {
        var images = await new PdfPageRenderer(NullLogger<PdfPageRenderer>.Instance).RenderAsync(BuildPdf("one", "two"), [2, 1], 72);

        Assert.Equal([1, 2], images.Select(image => image.Page));
        Assert.IsType<DocumentPageImage>(images[0]);
    }

    /// <summary>
    /// 生成最小 PDF；每页一个参数，null 表示该页无文本层。
    /// <para>
    /// 文本一律用仓库内置的 Noto 字体<b>嵌入</b>，不用 Standard-14：渲染非内嵌字体时 PdfPig 会去宿主
    /// 系统字体目录按名查找字体，宿主存在无法解析的字体文件时查找抛异常、整页渲染被跳过——
    /// 那属于宿主环境问题，与本用例要验证的"渲染与页序"无关，嵌入字体让结论只取决于代码。
    /// </para>
    /// </summary>
    private static byte[] BuildPdf(params string?[] texts)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddTrueTypeFont(EmbeddedFont);
        foreach (var text in texts)
        {
            var page = builder.AddPage(PageSize.A4);
            if (text is not null)
            {
                page.AddText(text, 12, new PdfPoint(25, 700), font);
            }
        }
        return builder.Build();
    }

    /// <summary>内置字体（MudAdmin.Documents 的内嵌资源，与 PDF 导出用的是同一份）。</summary>
    private static readonly byte[] EmbeddedFont = LoadEmbeddedFont();

    private static byte[] LoadEmbeddedFont()
    {
        const string resource = "MudAdmin.Documents.Pdf.Fonts.NotoSansSC-VF.ttf";
        using var stream = typeof(PdfPageRenderer).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"未找到内置字体资源：{resource}");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
