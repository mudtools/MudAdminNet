using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.DocumentOrientation;
using Sdcb.SimdPaddleOCR.Models.DocumentUnwarping;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 页面归一化（docs/需求说明-06-AI知识库.md §5.1）：整页方向分类 + 可选 UVDoc 展平，输出**正向光栅**。
/// <para>
/// 与版面分析拆开：<c>LayoutAnalysisEnabled=false</c> 是部署可选项，但方向校正对 OCR 仍有价值；
/// 归一化解决“看得正”，版面解决“看得懂”，两者开关与失败互不绑架。
/// </para>
/// <para>
/// <b>坐标</b>：旋转只改变推理输入；<see cref="DocumentNormalizedPage.ToSource"/> 是逆映射的唯一出口，
/// 版面/表格/行框都经它回到原始显示坐标。
/// </para>
/// <para>
/// <b>失败降级</b>：方向/展平模型加载或推理失败 → 返回原光栅 + 0° + 注记，不阻断抽取、不抛业务异常。
/// 展平输出与输入同尺寸但像素非线性重采样，该页坐标视为近似值（诊断注记）。
/// </para>
/// </summary>
public sealed partial class PageNormalizer(ILogger<PageNormalizer> logger) : IDocumentPageNormalizer
{
    private readonly Lazy<OrientationLoad> _orientation = new(() => LoadOrientation(logger),
        LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly Lazy<UnwarpLoad> _unwarp = new(() => LoadUnwarp(logger),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <inheritdoc />
    public Task<DocumentNormalizedPage> NormalizeAsync(DocumentPageImage page,
        DocumentNormalizationOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(options);

        // 两个开关都关：不解码、不推理，原样返回（部署侧可完全关掉归一化成本）
        if (!options.CorrectOrientation && !options.Unwarp)
        {
            return Task.FromResult(Passthrough(page));
        }
        if (!page.HasGeometry || page.Bytes.Length == 0)
        {
            // 视觉转录场景可能没有几何：归一化对它们无意义，直接返回
            return Task.FromResult(Passthrough(page, "无页面几何，跳过归一化"));
        }

        ct.ThrowIfCancellationRequested();
        using var decoded = BitmapOps.Decode(page.Bytes);
        if (decoded is null)
        {
            return Task.FromResult(Passthrough(page, "页面图无法解码，跳过归一化"));
        }

        var notes = new List<string>(2);
        var degrees = 0;
        SKBitmap? upright = null;
        SKBitmap work = decoded;
        try
        {
            if (options.CorrectOrientation)
            {
                var load = _orientation.Value;
                if (load.Classifier is null)
                {
                    notes.Add("orientation-unavailable");
                }
                else
                {
                    degrees = Classify(load.Classifier, decoded);
                    if (degrees != 0)
                    {
                        upright = BitmapOps.RotateClockwise(decoded, degrees);
                        work = upright;
                    }
                }
            }

            var unwarped = false;
            if (options.Unwarp)
            {
                var load = _unwarp.Value;
                if (load.Unwarper is null)
                {
                    notes.Add("unwarp-unavailable");
                }
                else if (!OcrImageSize.IsWithinLimit(work.Width, work.Height))
                {
                    // 展平是全尺寸推理：像素规模超安全上限时跳过，避免内存尖峰拖垮执行端
                    notes.Add("unwarp-skipped-large-page");
                }
                else if (TryUnwarp(load.Unwarper, work, out var flattened))
                {
                    if (degrees == 0)
                    {
                        upright = flattened;
                    }
                    else
                    {
                        upright?.Dispose();
                        upright = flattened;
                    }
                    work = flattened;
                    unwarped = true;
                    notes.Add("unwarp-coordinates-approximate");
                }
                else
                {
                    notes.Add("unwarp-failed");
                }
            }

            if (work == decoded && degrees == 0 && !unwarped)
            {
                return Task.FromResult(Passthrough(page, notes.Count == 0 ? null : string.Join(';', notes)));
            }

            var bytes = BitmapOps.EncodePng(work);
            var rotated = degrees is 90 or 270;
            var normalized = new DocumentPageImage(page.Page, "image/png", bytes,
                work.Width, work.Height,
                rotated ? page.PageHeight : page.PageWidth,
                rotated ? page.PageWidth : page.PageHeight);
            return Task.FromResult(new DocumentNormalizedPage(normalized,
                page.PageWidth, page.PageHeight, degrees, unwarped,
                DocumentOcrFailureKind.None, notes.Count == 0 ? null : string.Join(';', notes)));
        }
        finally
        {
            // work 可能是 decoded（禁止释放调用方视图内的对象）或新建图（必须释放）
            if (!ReferenceEquals(work, decoded))
            {
                work.Dispose();
            }
            if (upright is not null && !ReferenceEquals(upright, work))
            {
                upright.Dispose();
            }
        }
    }

    /// <summary>原样透传：姿态 0、未展平；<paramref name="note"/> 记录跳过原因。</summary>
    private static DocumentNormalizedPage Passthrough(DocumentPageImage page, string? note = null)
        => new(page, page.PageWidth, page.PageHeight, 0, false, DocumentOcrFailureKind.None, note);

    /// <summary>方向分类：返回“为转正所需的顺时针角度”；推理失败按 0° 处理（不阻断）。</summary>
    private int Classify(PaddleOcrDocumentOrientationClassifier classifier, SKBitmap bitmap)
    {
        try
        {
            using var opaque = BitmapOps.ToOpaqueBgra(bitmap);
            var result = classifier.Classify(opaque.GetPixelSpan(), opaque.Width, opaque.Height,
                opaque.RowBytes, ImagePixelFormat.Bgra32);
            var degrees = ((result.OrientationDegrees % 360) + 360) % 360;
            return degrees is 90 or 180 or 270 ? degrees : 0;
        }
        catch (Exception exception)
        {
            Log.OrientationFailed(logger, exception);
            return 0;
        }
    }

    /// <summary>展平：失败返回 false（调用方保留原光栅）。</summary>
    private bool TryUnwarp(PaddleOcrDocumentUnwarper unwarp, SKBitmap bitmap, out SKBitmap flattened)
    {
        flattened = bitmap;
        try
        {
            using var opaque = BitmapOps.ToOpaqueBgra(bitmap);
            // UVDoc 输出与输入同尺寸（docs/需求说明-06-AI知识库.md §4.2），像素为非线性重采样结果
            var pixels = unwarp.Unwarp(opaque.GetPixelSpan(), opaque.Width, opaque.Height,
                opaque.RowBytes, ImagePixelFormat.Bgra32);
            if (pixels is null || pixels.Length == 0)
            {
                return false;
            }
            var target = new SKBitmap(new SKImageInfo(opaque.Width, opaque.Height,
                SKColorType.Bgra8888, SKAlphaType.Opaque));
            var copy = Math.Min(pixels.Length, target.RowBytes * target.Height);
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, target.GetPixels(), copy);
            flattened = target;
            return true;
        }
        catch (Exception exception)
        {
            Log.UnwarpFailed(logger, exception);
            return false;
        }
    }

    private static OrientationLoad LoadOrientation(ILogger logger)
    {
        try
        {
            using var stream = DocumentOrientationModel.OpenRead();
            return new OrientationLoad(new PaddleOcrDocumentOrientationClassifier(stream,
                new PaddleOcrDocumentOrientationOptions()), null);
        }
        catch (Exception exception)
        {
            Log.OrientationLoadFailed(logger, exception);
            return new OrientationLoad(null, $"方向模型加载失败：{exception.Message}");
        }
    }

    private static UnwarpLoad LoadUnwarp(ILogger logger)
    {
        try
        {
            using var stream = DocumentUnwarpingModel.OpenRead();
            return new UnwarpLoad(new PaddleOcrDocumentUnwarper(stream,
                new PaddleOcrDocumentUnwarperOptions()), null);
        }
        catch (Exception exception)
        {
            Log.UnwarpLoadFailed(logger, exception);
            return new UnwarpLoad(null, $"展平模型加载失败：{exception.Message}");
        }
    }

    private sealed record OrientationLoad(PaddleOcrDocumentOrientationClassifier? Classifier, string? Reason);

    private sealed record UnwarpLoad(PaddleOcrDocumentUnwarper? Unwarper, string? Reason);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "整页方向模型加载失败，扫描页按 0° 处理（不阻断抽取）")]
        public static partial void OrientationLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "整页方向推理失败，该页按 0° 处理")]
        public static partial void OrientationFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "文档展平模型加载失败，展平开关被忽略（不阻断抽取）")]
        public static partial void UnwarpLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "文档展平推理失败，该页保留原光栅")]
        public static partial void UnwarpFailed(ILogger logger, Exception exception);
    }
}
