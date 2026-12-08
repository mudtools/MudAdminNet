using System.IO.Compression;
using System.Text;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;
using MudAdmin.UnitTests.TestDoubles;

using NPOI.SS.Util;
using NPOI.XSSF.UserModel;
using NPOI.XWPF.UserModel;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace MudAdmin.UnitTests;

/// <summary>
/// 对话附件文本抽取（docs/需求说明-05-AI.md）：
/// 全部用代码生成最小样例（NPOI / PdfPig），不引入二进制测试资产。
/// </summary>
public class DocumentTextExtractorTests
{
    /// <summary>
    /// 默认关掉 OCR（页数预算 0）：这些用例只验证文字层/结构化抽取，
    /// 不应为模型加载与推理付时间（OCR 阶梯由专用用例与渲染器用例覆盖）。
    /// </summary>
    private static DocumentTextExtractor Create(int maxFileChars = 32000, int maxPdfPages = 200,
        IDocumentPageRenderer? renderer = null, int maxOcrPages = 0, int ocrBudgetSeconds = 60,
        IPdfLayoutAnalyzer? layoutAnalyzer = null, IDocumentOcrEngine? ocrEngine = null)
        => new(Options.Create(new AiOptions
        {
            Attachment = new AiAttachmentOptions
            {
                MaxFileChars = maxFileChars,
                MaxPdfPages = maxPdfPages,
                PdfOcrMaxPages = maxOcrPages,
                PdfOcrBudgetSeconds = ocrBudgetSeconds,
            }
        }), renderer ?? new RecordingPageRenderer(), layoutAnalyzer ?? new NoopPdfLayoutAnalyzer(),
            ocrEngine ?? new FakeOcrEngine());

    /// <summary>渲染桩：默认不出图，只记录是否被调用（验证预算为 0 时不付渲染成本）。</summary>
    private sealed class RecordingPageRenderer : IDocumentPageRenderer
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<DocumentPageImage>>([]);
        }
    }

    [Fact]
    public async Task C2_txt应能抽取文本()
    {
        var bytes = Encoding.UTF8.GetBytes("第一行\r\n第二行");

        var result = await Create().ExtractAsync(bytes, "说明.txt");

        Assert.True(result.Success);
        Assert.Equal("第一行\n第二行", result.Text);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task C2_带BOM的文本应正确解码()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("你好")).ToArray();

        var result = await Create().ExtractAsync(bytes, "a.md");

        Assert.True(result.Success);
        Assert.Equal("你好", result.Text);
    }

    [Fact]
    public async Task C2_超长应截断()
    {
        var result = await Create(maxFileChars: 5)
            .ExtractAsync(Encoding.UTF8.GetBytes("0123456789"), "a.txt");

        Assert.True(result.Success);
        Assert.True(result.Truncated);
        Assert.Equal("01234", result.Text);
    }

    [Fact]
    public async Task C2_空文本应失败()
    {
        var result = await Create().ExtractAsync(Encoding.UTF8.GetBytes("   \r\n "), "a.txt");

        Assert.False(result.Success);
        Assert.Contains("未包含可提取的文本", result.Error);
    }

    [Fact]
    public async Task C2_非法扩展名应拒绝()
    {
        var result = await Create().ExtractAsync(Encoding.UTF8.GetBytes("x"), "a.exe");

        Assert.False(result.Success);
        Assert.Contains("暂不支持", result.Error);
    }

    [Fact]
    public async Task C2_docx应能抽取文本()
    {
        using var document = new XWPFDocument();
        document.CreateParagraph().CreateRun().SetText("Word 正文");
        using var stream = new MemoryStream();
        document.Write(stream);

        var result = await Create().ExtractAsync(stream.ToArray(), "报告.docx");

        Assert.True(result.Success);
        Assert.Contains("Word 正文", result.Text);
    }

    [Fact]
    public async Task C2_xlsx应能抽取单元格()
    {
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var row = sheet.CreateRow(0);
        row.CreateCell(0).SetCellValue("单元格内容");
        row.CreateCell(1).SetCellValue(42);
        using var stream = new MemoryStream();
        workbook.Write(stream);

        var result = await Create().ExtractAsync(stream.ToArray(), "台账.xlsx");

        Assert.True(result.Success, result.Error);
        Assert.Contains("[Sheet1]", result.Text);
        Assert.Contains("单元格内容", result.Text);
        Assert.Contains("42", result.Text);
    }

    [Fact]
    public async Task C2_xlsx多级表头应按层级拼接且每行自带列名()
    {
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var firstHeader = sheet.CreateRow(0);
        firstHeader.CreateCell(0).SetCellValue("地区");
        sheet.AddMergedRegion(new CellRangeAddress(0, 0, 0, 1));
        firstHeader.CreateCell(2).SetCellValue("指标");
        var secondHeader = sheet.CreateRow(1);
        secondHeader.CreateCell(0).SetCellValue("省");
        secondHeader.CreateCell(1).SetCellValue("市");
        secondHeader.CreateCell(2).SetCellValue("数量");
        var data = sheet.CreateRow(2);
        data.CreateCell(0).SetCellValue("浙江");
        data.CreateCell(1).SetCellValue("杭州");
        data.CreateCell(2).SetCellValue("42");
        using var stream = new MemoryStream();
        workbook.Write(stream);

        var result = await Create().ExtractAsync(stream.ToArray(), "台账.xlsx");

        Assert.True(result.Success, result.Error);
        Assert.Contains("地区-省", result.Text);
        Assert.Contains("地区-市", result.Text);
        Assert.Contains("指标-数量", result.Text);
        Assert.Contains("浙江\t杭州\t42", result.Text);
    }

    [Fact]
    public async Task C2_pdf应能抽取文本()
    {
        var result = await Create().ExtractAsync(BuildPdf("hello pdf"), "文档.pdf");

        Assert.True(result.Success);
        Assert.Contains("hello", result.Text);
    }

    [Fact]
    public async Task C2_扫描件PDF应给出可操作文案与不可读页()
    {
        var result = await Create().ExtractAsync(BuildPdf([null]), "扫描件.pdf");

        Assert.False(result.Success);
        Assert.Equal([1], result.UnreadablePages);
        Assert.Contains("扫描件", result.Error);
        Assert.Contains("截图", result.Error);
    }

    [Fact]
    public async Task C2_混合型PDF应保留可读页并标记不可读页()
    {
        var result = await Create().ExtractAsync(BuildPdf("hello pdf", null), "混合.pdf");

        Assert.True(result.Success, result.Error);
        Assert.Contains("hello", result.Text);
        Assert.Equal([2], result.UnreadablePages);
        Assert.NotNull(result.Note);
        Assert.Contains("2", result.Note);
    }

    [Fact]
    public async Task C2_OCR预算为0时不应触发整页渲染()
    {
        var renderer = new RecordingPageRenderer();

        var result = await Create(renderer: renderer, ocrEngine: new FakeOcrEngine { IsAvailable = true })
            .ExtractAsync(BuildPdf([null]), "扫描件.pdf");

        Assert.False(result.Success);
        Assert.Equal(0, renderer.Calls);
        Assert.Equal([1], result.UnreadablePages);
        Assert.Equal(DocumentOcrFailureKind.BudgetExhausted, result.OcrFailureKind);
    }

    [Fact]
    public async Task C2_损坏PDF应转可读文案()
    {
        var result = await Create().ExtractAsync(new byte[] { 1, 2, 3, 4 }, "损坏.pdf");

        Assert.False(result.Success);
        Assert.Contains("文件解析失败", result.Error);
    }

    [Fact]
    public async Task 版面分析未应用时应保持原文顺序且不产生注记()
    {
        var result = await Create().ExtractAsync(BuildPdf("hello pdf"), "文档.pdf");

        Assert.True(result.Success, result.Error);
        Assert.False(result.LayoutApplied);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task 版面分析生效时应标记且不把降级原因写进用户注记()
    {
        var analyzer = new AppliedPdfLayoutAnalyzer();

        var result = await Create(layoutAnalyzer: analyzer).ExtractAsync(BuildPdf("hello pdf"), "文档.pdf");

        Assert.True(result.Success, result.Error);
        Assert.True(result.LayoutApplied);
        Assert.Equal(1, analyzer.Calls);
        // 版面端口的诊断注记只进日志：模型缺失时输出必须与现状逐位一致，不得混进面向用户的 Note。
        Assert.Null(result.Note);
    }

    /// <summary>版面分析生效桩：只标记 Applied，不改动任何正文（重排由推理资产接线后承担）。</summary>
    private sealed class AppliedPdfLayoutAnalyzer : IPdfLayoutAnalyzer
    {
        public int Calls { get; private set; }

        public bool IsAvailable => true;

        public PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, int maxPages,
            IReadOnlyCollection<int> pages, CancellationToken ct = default)
        {
            Calls++;
            return new PdfLayoutAnalysisResult(true, "stub");
        }
    }

    /// <summary>生成最小 PDF；每页一个参数，<paramref name="texts"/> 为 null 的页无文本层（模拟扫描/转曲页）</summary>
    private static byte[] BuildPdf(params string?[] texts)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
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
}

