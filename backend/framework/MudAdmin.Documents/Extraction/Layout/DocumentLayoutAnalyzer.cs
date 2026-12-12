using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Tables;
using MudAdmin.SharedKernel.Options;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.DocLayoutV4;
using Sdcb.SimdPaddleOCR.Models.TableClassification;
using Sdcb.SimdPaddleOCR.Models.TableStructure;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 版面/表格分析（docs/需求说明-06-AI知识库.md §5.2 / §5.4）：SimdPaddleOCR 3.0 内置模型适配器。
/// <para>
/// <b>输入是光栅而不是 PDF</b>：不再自行打开 PdfPig、不再自渲染（旧实现固定 144 DPI 二次渲染，
/// 与 OCR 渲染器 DPI 不一致，同一页付两遍 CPU）。渲染由 <c>IDocumentPageRenderer</c> 唯一负责。
/// </para>
/// <para>
/// <b>输出结构事实</b>：区域语义 + 模型阅读顺序 <c>Order</c> + 表格网格（含有线/无线分类）。
/// 坐标为显示坐标；方向校正过的页由调用方先逆映射，本类不感知旋转。
/// </para>
/// <para>
/// <b>失败不伪造</b>：模型加载失败/单页推理异常返回 <c>null</c>，由调用方按纯文本处理并注记；
/// 绝不返回“空的成功结构”。
/// </para>
/// </summary>
public sealed partial class DocumentLayoutAnalyzer : IDocumentLayoutAnalyzer, IDisposable
{
    private readonly AiRagOptions _rag;
    private readonly DocumentLayoutProfile _profile;
    private readonly SemaphoreSlim _gate;
    private readonly Lazy<LayoutLoad> _load;
    private readonly ILogger<DocumentLayoutAnalyzer> _logger;

