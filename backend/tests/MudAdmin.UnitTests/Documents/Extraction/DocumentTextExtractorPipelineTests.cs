using System.Buffers.Binary;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 并发流水线、预算/超时降级与置信度贯通（docs/需求说明-06-AI知识库.md~）：
/// 并发上限与页序归并、时间预算耗尽、页级超时、乱码兜底、置信度诊断、表格预留降级。
/// </summary>
public sealed class DocumentTextExtractorPipelineTests
{
    private static readonly DocumentExtractionLimits Limits =
        new(10_000, 10, MaxOcrPages: 5, OcrBudgetSeconds: 30);

    [Fact]
    public async Task 并发1应按页序串行产出()
    {
        var engine = new FakeOcrEngine { IsAvailable = true, Handler = TextOf };

        var result = await Create(engine)
            .ExtractAsync(BlankPdf(3), "三页.pdf",
                Limits with { Ocr = Limits.Ocr with { Concurrency = 1 } });

        Assert.True(result.Success, result.Error);
        Assert.Equal([1, 2, 3], result.OcrPages);
        // 相邻正文段会被跨页合并，去掉分隔符后仍应严格按页序拼接
        Assert.Equal("第 1 页第 2 页第 3 页", result.Text.Replace("\n", string.Empty));
        Assert.Equal(3, engine.Calls);
        Assert.Equal(1, engine.MaxConcurrency);
    }

    [Fact]
    public async Task 并发2应限制识别峰值并保持页序归并()
    {
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            AsyncHandler = async (bytes, ct) =>
            {
                // 制造重叠：两个 worker 同时在场时峰值应达到并发上限
                await Task.Delay(80, ct);
                return TextOf(bytes);
            }
        };

        var result = await Create(engine)
            .ExtractAsync(BlankPdf(4), "四页.pdf",
                Limits with { Ocr = Limits.Ocr with { Concurrency = 2 } });

