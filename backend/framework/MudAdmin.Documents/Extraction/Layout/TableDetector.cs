using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Tables;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.DocLayoutV4;
using Sdcb.SimdPaddleOCR.Models.TableClassification;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 表格结构识别：区域筛选与单页限额 → 裁剪（Rectifier 优先，bbox 兜底）→ 有线/无线分类 → 结构识别 → 页面 pt 网格。
/// 单张表失败只影响该表：异常不外抛，区域文本仍走降级路径（内容不丢）。
/// </summary>
internal sealed partial class TableDetector
{
    private readonly ILogger _logger;

    public TableDetector(ILogger logger) => _logger = logger;

    /// <summary>表格区域裁剪 → 有线/无线分类 → 结构识别 → 页面 pt 网格 + 官方结构快照。</summary>
    public List<DocumentLayoutTable>? Detect(TableDetectionContext ctx, LayoutLoad load,
        List<DocumentLayoutRegion> regions, int maxTablesPerPage, int pageNumber, CancellationToken ct)
    {
        var targets = Enumerable.Range(0, regions.Count)
            .Where(index => regions[index].Kind == DocumentRegionKind.Table)
            .OrderByDescending(index => regions[index].Area)
            .ToList();
        if (targets.Count == 0)
        {
            return null;
        }

        // 单页结构识别上限：超出的表格仍作为区域文本保留（内容不丢），
        // 并把降级原因写进 Note，避免“第 13 张表静默变纯文本”。
        var limit = Math.Max(0, maxTablesPerPage);
        if (targets.Count > limit)
        {
            ctx.Notes.Add($"table-limit:{targets.Count}>{limit}");
        }
        var selected = targets.Take(limit).ToList();

        var rectifier = new PaddleOcrLayoutRectifier(ctx.Deformation, ctx.Bitmap.Width, ctx.Bitmap.Height,
            new PaddleOcrLayoutRectifierOptions());
        var tables = new List<DocumentLayoutTable>(selected.Count);
        foreach (var index in selected)
        {
            ct.ThrowIfCancellationRequested();
            var region = regions[index];
            var widthPx = (region.Right - region.Left) / ctx.PtPerPixel;
            var heightPx = (region.Bottom - region.Top) / ctx.PtPerPixel;
            if (widthPx < 8 || heightPx < 8)
            {
                continue;
            }

            try
            {
                using var crop = CropTable(rectifier, ctx.Pixels, ctx.RawRegions[index], ctx.Bitmap);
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

        // 中性结构快照：不泄漏 Sdcb 类型，供官方 Merge 在 Contracts 之外重建。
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

    /// <summary>表格裁剪结果：位图 + 页面位图左上偏移（<see cref="Dispose"/> 释放位图）。</summary>
    private sealed record TableCrop(SKBitmap? Bitmap, int X, int Y) : IDisposable
    {
        public void Dispose() => Bitmap?.Dispose();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "第 {Page} 页单张表格结构识别失败，该表降级为区域文本")]
        public static partial void TableFailed(ILogger logger, int page, Exception exception);
    }
}