    public DocumentLayoutAnalyzer(IOptions<AiOptions> options, ILogger<DocumentLayoutAnalyzer> logger)
    {
        _rag = options.Value.Rag;
        _profile = DocumentExtractionLimitsFactory.BuildLayoutProfile(_rag);
        _logger = logger;
        // 版面/表结构常驻约 0.65–0.9 GB 且 CPU 密集，必须独立于 OCR 页并发限流（docs/需求说明-06-AI知识库.md §4.1 D3）
        var concurrency = Math.Clamp(_profile.Concurrency, 1, 4);
        _gate = new SemaphoreSlim(concurrency, concurrency);
        _load = new Lazy<LayoutLoad>(() => LoadModels(logger), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public bool IsAvailable => _rag.LayoutAnalysisEnabled && _load.Value.Layout is not null;

    /// <inheritdoc />
    public string? UnavailableReason => _rag.LayoutAnalysisEnabled
        ? _load.Value.Reason
        : "版面分析已由部署关闭";

    /// <inheritdoc />
    public async Task<DocumentLayoutPage?> AnalyzeAsync(DocumentPageImage page, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!_rag.LayoutAnalysisEnabled || !page.HasGeometry)
        {
            return null;
        }
        var load = _load.Value;
        if (load.Layout is null)
        {
            return null;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 同步推理（P/Invoke）占住线程池线程，但并发度由闸门限制，不随页面 worker 线性放大
            return await Task.Run(() => Detect(page, load, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private DocumentLayoutPage? Detect(DocumentPageImage page, LayoutLoad load, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var decoded = BitmapOps.Decode(page.Bytes);
        if (decoded is null)
        {
            return null;
        }
        using var bitmap = BitmapOps.ToOpaqueBgra(decoded);
        try
        {
            var pixels = bitmap.GetPixelSpan();
            var result = load.Layout!.Analyze(pixels, bitmap.Width, bitmap.Height,
                bitmap.RowBytes, ImagePixelFormat.Bgra32);
            // 分数阈值（docs/需求说明-06-AI知识库.md §6.1）：低于阈值的区域视为噪声丢弃，避免把弱检测结果当结构用
            var detected = result.Regions
                .Where(region => region.Score >= _profile.ScoreThreshold)
                .ToArray();
            if (detected.Length == 0)
            {
                return null;
            }

            // 渲染像素 → 页面 pt（左上原点、y 向下）
            var ptPerPixel = page.PageWidth / bitmap.Width;
            var regions = detected
                .Select(region => MapRegion(region, ptPerPixel))
                .ToList();
            RelabelFigureTitles(regions);

            var notes = new List<string>(2);
            var tables = load.Table is null
                ? null
                : DetectTables(load, pixels, bitmap, regions, detected, ptPerPixel, result.Deformation,
                    page.Page, notes, ct);
            return new DocumentLayoutPage(page.Page, regions, tables,
                notes.Count == 0 ? null : string.Join(';', notes));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // 单页推理失败：该页按纯文本处理，其余页不受影响
            Log.PageFailed(_logger, page.Page, exception);
            return null;
        }
    }

    /// <summary>模型区域 → 契约区域（保留原标签供诊断）。</summary>
    private static DocumentLayoutRegion MapRegion(PaddleOcrLayoutRegion region, double ptPerPixel)
        => new(MapLabel(region.Label), region.Label, region.Score,
            region.X1 * ptPerPixel, region.Y1 * ptPerPixel,
            region.X2 * ptPerPixel, region.Y2 * ptPerPixel,
            region.Order > 0 ? region.Order : null);

    /// <summary>表格区域裁剪 → 有线/无线分类 → 结构识别 → 页面 pt 网格 + 官方结构快照。</summary>
    private List<DocumentLayoutTable>? DetectTables(LayoutLoad load, ReadOnlySpan<byte> pixels,
        SKBitmap bitmap, List<DocumentLayoutRegion> regions, PaddleOcrLayoutRegion[] rawRegions,
        double ptPerPixel, PaddleOcrPageDeformation? deformation, int pageNumber, List<string> notes,
        CancellationToken ct)
    {
        var targets = Enumerable.Range(0, regions.Count)
            .Where(index => regions[index].Kind == DocumentRegionKind.Table)
            .OrderByDescending(index => regions[index].Area)
            .ToList();
        if (targets.Count == 0)
        {
            return null;
        }

        // 单页结构识别上限（docs/需求说明-06-AI知识库.md §4.3/§6.1）：超出的表格仍作为区域文本保留（内容不丢），
        // 并把降级原因写进 Note，避免“第 13 张表静默变纯文本”。
        var limit = Math.Max(0, _profile.MaxTablesPerPage);
        if (targets.Count > limit)
        {
            notes.Add($"table-limit:{targets.Count}>{limit}");
        }
        var selected = targets.Take(limit).ToList();

        var rectifier = new PaddleOcrLayoutRectifier(deformation, bitmap.Width, bitmap.Height,
            new PaddleOcrLayoutRectifierOptions());
        var tables = new List<DocumentLayoutTable>(selected.Count);
        foreach (var index in selected)
        {
            ct.ThrowIfCancellationRequested();
            var region = regions[index];
            var widthPx = (region.Right - region.Left) / ptPerPixel;
            var heightPx = (region.Bottom - region.Top) / ptPerPixel;
            if (widthPx < 8 || heightPx < 8)
            {
                continue;
            }

            try
            {
                using var crop = CropTable(rectifier, pixels, rawRegions[index], bitmap);
                if (crop is null || crop.Bitmap is null || crop.Bitmap.Width < 8 || crop.Bitmap.Height < 8)
                {
                    continue;
                }
                var kind = ClassifyTable(load.Classifier, crop.Bitmap);
                var structure = load.Table!.Recognize(crop.Bitmap.GetPixelSpan(), crop.Bitmap.Width,
                    crop.Bitmap.Height, crop.Bitmap.RowBytes, ImagePixelFormat.Bgra32);
                if (structure.Cells.Length == 0)
                {
                    continue;
                }
                var grid = BuildTable(pageNumber, structure, region, crop, kind);
                if (grid is not null)
                {
                    tables.Add(grid);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                // 单张表格失败只影响这张表：区域文本仍按降级路径输出
                Log.TableFailed(_logger, pageNumber, exception);
            }
        }
        return tables.Count == 0 ? null : tables;
    }

    /// <summary>
    /// 裁剪表格区域：优先走 Rectifier（用版面 Deformation 做旋转/剪切/透视矫正，轻度歪斜更稳）；
    /// 失败或不适用时退回轴对齐裁剪（bbox），保证“结构识别一定会发生”。
    /// <para>返回裁剪图与它在页面位图中的左上角偏移，供 <c>DocumentTableStructure</c> 还原坐标。</para>
    /// </summary>
    private static TableCrop? CropTable(PaddleOcrLayoutRectifier rectifier, ReadOnlySpan<byte> pixels,
        PaddleOcrLayoutRegion rawRegion, SKBitmap bitmap)
    {
        var originX = rawRegion.X1;
        var originY = rawRegion.Y1;
        try
        {
            var cropped = rectifier.Crop(pixels, bitmap.RowBytes, rawRegion, ImagePixelFormat.Bgra32);
            if (!cropped.IsEmpty && cropped.Width > 0 && cropped.Height > 0)
            {
                var target = new SKBitmap(new SKImageInfo(cropped.Width, cropped.Height,
                    SKColorType.Bgra8888, SKAlphaType.Opaque));
                var source = cropped.Pixels.AsSpan();
                var copy = (int)Math.Min(source.Length, target.RowBytes * (long)target.Height);
                var buffer = source[..copy].ToArray();
                System.Runtime.InteropServices.Marshal.Copy(buffer, 0, target.GetPixels(), buffer.Length);
                return new TableCrop(target, originX, originY);
            }
        }
        catch
        {
            // Rectifier 对无形变信息的页面可能拒绝裁剪：直接退回 bbox
        }

        var left = Math.Clamp(originX, 0, bitmap.Width - 1);
        var top = Math.Clamp(originY, 0, bitmap.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling((double)rawRegion.X2), left + 1, bitmap.Width);
        var bottom = Math.Clamp((int)Math.Ceiling((double)rawRegion.Y2), top + 1, bitmap.Height);
        var croppedBmp = new SKBitmap(new SKImageInfo(right - left, bottom - top,
            SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(croppedBmp))
        {
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, new SKRect(left, top, right, bottom),
                new SKRect(0, 0, croppedBmp.Width, croppedBmp.Height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        return new TableCrop(croppedBmp, left, top);
    }

    /// <summary>有线/无线分类：只用于诊断与退化判定，失败记 <see cref="DocumentTableKind.Unknown"/>。</summary>
    private static DocumentTableKind ClassifyTable(PaddleOcrTableClassifier? classifier, SKBitmap crop)
    {
        if (classifier is null)
        {
            return DocumentTableKind.Unknown;
        }
        try
        {
            var classification = classifier.Classify(crop.GetPixelSpan(), crop.Width, crop.Height,
                crop.RowBytes, ImagePixelFormat.Bgra32);
            return classification.Type switch
            {
                PaddleOcrTableType.Wired => DocumentTableKind.Wired,
                PaddleOcrTableType.Wireless => DocumentTableKind.Wireless,
                _ => DocumentTableKind.Unknown,
            };
        }
        catch
        {
            return DocumentTableKind.Unknown;
        }
    }

    /// <summary>
    /// 结构单元 → 页面 pt 网格 + 官方结构快照；行列退化为 1 时返回 <c>null</c>（由调用方降级为区域文本）。
    /// </summary>
    private static DocumentLayoutTable? BuildTable(int pageNumber, PaddleOcrTableStructure structure,
        DocumentLayoutRegion region, TableCrop crop, DocumentTableKind kind)
    {
        var cropWidth = crop.Bitmap!.Width;
        var cropHeight = crop.Bitmap.Height;
        // 裁剪像素 → 页面 pt：Rectifier 逐区域重采样，用均匀缩放近似（畸形变页面误差可接受）
        var scaleX = cropWidth <= 0 ? 1 : (region.Right - region.Left) / cropWidth;
        var scaleY = cropHeight <= 0 ? 1 : (region.Bottom - region.Top) / cropHeight;
        var boxes = new List<TableCellBox>(structure.Cells.Length);
        foreach (var cell in structure.Cells)
        {
            var x1 = (int)Math.Clamp(cell.X1, 0, cropWidth);
            var y1 = (int)Math.Clamp(cell.Y1, 0, cropHeight);
            var x2 = (int)Math.Clamp(cell.X2, x1, cropWidth);
            var y2 = (int)Math.Clamp(cell.Y2, y1, cropHeight);
            if (x2 > x1 && y2 > y1)
            {
                boxes.Add(new TableCellBox(x1, y1, x2, y2));
            }
        }

        // 中性结构快照（docs/需求说明-06-AI知识库.md §4.5）：不泄漏 Sdcb 类型，供官方 Merge 在 Contracts 之外重建。
        // CropX/CropY 为裁剪起点在页面位图中的坐标；Rectifier 路径用包围盒原点近似。
        var snapshot = new DocumentTableStructure(
            [.. structure.Tokens],
            structure.Cells.Select(cell => new DocumentTableCellBox(cell.X1, cell.Y1, cell.X2, cell.Y2))
                .ToList(),
            structure.ImageWidth,
            structure.ImageHeight)
        {
            CropX = crop.X,
            CropY = crop.Y,
        };
        var grid = TableGeometryGrid.Build(pageNumber, boxes, region.Left, region.Top, scaleX, scaleY, kind);
        return grid is null ? null : grid with { Structure = snapshot };
    }

    /// <summary>PP-DocLayoutV4（与 V3 共用的 25 类）→ 契约区域语义（docs/需求说明-06-AI知识库.md §5.2 映射表）。</summary>
    internal static DocumentRegionKind MapLabel(string label) => label switch
    {
        "doc_title" or "paragraph_title" => DocumentRegionKind.Title,
        "table" => DocumentRegionKind.Table,
        "image" or "chart" or "header_image" or "footer_image" => DocumentRegionKind.Figure,
        "figure_title" => DocumentRegionKind.FigureCaption,
        "display_formula" or "inline_formula" or "formula_number" => DocumentRegionKind.Formula,
        "vertical_text" => DocumentRegionKind.VerticalText,
        "seal" => DocumentRegionKind.Seal,
        "footnote" or "vision_footnote" => DocumentRegionKind.Footnote,
        "reference" or "reference_content" => DocumentRegionKind.Reference,
        "number" => DocumentRegionKind.PageNumber,
        "header" or "footer" => DocumentRegionKind.HeaderFooter,
        _ => DocumentRegionKind.Body,
    };

    /// <summary>标题层级：<c>doc_title</c> 为 1，<c>paragraph_title</c> 缺省 2（由抽取器按文案再推断）。</summary>
    internal static int TitleLevel(string rawLabel) => rawLabel == "doc_title" ? 1 : 2;

    /// <summary>
    /// 版面模型用同一个 <c>figure_title</c> 表示图注与表注：按中心距离把更靠近表格的标题改判为表注，
    /// 供表格 HTML 输出 <c>&lt;caption&gt;</c>。表注/图注语义一致，只有吸附目标不同。
    /// </summary>
    internal static void RelabelFigureTitles(List<DocumentLayoutRegion> regions)
    {
        var tables = regions.Where(region => region.Kind == DocumentRegionKind.Table).ToList();
        if (tables.Count == 0)
        {
            return;
        }
        var figures = regions.Where(region => region.Kind == DocumentRegionKind.Figure).ToList();
        for (var index = 0; index < regions.Count; index++)
        {
            var caption = regions[index];
            if (caption.Kind != DocumentRegionKind.FigureCaption)
            {
                continue;
            }
            var tableDistance = tables.Min(table => CenterDistance(caption, table));
            var figureDistance = figures.Count == 0
                ? double.MaxValue
                : figures.Min(figure => CenterDistance(caption, figure));
            if (tableDistance < figureDistance)
            {
                regions[index] = caption with { Kind = DocumentRegionKind.TableCaption };
            }
        }
    }

    private static double CenterDistance(DocumentLayoutRegion first, DocumentLayoutRegion second)
    {
        var dx = first.Left + (first.Right - first.Left) / 2 - (second.Left + (second.Right - second.Left) / 2);
        var dy = first.Top + (first.Bottom - first.Top) / 2 - (second.Top + (second.Bottom - second.Top) / 2);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static LayoutLoad LoadModels(ILogger logger)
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
            return new LayoutLoad(null, null, null, $"版面模型加载失败：{exception.Message}");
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

        PaddleOcrTableClassifier? classifier = null;
        try
        {
            using var stream = TableClassificationModel.OpenRead();
            classifier = new PaddleOcrTableClassifier(stream, new PaddleOcrTableClassifierOptions());
        }
        catch (Exception exception)
        {
            // 分类器只用于诊断与退化判定：缺失不影响结构识别
            Log.TableClassifierLoadFailed(logger, exception);
        }
        return new LayoutLoad(layout, table, classifier, null);
    }

    public void Dispose()
    {
        if (!_load.IsValueCreated)
        {
            return;
        }
        _load.Value.Layout?.Dispose();
        _load.Value.Table?.Dispose();
        _load.Value.Classifier?.Dispose();
        _gate.Dispose();
    }

    private sealed record LayoutLoad(PaddleOcrLayoutDetector? Layout,
        PaddleOcrTableStructureRecognizer? Table,
        PaddleOcrTableClassifier? Classifier,
        string? Reason);

    /// <summary>表格裁剪结果：位图 + 页面位图左上偏移（<see cref="Dispose"/> 释放位图）。</summary>
    private sealed record TableCrop(SKBitmap? Bitmap, int X, int Y) : IDisposable
    {
        public void Dispose() => Bitmap?.Dispose();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "版面模型加载失败，版面分析整体降级为纯文本（不伪造结果）")]
        public static partial void LayoutLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表格结构模型加载失败，表格区域保持纯文本行拼接")]
        public static partial void TableLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表格有线/无线分类模型加载失败，表格类型记为 Unknown")]
        public static partial void TableClassifierLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "第 {Page} 页版面分析失败，该页按纯文本处理")]
        public static partial void PageFailed(ILogger logger, int page, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "第 {Page} 页单张表格结构识别失败，该表降级为区域文本")]
        public static partial void TableFailed(ILogger logger, int page, Exception exception);
    }
}