        Assert.True(result.Success, result.Error);
        Assert.Equal([1, 2, 3, 4], result.OcrPages);
        // 归并顺序与串行一致：去掉跨页合并产生的新行后按页序拼接
        Assert.Equal("第 1 页第 2 页第 3 页第 4 页", result.Text.Replace("\n", string.Empty));
        Assert.True(engine.MaxConcurrency <= 2, $"识别并发峰值 {engine.MaxConcurrency}，超过上限 2");
        Assert.True(engine.MaxConcurrency >= 2, $"识别并发峰值 {engine.MaxConcurrency}，未达到并发 2");
    }

    [Fact]
    public async Task 时间预算耗尽应跳过后续页并计入不可读()
    {
        var clock = new FakeTimeProvider();
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            AsyncHandler = async (bytes, ct) =>
            {
                // 首屏识别消耗掉全部时长预算（1s），后续页直接计入不可读、不再推理
                clock.Advance(TimeSpan.FromSeconds(2));
                await Task.Yield();
                return TextOf(bytes);
            }
        };

        var result = await Create(engine, clock)
            .ExtractAsync(BlankPdf(2), "两页.pdf",
                Limits with
                {
                    OcrBudgetSeconds = 1,
                    Ocr = Limits.Ocr with { Concurrency = 1 }
                });

        Assert.True(result.Success, result.Error);
        Assert.Equal(1, engine.Calls);
        Assert.Equal([1], result.OcrPages);
        Assert.Equal([2], result.UnreadablePages);
        Assert.Equal("第 1 页", result.Text);
        Assert.Contains("budget-exhausted", result.Diagnostics!.DegradedReasons);
        Assert.Contains(result.Diagnostics.PageIssues,
            issue => issue.Page == 2 && issue.Reason == "budget-exhausted");
    }

    [Fact]
    public async Task 乱码且本地OCR不可用时应保留原文并注记()
    {
        // (cid:N) 占位命中乱码判定；引擎不可用时不做“清空文字层”的冒险动作，保留原文字层
        var pdf = BuildPdf("(cid:12)(cid:345) ABCDEFG");
        var engine = new FakeOcrEngine { IsAvailable = false };

        var result = await Create(engine).ExtractAsync(pdf, "乱码.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        Assert.Contains("(cid:12)", section.Text);
        Assert.Equal(0, engine.Calls);
        Assert.Contains("garbled-kept-original", result.Diagnostics!.DegradedReasons);
    }

    [Fact]
    public async Task 乱码但OCR可表达时应清空文字层改走识别()
    {
        var pdf = BuildPdf("(cid:12) ABCDEFG");
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("识别正文",
                Lines: [new OcrTextLine("识别正文", 0.1, 0.1, 0.5, 0.2, 0.9)])
        };

        var result = await Create(engine).ExtractAsync(pdf, "乱码可识别.pdf", Limits);

        Assert.True(result.Success, result.Error);
        Assert.Contains("识别正文", result.Text);
        Assert.DoesNotContain("(cid:12)", result.Text);
        Assert.Equal(1, engine.Calls);
        Assert.Equal([1], result.OcrPages);
        Assert.Contains("garbled-cleared", result.Diagnostics!.DegradedReasons);
    }

    [Fact]
    public async Task 页数超上限应产出前N页并给出截断提示()
    {
        // 文字层 PDF：走 TextLayer 路径，不触发 OCR；页数上限截断不得被误判为字符截断
        var engine = new FakeOcrEngine { IsAvailable = true };

        var result = await Create(engine)
            .ExtractAsync(BuildTextPdf(3), "三页.pdf", Limits with { MaxPdfPages = 2 });

        Assert.True(result.Success, result.Error);
        Assert.True(result.Truncated);
        Assert.Contains("仅解析前 2 页", result.Note);
        Assert.Contains("Page 1", result.Text);
        Assert.Contains("Page 2", result.Text);
        Assert.DoesNotContain("Page 3", result.Text);
        Assert.Equal(0, engine.Calls);
    }

    [Fact]
    public async Task OCR行置信度应贯通到片段与诊断()
    {
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("低正常", Lines:
            [
                new OcrTextLine("低", 0.1, 0.1, 0.2, 0.2, 0.2),
                new OcrTextLine("正常", 0.3, 0.1, 0.6, 0.2, 0.9)
            ])
        };

        var result = await Create(engine).ExtractAsync(BlankPdf(1), "置信度.pdf", Limits);

        Assert.True(result.Success, result.Error);
        var section = Assert.Single(result.Sections);
        // 按字符加权：(0.2×1 + 0.9×2) / 3
        Assert.Equal((0.2 * 1 + 0.9 * 2) / 3, section.Confidence!.Value, 4);
        var diagnostics = result.Diagnostics!;
        Assert.Equal((0.2 * 1 + 0.9 * 2) / 3, diagnostics.OcrAverageConfidence!.Value, 4);
        Assert.Equal(1, diagnostics.LowConfidenceLines);
        Assert.Equal([1], diagnostics.LowConfidencePages);
    }

    [Fact]
    public async Task 剩余预算不足时表格结构应降级为区域文本且不丢内容()
    {
        var clock = new FakeTimeProvider();
        // 版面分析把剩余预算压到表格预留（1.5s）之下（模拟版面推理耗时），
        // 表格不再做结构还原，内容按正文保留
        var analyzer = new NoopDocumentLayoutAnalyzer
        {
            IsAvailable = true,
            Handler = page =>
            {
                clock.Advance(TimeSpan.FromSeconds(8.6));
                return new DocumentLayoutPage(page.Page,
                [
                    Region(DocumentRegionKind.Body, "text", 20, 100, 575, 700)
                ],
                [
                    new DocumentLayoutTable(page.Page, 100, 100, 400, 200, 2, 2, DocumentTableKind.Wired, [])
                ]);
            }
        };
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            Handler = _ => new OcrRecognitionResult("表格文字",
                Lines: [new OcrTextLine("表格文字", 0.1, 0.2, 0.5, 0.3, 0.9)])
        };

        var result = await Create(engine, clock, analyzer)
            .ExtractAsync(BlankPdf(1), "表格预算.pdf",
                Limits with
                {
                    OcrBudgetSeconds = 10,
                    Ocr = Limits.Ocr with { Concurrency = 1 }
                });

        Assert.True(result.Success, result.Error);
        Assert.Contains("表格文字", result.Text);
        Assert.Equal(0, result.Diagnostics!.TableCount);
        Assert.Contains("table-budget", result.Diagnostics.DegradedReasons);
        Assert.Contains(result.Diagnostics.PageIssues, issue => issue.Reason != null
            && issue.Reason.Contains("table-budget", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 单页超时应降级为不可读且不影响其余页()
    {
        var engine = new FakeOcrEngine
        {
            IsAvailable = true,
            AsyncHandler = async (bytes, ct) =>
            {
                // 只让第 1 页撞上页级超时（阈值 5s），其余页正常产出
                var recognition = TextOf(bytes);
                return recognition.Text!.Contains("第 1 页", StringComparison.Ordinal)
                    ? await TimeoutAsync(ct)
                    : recognition;
            }
        };

        var result = await Create(engine)
            .ExtractAsync(BlankPdf(2), "超时.pdf",
                Limits with
                {
                    Ocr = Limits.Ocr with { PageTimeoutSeconds = 5, Concurrency = 1 }
                });

        Assert.True(result.Success, result.Error);
        Assert.Equal(2, engine.Calls);
        Assert.Equal([1], result.UnreadablePages);
        Assert.Equal("第 2 页", result.Text);
        Assert.Contains("ocr-page-timeout", result.Diagnostics!.DegradedReasons);
        Assert.Contains(result.Diagnostics.PageIssues,
            issue => issue.Page == 1 && issue.Reason == "ocr-page-timeout");
    }

    /// <summary>页级超时阈值 5s（配置下限）：Delay 携带页级令牌，到期即被取消。</summary>
    private static async Task<OcrRecognitionResult> TimeoutAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(6), ct);
        return new OcrRecognitionResult("不应产出");
    }

    /// <summary>构造抽取器：编号渲染桩 + 假归一化 + 可选假版面 + 可选时钟。</summary>
    private static DocumentTextExtractor Create(FakeOcrEngine engine, FakeTimeProvider? clock = null,
        IDocumentLayoutAnalyzer? layoutAnalyzer = null)
        => DocumentExtractorFactory.Create(Options.Create(new AiOptions()), new NumberedPngPageRenderer(),
            new NoopPageNormalizer(), layoutAnalyzer ?? new NoopDocumentLayoutAnalyzer(), engine,
            timeProvider: clock);

    /// <summary>按 PNG 宽度解码页号（渲染桩把页号编进图像尺寸）。</summary>
    private static OcrRecognitionResult TextOf(byte[] imageBytes)
    {
        var width = BinaryPrimitives.ReadUInt32BigEndian(imageBytes.AsSpan(16, 4));
        return new OcrRecognitionResult($"第 {(int)width - 8} 页");
    }

    private static DocumentLayoutRegion Region(DocumentRegionKind kind, string label,
        double left, double top, double right, double bottom)
        => new(kind, label, 0.9, left, top, right, bottom);

    /// <summary>N 页无文字层的 A4：全部走 OCR 页路径。</summary>
    private static byte[] BlankPdf(int pages)
    {
        var builder = new PdfDocumentBuilder();
        for (var index = 0; index < pages; index++)
        {
            builder.AddPage(PageSize.A4);
        }
        return builder.Build();
    }

    /// <summary>N 页文字层 PDF，每页正文带页号（验证页序与页数截断）。</summary>
    private static byte[] BuildTextPdf(int pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        for (var index = 1; index <= pages; index++)
        {
            builder.AddPage(PageSize.A4).AddText($"Page {index} body", 12,
                new PdfPoint(25, 700), font);
        }
        return builder.Build();
    }

    /// <summary>单页指定文字内容（乱码用例用字面文本触发 (cid:N) 判定）。</summary>
    private static byte[] BuildPdf(string text)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText(text, 12, new PdfPoint(25, 700), font);
        return builder.Build();
    }

    /// <summary>
    /// 渲染桩：页面几何固定 A4@1px/pt，图像 PNG 的宽度编码为 <c>页号 + 8</c>，
    /// 让假引擎能从字节还原“这是第几页”，从而验证并发归并后的页序。
    /// </summary>
    private sealed class NumberedPngPageRenderer : IDocumentPageRenderer
    {
        private const double PageWidth = 595.28;
        private const double PageHeight = 841.89;

        public async IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var page in pages.Where(page => page > 0).Distinct().Order())
            {
                yield return new DocumentPageImage(page, "image/png", Png(page + 8),
                    (int)PageWidth, (int)PageHeight, PageWidth, PageHeight);
            }
        }

        public async Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
        {
            var images = new List<DocumentPageImage>();
            await foreach (var image in RenderPagesAsync(content, pages, dpi, ct))
            {
                images.Add(image);
            }
            return images;
        }

        private static byte[] Png(int size)
        {
            using var bitmap = new SKBitmap(Math.Max(1, size), Math.Max(1, size));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
            }
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 90);
            return data.ToArray();
        }
    }
}