/// <summary>
/// 抽取能力增强（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.3）：
/// 旧格式/不可读格式可读提示、字节超限前置拒绝、pptx 零依赖读取。
/// </summary>
public sealed class DocumentTextExtractorEnhancementTests
{
    private static DocumentTextExtractor Build() => new(Options.Create(new AiOptions()),
        new NoopPageRenderer(), new NoopPdfLayoutAnalyzer(), new FakeOcrEngine());

    private sealed class NoopPageRenderer : IDocumentPageRenderer
    {
        public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DocumentPageImage>>([]);
    }

    [Fact]
    public async Task 旧Office格式返回可读提示()
    {
        var result = await Build().ExtractAsync(new byte[] { 1, 2, 3 }, "a.doc");

        Assert.False(result.Success);
        Assert.Contains("旧格式", result.Error);
    }

    [Fact]
    public async Task 压缩包与音视频返回不可读提示()
    {
        var result = await Build().ExtractAsync(new byte[] { 1, 2, 3 }, "a.zip");

        Assert.False(result.Success);
        Assert.Contains("不属于可读文档", result.Error);
    }

    [Fact]
    public async Task 字节超限时在进入解析前拒绝()
    {
        var result = await Build().ExtractAsync(new byte[2048], "a.docx",
            new DocumentExtractionLimits(1000, 10, MaxBytes: 1024));

        Assert.False(result.Success);
        Assert.Contains("读取上限", result.Error);
    }

    [Fact]
    public async Task Pptx按页抽取文本并打页标题()
    {
        var result = await Build().ExtractAsync(BuildPptx("第一页标题"), "a.pptx");

        Assert.True(result.Success, result.Error);
        Assert.Contains("第一页标题", result.Text);
        Assert.Single(result.Sections);
        Assert.False(result.OcrApplied);
    }

    private static byte[] BuildPptx(string text)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            var entry = archive.CreateEntry("ppt/slides/slide1.xml");
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, Encoding.UTF8);
            writer.Write(
                "<p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" "
                + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><p:cSld><p:spTree>"
                + "<p:sp><p:txBody><a:p><a:r><a:t>" + text + "</a:t></a:r></a:p></p:txBody></p:sp>"
                + "</p:spTree></p:cSld></p:sld>");
        }
        return buffer.ToArray();
    }
}

