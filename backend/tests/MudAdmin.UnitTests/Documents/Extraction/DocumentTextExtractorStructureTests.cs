using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 页面结构流水线（docs/需求说明-06-AI知识库.md §5.2~§5.9 / §9.1）：
/// 假渲染 + 假版面 + 假 OCR 行框驱动"区域 → 片段"的装配，
/// 覆盖扫描页表格、图形文字、印章去重、页码位置守卫、表格降级、版面关闭与按页截断。
/// </summary>
public sealed class DocumentTextExtractorStructureTests
{
    private const double PageWidth = 595.28;
    private const double PageHeight = 841.89;

    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 5, OcrBudgetSeconds: 30);

    [Fact]
    public async Task 扫描页表格应输出网格文本与HTML且单元格文字正确()
    {
        // 2×2 有线表；结构快照为 decoder 分片 token + 裁剪相对像素框（docs/需求说明-06-AI知识库.md §4.5）
        var tokens = new[]
        {
            "<html>", "<body>", "<table>",
            "<tr>", "<td></td>", "<td></td>", "</tr>",
            "<tr>", "<td></td>", "<td></td>", "</tr>",
            "</table>", "</body>", "</html>"
        };
        var boxes = new List<DocumentTableCellBox>
        {
            new(0, 0, 150, 50),
            new(150, 0, 300, 50),
            new(0, 50, 150, 100),
            new(150, 50, 300, 100)
        };
        var table = new DocumentLayoutTable(1, 100, 100, 400, 200, 2, 2, DocumentTableKind.Wired,
        [
            new DocumentLayoutTableCell(0, 0, 1, 1, true, 100, 100, 250, 150),
            new DocumentLayoutTableCell(0, 1, 1, 1, true, 250, 100, 400, 150),
            new DocumentLayoutTableCell(1, 0, 1, 1, false, 100, 150, 250, 200),
            new DocumentLayoutTableCell(1, 1, 1, 1, false, 250, 150, 400, 200)
        ]) with
        {
            Structure = new DocumentTableStructure(tokens, boxes, 300, 100) { CropX = 100, CropY = 100 }
        };
        var layout = new DocumentLayoutPage(1,
            [Region(DocumentRegionKind.Table, "table", 100, 100, 400, 200)], [table]);
        var engine = Ocr("甲 乙 1 2",
            Line("甲", 165, 120, 185, 130),
            Line("乙", 315, 120, 335, 130),
            Line("1", 165, 170, 185, 180),
            Line("2", 315, 170, 335, 180));

        // 渲染桩 595×842px 与 A4 页面几何 1pt≈1px，裁剪起点 (100,100)
        var result = await Create(layout, engine,
            new StubPageRenderer(pixelWidth: 595, pixelHeight: 842))
            .ExtractAsync(BlankPdf(), "扫描表格.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal(DocumentSectionKind.Table, section.Kind);
        Assert.Equal("甲\t乙\n1\t2", section.Text);
        Assert.NotNull(section.Html);
        Assert.Contains("<td>甲</td>", section.Html);
        Assert.Contains("<td>2</td>", section.Html);
        // 表格区域内的文字已被结构化片段吸收，不再重复进正文
        Assert.Equal(section.Text, result.Text);
        Assert.Equal(1, result.Diagnostics!.TableCount);
    }

    [Fact]
    public async Task 表格结构退化时应输出区域文本且不丢字()
    {
        // RowCount=1：网格退化为单行，按 PRD 降级为区域文本（不再是表格 Markdown/HTML）
        var table = new DocumentLayoutTable(1, 100, 100, 400, 200, 1, 2, DocumentTableKind.Unknown,
        [
            new DocumentLayoutTableCell(0, 0, 1, 1, true, 100, 100, 250, 200),
            new DocumentLayoutTableCell(0, 1, 1, 1, true, 250, 100, 400, 200)
        ]);
        var layout = new DocumentLayoutPage(1,
            [Region(DocumentRegionKind.Table, "table", 100, 100, 400, 200)], [table]);
        var engine = Ocr("甲 乙", Line("甲", 165, 120, 185, 140), Line("乙", 315, 120, 335, 140));

        var result = await Create(layout, engine).ExtractAsync(BlankPdf(), "退化表格.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal(DocumentSectionKind.Table, section.Kind);
        Assert.Contains("甲", section.Text);
        Assert.Contains("乙", section.Text);
        Assert.Null(section.Html);
    }

    [Fact]
    public async Task 图形内文字应无条件保留()
    {
        var layout = new DocumentLayoutPage(1,
        [
            Region(DocumentRegionKind.Figure, "image", 50, 300, 300, 500),
            Region(DocumentRegionKind.Body, "text", 50, 600, 550, 700)
        ]);
        var engine = Ocr("架构图\n正文段落",
            Line("架构图", 60, 320, 160, 340),
            Line("正文段落", 60, 620, 160, 640));

        var result = await Create(layout, engine).ExtractAsync(BlankPdf(), "图形.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Equal(2, result.Sections.Count);
        Assert.Equal(DocumentSectionKind.Figure, result.Sections[0].Kind);
        Assert.Equal("架构图", result.Sections[0].Text);
        Assert.Equal(DocumentSectionKind.Body, result.Sections[1].Kind);
        Assert.Equal(1, result.Diagnostics!.FigureCount);
    }

    [Fact]
    public async Task 印章文字不应与正文重复()
    {
        var layout = SealLayout();
        var engine = Ocr("正文内容\n某某公司", Line("正文内容", 60, 120, 180, 140),
            Line("某某公司", 420, 650, 540, 700));
        engine.SealHandler = _ => new OcrRecognitionResult("某某公司");

        var result = await Create(layout, engine).ExtractAsync(BlankPdf(), "盖章.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var seal = result.Sections.Single(section => section.Kind == DocumentSectionKind.Seal);
        Assert.Equal("某某公司", seal.Text);
        // 印章文字只出现一次：正文行被印章识别结果替换，而不是两份并存
        Assert.Single(Regex.Matches(result.Text, "某某公司"));
        Assert.Contains("正文内容", result.Text);
        Assert.Equal(1, result.Diagnostics!.SealCount);
    }

    [Fact]
    public async Task 关闭印章识别时印章区域仍以印章语义保留且不丢文字()
    {
        var layout = SealLayout();
        var engine = Ocr("正文内容\n某某公司", Line("正文内容", 60, 120, 180, 140),
            Line("某某公司", 420, 650, 540, 700));

        var result = await Create(layout, engine)
            .ExtractAsync(BlankPdf(), "盖章.pdf", Limits with { SealRecognitionEnabled = false });

        Assert.True(result.Success, result.Error);
        // BUG-01：区域只要被识别就必须产出，即使是“按正文处理”的降级路径
        var seal = result.Sections.Single(section => section.Kind == DocumentSectionKind.Seal);
        Assert.Equal("某某公司", seal.Text);
        Assert.Contains("某某公司", result.Text);
        Assert.Equal(0, engine.SealCalls);
        Assert.Equal(0, result.Diagnostics!.SealCount);
    }

    [Fact]
    public async Task 纯图形区域无文字仍必产出且带版面标签与坐标()
    {
        // BUG-01：纯示意图/截图区域没有任何可识别文字，旧实现直接丢弃，图内信息在索引中彻底不存在
        var layout = new DocumentLayoutPage(1,
        [
            Region(DocumentRegionKind.Figure, "image", 50, 300, 300, 500),
            Region(DocumentRegionKind.Body, "text", 50, 600, 550, 700)
        ]);
        var engine = Ocr("正文段落", Line("正文段落", 60, 620, 160, 640));

        var result = await Create(layout, engine).ExtractAsync(BlankPdf(), "纯图形.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var figure = result.Sections.Single(section => section.Kind == DocumentSectionKind.Figure);
        Assert.Equal(string.Empty, figure.Text);
        Assert.Equal("image", figure.RegionLabel);
        // 空正文占位也要能回链版面位置，否则描述/引用无从定位
        Assert.NotNull(figure.Top);
        Assert.NotNull(figure.Left);
        Assert.Equal(1, result.Diagnostics!.FigureCount);
        // 拼接契约不变：空片段只贡献分隔符，Text 仍等于各片段换行拼接
        Assert.Equal(string.Join("\n", result.Sections.Select(section => section.Text)), result.Text);
    }

    [Fact]
    public async Task 全篇只有空白图形区域时不谎报索引成功()
    {
        var layout = new DocumentLayoutPage(1,
            [Region(DocumentRegionKind.Figure, "image", 50, 300, 300, 500)]);
        var engine = Ocr("");

        var result = await Create(layout, engine).ExtractAsync(BlankPdf(), "纯图形.pdf", Limits);

        // “必产出”不等于“无字也成功”：没有可索引文本仍必须失败并给出可操作文案
        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Contains("未包含可提取的文本", result.Error);
    }

    [Fact]
    public async Task 无版面时应对整页做一次印章识别()
    {
        // 版面不可用（模型缺失/关闭）：印章退回整页检测，每页至多一次
        var engine = Ocr("扫描正文", Line("扫描正文", 60, 120, 180, 140));
        engine.SealHandler = _ => new OcrRecognitionResult("某某公司");

        var result = await Create(null, engine).ExtractAsync(BlankPdf(), "无版面.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Equal(1, engine.SealCalls);
        var seal = result.Sections.Single(section => section.Kind == DocumentSectionKind.Seal);
        Assert.Equal("某某公司", seal.Text);
        Assert.Contains("seal-whole-page", result.Diagnostics!.DegradedReasons);
    }

    [Fact]
    public async Task 页码只在页眉页脚带丢弃且页中数字保留()
    {
        var layout = new DocumentLayoutPage(1,
        [
            // 页脚带内的 "12"：页码 → 丢弃
            Region(DocumentRegionKind.PageNumber, "number", 250, 780, 350, 810),
            // 页中的 "2024"：表格年份 → 必须保留
            Region(DocumentRegionKind.PageNumber, "number", 100, 410, 200, 430),
            Region(DocumentRegionKind.HeaderFooter, "header", 100, 20, 400, 50)
        ]);
        var engine = Ocr("页眉\n2024\n12",
            Line("页眉", 100, 25, 200, 45),
            Line("2024", 100, 410, 200, 430),
            Line("12", 250, 780, 350, 810));

        var result = await Create(layout, engine).ExtractAsync(BlankPdf(), "页码.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal("2024", section.Text);
    }

    [Fact]
    public async Task 版面关闭时OCR行框仍给出页内坐标()
    {
        var engine = Ocr("扫描正文", Line("扫描正文", 60, 120, 180, 140));

        var result = await Create(null, engine).ExtractAsync(BlankPdf(), "无版面.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Equal(DocumentSectionKind.Body, section.Kind);
        Assert.False(result.LayoutApplied);
        Assert.InRange(section.Left!.Value, 55, 65);
        Assert.InRange(section.Top!.Value, 115, 145);
        // 版面桩的不可用原因被登记进诊断（生产环境为具体模型/配置原因）
        Assert.Equal(["测试桩：版面分析未启用"], result.Diagnostics!.DegradedReasons);
    }

    [Fact]
    public async Task 超过字符上限应立即停止后续页且已产出内容完整()
    {
        var renderer = new StubPageRenderer();
        var engine = Ocr("一二三四五六七八九十", Line("一二三四五六七八九十", 60, 120, 300, 140));
        var extractor = new DocumentTextExtractor(Options.Create(new AiOptions()), renderer,
            new NoopPageNormalizer(), new NoopDocumentLayoutAnalyzer(), engine,
            NullLogger<DocumentTextExtractor>.Instance);

        // 每页 10 字，上限 15：第 2 页越界后不再渲染第 3 页
        var result = await extractor.ExtractAsync(ThreeBlankPagesPdf(), "长文档.pdf",
            Limits with { MaxChars = 15 });

        Assert.True(result.Success, result.Error);
        Assert.True(result.Truncated);
        Assert.Equal(15, result.Text.Length);
        // 并发流水线下渲染端可能已产出在途页，但截断点之后的页不会进入结果与字符统计
        Assert.Equal(2, result.OcrPages.Count);
        Assert.Equal([1, 2], result.OcrPages);
    }

    [Fact]
    public async Task 诊断应记录流水线版本与结构统计()
    {
        var layout = new DocumentLayoutPage(1,
            [Region(DocumentRegionKind.Body, "text", 50, 300, 550, 700)]);
        var engine = Ocr("正文", Line("正文", 60, 320, 160, 340));

        var result = await Create(layout, engine).ExtractAsync(BlankPdf(), "诊断.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var diagnostics = result.Diagnostics!;
        Assert.Equal(DocumentExtractionPipeline.Version, diagnostics.PipelineVersion);
        Assert.Equal("Small", diagnostics.OcrModel);
        Assert.Equal(1, diagnostics.StructurePages);
        Assert.True(result.LayoutApplied);
    }

    private static DocumentTextExtractor Create(DocumentLayoutPage? layout, FakeOcrEngine engine,
        IDocumentPageRenderer? renderer = null)
        => new(Options.Create(new AiOptions()), renderer ?? new StubPageRenderer(), new NoopPageNormalizer(),
            new NoopDocumentLayoutAnalyzer
            {
                IsAvailable = layout is not null,
                Handler = layout is null ? null : _ => layout,
            }, engine, NullLogger<DocumentTextExtractor>.Instance);

    private static FakeOcrEngine Ocr(string text, params OcrTextLine[] lines)
        => new() { IsAvailable = true, Handler = _ => new OcrRecognitionResult(text, Lines: lines) };

    /// <summary>版面：正文一块 + 印章一块（印章框在右下角）。</summary>
    private static DocumentLayoutPage SealLayout()
        => new(1,
        [
            Region(DocumentRegionKind.Body, "text", 50, 100, 400, 600),
            Region(DocumentRegionKind.Seal, "seal", 400, 600, 560, 760)
        ]);

    private static DocumentLayoutRegion Region(DocumentRegionKind kind, string label,
        double left, double top, double right, double bottom)
        => new(kind, label, 0.9, left, top, right, bottom);

    /// <summary>页面 pt → OCR 行框（归一化坐标，左上原点）。</summary>
    private static OcrTextLine Line(string text, double left, double top, double right, double bottom)
        => new(text, left / PageWidth, top / PageHeight, right / PageWidth, bottom / PageHeight, 0.9);

    /// <summary>单页无文字层的 A4：走 OCR 页路径。</summary>
    private static byte[] BlankPdf() => PdfBuilder(1);

    private static byte[] ThreeBlankPagesPdf() => PdfBuilder(3);

    private static byte[] PdfBuilder(int pages)
    {
        var builder = new PdfDocumentBuilder();
        for (var index = 0; index < pages; index++)
        {
            builder.AddPage(PageSize.A4);
        }
        return builder.Build();
    }
}
