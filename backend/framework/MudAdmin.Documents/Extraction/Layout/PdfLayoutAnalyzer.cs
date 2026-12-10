using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Tables;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.DocLayoutV4;
using Sdcb.SimdPaddleOCR.Models.TableStructure;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Rendering.Skia;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// PDF 版面/表格分析（FR-A1/A2）：SimdPaddleOCR 3.0 内置模型适配器。
/// <para>
/// <b>版面</b>：PP-DocLayoutV4 逐页检测正文/标题/表格/图/页眉页脚/印章等区域，类别映射回
/// 抽取链路既有语义（title / plain text / table / figure / figure_caption / table_caption / abandon），
/// 坐标由渲染像素还原为页面 pt；抽取链路据此重排阅读顺序。
/// </para>
/// <para>
/// <b>表格</b>：对版面命中的 table 区域裁剪后跑 SLANet_plus 结构识别，
/// 单元格框按行/列聚类成 <see cref="PdfTableGrid"/>，由抽取链路填文字并输出 Markdown/HTML。
/// </para>
/// <para>
/// <b>失败不扩散</b>：模型加载失败/单页推理异常一律降级为“未应用”，绝不伪造版面结果；
/// 打开失败与逐页异常都只跳过，不中断整篇抽取。
/// </para>
/// </summary>
public sealed partial class PdfLayoutAnalyzer(
    IOptions<AiOptions> options,
    ILogger<PdfLayoutAnalyzer> logger) : IPdfLayoutAnalyzer, IDisposable
{
    private const int RenderDpi = 144;
    private const int MaxTableCropsPerPage = 8;

    private readonly AiRagOptions _rag = options.Value.Rag;
    private readonly Lazy<LayoutLoad> _load = new(() => LoadModels(logger),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <inheritdoc />
    public bool IsAvailable => _rag.LayoutAnalysisEnabled;

    /// <inheritdoc />
    public PdfLayoutAnalysisResult Analyze(ReadOnlyMemory<byte> content, int maxPages,
        IReadOnlyCollection<int> pages, CancellationToken ct = default)
    {
        if (!_rag.LayoutAnalysisEnabled)
        {
            // 部署侧主动关闭：不算降级，不产生诊断噪音。
            return new PdfLayoutAnalysisResult(false);
        }
        var targets = pages.Where(page => page > 0 && (maxPages <= 0 || page <= maxPages))
            .Distinct().Order().ToList();
        if (targets.Count == 0)
        {
            // 只有扫描/转曲页（无文字层）时无需版面重排：不打开、不渲染，直接跳过。
            return new PdfLayoutAnalysisResult(false, "无文字层页，跳过版面分析");
        }
        if (content.Length == 0)
        {
            return new PdfLayoutAnalysisResult(false, "PDF 内容为空，跳过版面分析");
        }
        var load = _load.Value;
        if (load.Layout is null)
        {
            return new PdfLayoutAnalysisResult(false, load.Reason ?? "版面模型加载失败，已回退原文顺序");
        }

        try
        {
            var layoutPages = new List<PdfLayoutPage>();
            var tables = new List<PdfTableGrid>();

            using var document = PdfDocument.Open(content.ToArray(), SkiaRenderingParsingOptions.Instance);
            document.AddSkiaPageFactory();
            var pageCount = document.NumberOfPages;
            var scale = RenderDpi / 72f;
            foreach (var number in targets.Where(number => number <= pageCount))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    DetectPage(document, number, scale, load, layoutPages, tables, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // 单页推理失败只跳过该页：其余页按正常版面结果处理
                    Log.PageFailed(logger, number, exception);
                }
            }

            return new PdfLayoutAnalysisResult(true, null,
                layoutPages.Count > 0 ? layoutPages : null,
                tables.Count > 0 ? tables : null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log.AnalysisFailed(logger, exception);
            return new PdfLayoutAnalysisResult(false, "版面分析执行失败，已回退原文顺序");
        }
    }

    private static void DetectPage(PdfDocument document, int number, float scale, LayoutLoad load,
        List<PdfLayoutPage> pages, List<PdfTableGrid> tables, CancellationToken ct)
    {
        var page = document.GetPage(number);
        // 旋转页的文字坐标与渲染坐标不共线，重排会破坏顺序：整体跳过该页
        if (page.Rotation.Value != 0)
        {
            return;
        }

        using var png = document.GetPageAsPng(number, scale, 100);
        using var decoded = SKBitmap.Decode(png);
        if (decoded is null || decoded.Width == 0 || decoded.Height == 0)
        {
            return;
        }

        using var bitmap = ToOpaqueBgra(decoded);
        // 渲染像素 → 页面 pt（左上原点、y 向下）
        var ptPerPixel = (float)page.Width / bitmap.Width;
        var detected = load.Layout!.Detect(bitmap.GetPixelSpan(), bitmap.Width, bitmap.Height,
            bitmap.RowBytes, ImagePixelFormat.Bgra32);
        if (detected.Length == 0)
        {
            return;
        }

        var regions = detected
            .Select(region => new PdfLayoutRegion(MapLabel(region.Label), region.Score,
                region.X1 * ptPerPixel, region.Y1 * ptPerPixel,
                region.X2 * ptPerPixel, region.Y2 * ptPerPixel))
            .ToList();
        RelabelFigureTitles(regions);
        pages.Add(new PdfLayoutPage(number, regions));

        if (load.Table is null)
        {
            return;
        }

        var pixelsPerPoint = 1 / ptPerPixel;
        foreach (var region in regions.Where(region => region.Label == "table")
                     .OrderByDescending(region => (region.Right - region.Left) * (region.Bottom - region.Top))
                     .Take(MaxTableCropsPerPage))
        {
            ct.ThrowIfCancellationRequested();
            var grid = DetectTable(load.Table, bitmap, number, region, pixelsPerPoint);
            if (grid is not null)
            {
                tables.Add(grid);
            }
        }
    }

    /// <param name="pixelsPerPoint">渲染像素/页面 pt。</param>
    private static PdfTableGrid? DetectTable(PaddleOcrTableStructureRecognizer table, SKBitmap pageBitmap,
        int number, PdfLayoutRegion region, float pixelsPerPoint)
    {
        var left = (int)Math.Floor(region.Left * pixelsPerPoint);
        var top = (int)Math.Floor(region.Top * pixelsPerPoint);
        var right = (int)Math.Ceiling(region.Right * pixelsPerPoint);
        var bottom = (int)Math.Ceiling(region.Bottom * pixelsPerPoint);
        left = Math.Clamp(left, 0, pageBitmap.Width - 1);
        top = Math.Clamp(top, 0, pageBitmap.Height - 1);
        right = Math.Clamp(right, left + 1, pageBitmap.Width);
        bottom = Math.Clamp(bottom, top + 1, pageBitmap.Height);
        if (right - left < 8 || bottom - top < 8)
        {
            return null;
        }

        using var crop = new SKBitmap(new SKImageInfo(right - left, bottom - top,
            SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(crop))
        {
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(pageBitmap);
            canvas.DrawImage(image,
                new SKRect(left, top, right, bottom),
                new SKRect(0, 0, crop.Width, crop.Height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }

        var structure = table.Recognize(crop.GetPixelSpan(), crop.Width, crop.Height,
            crop.RowBytes, ImagePixelFormat.Bgra32);
        if (structure.Cells.Length == 0)
        {
            return null;
        }

        var cells = new List<TableCellBox>(structure.Cells.Length);
        foreach (var cell in structure.Cells)
        {
            var x1 = Math.Clamp(cell.X1, 0, crop.Width);
            var y1 = Math.Clamp(cell.Y1, 0, crop.Height);
            var x2 = Math.Clamp(cell.X2, x1, crop.Width);
            var y2 = Math.Clamp(cell.Y2, y1, crop.Height);
            if (x2 > x1 && y2 > y1)
            {
                cells.Add(new TableCellBox(x1, y1, x2, y2));
            }
        }
        // 裁剪图像素 → 页面 pt：偏移到表格区域后按 pt/px 缩放
        return TableGridBuilder.Build(number, cells, region.Left, region.Top, 1 / pixelsPerPoint);
    }

    /// <summary>PP-DocLayoutV4（与 V3 共用的 25 类）→ 抽取链路既有类别语义。</summary>
    internal static string MapLabel(string label) => label switch
    {
        "doc_title" or "paragraph_title" => "title",
        "figure_title" => "figure_caption",
        "image" or "chart" or "header_image" or "footer_image" => "figure",
        "header" or "footer" => "abandon",
        "table" => "table",
        _ => "plain text",
    };

    /// <summary>
    /// 版面模型用同一个 <c>figure_title</c> 表示图注与表注：按中心距离把更靠近表格的标题改判为
    /// <c>table_caption</c>，供 <c>TableHtmlWriter</c> 输出 <c>&lt;caption&gt;</c>。
    /// </summary>
    internal static void RelabelFigureTitles(List<PdfLayoutRegion> regions)
    {
        var tables = regions.Where(region => region.Label == "table").ToList();
        if (tables.Count == 0)
        {
            return;
        }
        var figures = regions.Where(region => region.Label == "figure").ToList();
        for (var index = 0; index < regions.Count; index++)
        {
            var caption = regions[index];
            if (caption.Label != "figure_caption")
            {
                continue;
            }
            var tableDistance = tables.Min(table => CenterDistance(caption, table));
            var figureDistance = figures.Count == 0
                ? double.MaxValue
                : figures.Min(figure => CenterDistance(caption, figure));
            if (tableDistance < figureDistance)
            {
                regions[index] = caption with { Label = "table_caption" };
            }
        }
    }

    private static double CenterDistance(PdfLayoutRegion first, PdfLayoutRegion second)
    {
        var dx = first.Left + (first.Right - first.Left) / 2 - (second.Left + (second.Right - second.Left) / 2);
        var dy = first.Top + (first.Bottom - first.Top) / 2 - (second.Top + (second.Bottom - second.Top) / 2);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>统一转成不透明 BGRA8888（白底），避免透明 PNG/预乘 alpha 影响推理像素。</summary>
    private static SKBitmap ToOpaqueBgra(SKBitmap source)
    {
        var target = new SKBitmap(new SKImageInfo(source.Width, source.Height,
            SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0);
        return target;
    }

    private static LayoutLoad LoadModels(ILogger<PdfLayoutAnalyzer> logger)
    {
        PaddleOcrLayoutDetector? layout = null;
        try
        {
            using var stream = DocLayoutV4Model.OpenRead();
            layout = new PaddleOcrLayoutDetector(stream,
                new PaddleOcrLayoutDetectorOptions { Labels = DocLayoutV4Model.Labels });
        }
        catch (Exception exception)
        {
            Log.LayoutLoadFailed(logger, exception);
            return new LayoutLoad(null, null, $"版面模型加载失败：{exception.Message}");
        }

        PaddleOcrTableStructureRecognizer? table = null;
        try
        {
            using var stream = TableStructureModel.OpenRead();
            table = new PaddleOcrTableStructureRecognizer(stream, TableStructureModel.ReadDictionary());
        }
        catch (Exception exception)
        {
            Log.TableLoadFailed(logger, exception);
        }
        return new LayoutLoad(layout, table, null);
    }

    public void Dispose()
    {
        if (!_load.IsValueCreated)
        {
            return;
        }
        _load.Value.Layout?.Dispose();
        _load.Value.Table?.Dispose();
    }

    private sealed record LayoutLoad(PaddleOcrLayoutDetector? Layout,
        PaddleOcrTableStructureRecognizer? Table, string? Reason);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "PDF 版面模型加载失败，版面分析整体降级为原文顺序（不伪造结果）")]
        public static partial void LayoutLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表格结构模型加载失败，表格区域保持纯文本行拼接")]
        public static partial void TableLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "第 {Page} 页版面分析失败，该页保持原文顺序")]
        public static partial void PageFailed(ILogger logger, int page, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "PDF 版面分析执行失败，已整体回退原文顺序")]
        public static partial void AnalysisFailed(ILogger logger, Exception exception);
    }
}
