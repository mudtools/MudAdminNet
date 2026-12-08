using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Tables;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Rendering.Skia;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// PDF 版面/表格分析（FR-A1/A2）：ONNX Runtime 推理适配器。
/// <para>
/// <b>版面</b>：YOLOv10 端到端（1024×1024 → [1,N,6]，无 NMS）逐页检测标题/正文/表格/图等区域，
/// 坐标还原到页面 pt；抽取链路据此重排阅读顺序。
/// </para>
/// <para>
/// <b>表格</b>：对版面命中的 table 区域裁剪后跑 tsr（YOLOv8 640×640 → [1,4+C,Anchor]，逐类 NMS），
/// 行列带聚类成网格，由抽取链路填文字并输出 Markdown。
/// </para>
/// <para>
/// <b>失败不扩散</b>：资产缺失/加载失败/单页推理异常一律降级为“未应用”，绝不伪造版面结果；
/// 打开失败与逐页异常都只跳过，不中断整篇抽取。
/// </para>
/// </summary>
public sealed partial class PdfLayoutAnalyzer(
    IOptions<AiOptions> options,
    ILogger<PdfLayoutAnalyzer> logger) : IPdfLayoutAnalyzer
{
    private const int RenderDpi = 144;
    private const float LayoutThreshold = 0.08f;
    private const float TableThreshold = 0.4f;
    private const int MaxTableCropsPerPage = 8;

    private static readonly string[] LayoutLabels =
    [
        "title", "plain text", "abandon", "figure", "figure_caption",
        "table", "table_caption", "table_footnote", "isolate_formula", "formula_caption"
    ];

    private static readonly object StateLock = new();
    private static bool _assetWarningLogged;

    private readonly AiRagOptions _rag = options.Value.Rag;
    private readonly object _sessionLock = new();
    private YoloModelSession? _layoutSession;
    private YoloModelSession? _tableSession;
    private bool _tableMissingLogged;

    /// <inheritdoc />
    public bool IsAvailable
    {
        get
        {
            if (!_rag.LayoutAnalysisEnabled)
            {
                return false;
            }
            return ResolveAssetPath(_rag.LayoutModelPath) is { } path && File.Exists(path);
        }
    }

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
        var path = ResolveAssetPath(_rag.LayoutModelPath);
        if (path is null)
        {
            return new PdfLayoutAnalysisResult(false, "版面分析模型路径为空，已回退原文顺序");
        }
        if (!File.Exists(path))
        {
            LogAssetMissingOnce(path);
            return new PdfLayoutAnalysisResult(false,
                $"版面分析模型资产缺失（{_rag.LayoutModelPath}），已回退原文顺序");
        }

        try
        {
            var layout = GetSession(ref _layoutSession, path, 1024);
            var table = GetTableSession();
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
                    DetectPage(document, number, scale, layout, table, layoutPages, tables, ct);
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

    private static void DetectPage(PdfDocument document, int number, float scale,
        YoloModelSession layout, YoloModelSession? table,
        List<PdfLayoutPage> pages, List<PdfTableGrid> tables, CancellationToken ct)
    {
        var page = document.GetPage(number);
        // 旋转页的文字坐标与渲染坐标不共线，重排会破坏顺序：整体跳过该页
        if (page.Rotation.Value != 0)
        {
            return;
        }

        using var png = document.GetPageAsPng(number, scale, 100);
        using var bitmap = SKBitmap.Decode(png);
        if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0)
        {
            return;
        }

        var scaleX = (float)page.Width / bitmap.Width;
        var scaleY = (float)page.Height / bitmap.Height;
        var regions = Run(layout, bitmap, LayoutThreshold, LayoutLabels.Length)
            .Select(box => new PdfLayoutRegion(
                box.ClassId >= 0 && box.ClassId < LayoutLabels.Length ? LayoutLabels[box.ClassId] : "unknown",
                box.Score, box.Left * scaleX, box.Top * scaleY, box.Right * scaleX, box.Bottom * scaleY))
            .ToList();
        if (regions.Count > 0)
        {
            pages.Add(new PdfLayoutPage(number, regions));
        }

        if (table is null)
        {
            return;
        }

        foreach (var region in regions.Where(region => region.Label == "table")
                     .OrderByDescending(region => (region.Right - region.Left) * (region.Bottom - region.Top))
                     .Take(MaxTableCropsPerPage))
        {
            ct.ThrowIfCancellationRequested();
            var grid = DetectTable(table, bitmap, number, region, 1 / scaleX, 1 / scaleY);
            if (grid is not null)
            {
                tables.Add(grid);
            }
        }
    }

    /// <param name="scaleX">渲染像素/页面 pt。</param>
    /// <param name="scaleY">渲染像素/页面 pt。</param>
    internal static PdfTableGrid? DetectTable(YoloModelSession table, SKBitmap pageBitmap, int number,
        PdfLayoutRegion region, float scaleX, float scaleY)
    {
        var left = (int)Math.Floor(region.Left * scaleX);
        var top = (int)Math.Floor(region.Top * scaleY);
        var right = (int)Math.Ceiling(region.Right * scaleX);
        var bottom = (int)Math.Ceiling(region.Bottom * scaleY);
        left = Math.Clamp(left, 0, pageBitmap.Width - 1);
        top = Math.Clamp(top, 0, pageBitmap.Height - 1);
        right = Math.Clamp(right, left + 1, pageBitmap.Width);
        bottom = Math.Clamp(bottom, top + 1, pageBitmap.Height);
        if (right - left < 8 || bottom - top < 8)
        {
            return null;
        }

        using var crop = new SKBitmap(right - left, bottom - top, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(crop))
        {
            using var image = SKImage.FromBitmap(pageBitmap);
            canvas.DrawImage(image,
                new SKRect(left, top, right, bottom),
                new SKRect(0, 0, crop.Width, crop.Height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }

        var boxes = Run(table, crop, TableThreshold, 7);
        // 裁剪图像素 → 页面 pt：除以渲染缩放后平移回表格区域
        var mapped = boxes
            .Select(box => box with
            {
                Left = (float)(region.Left + box.Left / scaleX),
                Right = (float)(region.Left + box.Right / scaleX),
                Top = (float)(region.Top + box.Top / scaleY),
                Bottom = (float)(region.Top + box.Bottom / scaleY)
            })
            .ToList();
        return TableGridBuilder.Build(number, mapped,
            region.Left, region.Top, region.Right, region.Bottom);
    }

    /// <summary>letterbox + 推理 + 解码；输出为输入位图坐标（y 向下），由调用方换算页面 pt。</summary>
    private static List<YoloBox> Run(YoloModelSession model, SKBitmap bitmap, float threshold,
        int classCount)
    {
        var input = YoloVision.Letterbox(bitmap, model.Size);
        var tensor = new DenseTensor<float>(input.Tensor, [1, 3, model.Size, model.Size]);
        using var results = model.Session.Run([NamedOnnxValue.CreateFromTensor(model.InputName, tensor)]);
        var output = results[0].AsTensor<float>();
        var data = output.ToArray();
        if (output.Dimensions.Length < 2)
        {
            return [];
        }

        if (output.Dimensions.Length == 3 && output.Dimensions[2] == 6)
        {
            return YoloVision.DecodeEndToEnd(data, output.Dimensions[1], output.Dimensions[2],
                input, threshold, bitmap.Width, bitmap.Height);
        }
        if (output.Dimensions.Length == 3)
        {
            return YoloVision.DecodeAnchorBased(data, output.Dimensions[1], output.Dimensions[2],
                classCount, input, threshold, bitmap.Width, bitmap.Height);
        }
        return [];
    }

    private YoloModelSession GetSession(ref YoloModelSession? cache, string path, int fallbackSize)
    {
        lock (_sessionLock)
        {
            if (cache is not null && cache.Path == path)
            {
                return cache;
            }
            cache?.Dispose();
            cache = YoloModelSession.Load(path, fallbackSize);
            return cache;
        }
    }

    private YoloModelSession? GetTableSession()
    {
        var path = ResolveAssetPath(_rag.TableModelPath);
        if (path is null || !File.Exists(path))
        {
            if (!_tableMissingLogged)
            {
                _tableMissingLogged = true;
                Log.TableAssetMissing(logger, _rag.TableModelPath);
            }
            return null;
        }
        try
        {
            return GetSession(ref _tableSession, path, 640);
        }
        catch (Exception exception)
        {
            Log.TableLoadFailed(logger, exception);
            return null;
        }
    }

    private static string? ResolveAssetPath(string path) => string.IsNullOrWhiteSpace(path)
        ? null
        : Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);

    private void LogAssetMissingOnce(string path)
    {
        lock (StateLock)
        {
            if (_assetWarningLogged)
            {
                return;
            }
            _assetWarningLogged = true;
        }
        Log.LayoutAssetMissing(logger, path);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "PDF 版面/表格模型资产缺失：{Path}；版面分析整体降级为原文顺序（不伪造结果）")]
        public static partial void LayoutAssetMissing(ILogger logger, string path);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "表格结构模型资产缺失：{Path}；表格区域保持纯文本行拼接")]
        public static partial void TableAssetMissing(ILogger logger, string path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表格结构模型加载失败，表格区域保持纯文本行拼接")]
        public static partial void TableLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "第 {Page} 页版面分析失败，该页保持原文顺序")]
        public static partial void PageFailed(ILogger logger, int page, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "PDF 版面分析执行失败，已整体回退原文顺序")]
        public static partial void AnalysisFailed(ILogger logger, Exception exception);
    }
}
