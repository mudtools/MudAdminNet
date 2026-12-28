using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Regions;

using SkiaSharp;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 区域语义描述：把图形/表格/印章区域的裁剪图交给视觉模型拿语义文本，供索引侧建语义占位块；
/// 只服务没有可识别文字的区域，开关关闭/无几何/无描述器/超预算一律返回空字典，主链路不受影响；
/// 预算两条：单文件区域数上限与时长，超出任一条即停止并记降级原因，不抛异常。
/// </summary>
internal sealed partial class PdfRegionSemanticDescriber(
    IPdfRegionDescriber describer,
    ILogger<PdfRegionSemanticDescriber> logger)
{
    /// <summary>区域语义产出：描述文本（进关键词通道）+ 图形裁剪图（进多模态引用）。</summary>
    internal sealed record Result(
        Dictionary<DocumentLayoutRegion, string> Descriptions,
        Dictionary<DocumentLayoutRegion, DocumentSectionMedia> Media);

    public async Task<Result> DescribeAsync(
        DocumentLayoutPage? layout, IReadOnlyList<TextSpan> spans, DocumentPageImage image,
        DocumentExtractionLimits limits, PdfPageTally tally, CancellationToken ct)
    {
        var descriptions = new Dictionary<DocumentLayoutRegion, string>();
        var media = new Dictionary<DocumentLayoutRegion, DocumentSectionMedia>();
        // 视觉描述与图形裁剪图解耦：MediaRefsEnabled 单独开启时也要产出裁剪图，
        // 否则「只开多模态引用」会因 RegionDescriptionEnabled=false 静默拿不到任何媒体载荷。
        var describe = limits.RegionDescriptionEnabled && limits.RegionDescribeMaxCount > 0;
        var captureMedia = limits.MediaRefsEnabled;
        if ((!describe && !captureMedia) || layout is null || !image.HasGeometry)
        {
            return new Result(descriptions, media);
        }

        using var session = describe ? describer.OpenSession() : null;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (describe && limits.RegionDescribeBudgetSeconds > 0)
        {
            budget.CancelAfter(TimeSpan.FromSeconds(limits.RegionDescribeBudgetSeconds));
        }

        var scaleX = image.PageWidth > 0 ? image.PixelWidth / image.PageWidth : 0d;
        var scaleY = image.PageHeight > 0 ? image.PixelHeight / image.PageHeight : 0d;
        if (scaleX <= 0 || scaleY <= 0)
        {
            tally.Reason("region-describe-no-geometry");
            return new Result(descriptions, media);
        }

        using var bitmap = BitmapOps.Decode(image.Bytes);
        if (bitmap is null)
        {
            tally.Reason("region-describe-decode-failed");
            return new Result(descriptions, media);
        }

        // 先描述没有文字的区域：这是的核心场景；有文字的区域随后用剩余预算补。
        var candidates = layout.Regions
            .Where(region => region.Kind is DocumentRegionKind.Figure or DocumentRegionKind.Table
                or DocumentRegionKind.Seal)
            .OrderBy(region => PdfRegionAssembler.JoinRegion(spans, region).Length > 0 ? 1 : 0)
            .ToList();

        var atCountLimit = false;
        var timedOut = false;
        foreach (var region in candidates)
        {
            if (describe && !atCountLimit && !timedOut
                && descriptions.Count >= Math.Max(1, limits.RegionDescribeMaxCount))
            {
                tally.Reason("region-describe-count-limit");
                atCountLimit = true;
            }

            var crop = BitmapOps.Crop(bitmap, new SKRectI(
                (int)Math.Floor(region.Left * scaleX), (int)Math.Floor(region.Top * scaleY),
                (int)Math.Ceiling(region.Right * scaleX), (int)Math.Ceiling(region.Bottom * scaleY)));
            if (crop is null)
            {
                continue;
            }

            using (crop)
            {
                var png = BitmapOps.EncodePng(crop);
                if (png is null)
                {
                    continue;
                }
                if (captureMedia && region.Kind == DocumentRegionKind.Figure)
                {
                    media[region] = new DocumentSectionMedia(crop.Width, crop.Height, png);
                }
                // 描述预算耗尽后仍需继续循环：Figure 的媒体裁剪不能因「区域描述」开关/预算而丢失。
                if (!describe || session is null || atCountLimit || timedOut)
                {
                    continue;
                }

                string? description;
                try
                {
                    description = await session
                        .DescribeAsync(png, limits.RegionDescribeModel,
                            region.RawLabel, budget.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    tally.Reason("region-describe-timeout");
                    timedOut = true;
                    continue;
                }
                catch (Exception ex)
                {
                    tally.Reason("region-describe-failed");
                    Log.RegionDescribeFailed(logger, region.RawLabel ?? region.Kind.ToString(), ex);

                    continue;
                }

                if (string.IsNullOrWhiteSpace(description))
                {
                    continue;
                }

                descriptions[region] = description.Trim();
                tally.DescribedRegionCount++;
            }
        }

        return new Result(descriptions, media);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "区域语义描述失败（区域 {RegionLabel}），已保留区域原文与标签，不影响索引")]
        public static partial void RegionDescribeFailed(ILogger logger, string regionLabel, Exception exception);
    }
}
