using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

using SkiaSharp;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 印章识别：按版面 <c>Seal</c> 区域裁剪识别，版面不可用时走整页检测兜底；失败只跳过印章，不影响正文。
/// </summary>
internal sealed class PdfSealRecognizer(IDocumentOcrEngine ocrEngine)
{
    /// <summary>无印章识别结果时的只读空字典</summary>
    public static IReadOnlyDictionary<int, string> EmptySeals { get; } = new Dictionary<int, string>();

    /// <summary>
    /// 只对版面上的 <c>Seal</c> 区域逐一识别；版面不可用时才由调用方另走整页检测兜底。失败只跳过印章，不影响正文。
    /// </summary>
    public async Task<IReadOnlyDictionary<int, string>> RecognizeSealsAsync(DocumentLayoutPage layout,
        DocumentPageImage pageImage, CancellationToken ct)
    {
        var regions = layout.Regions;
        var results = new Dictionary<int, string>();
        for (var index = 0; index < regions.Count; index++)
        {
            if (regions[index].Kind != DocumentRegionKind.Seal)
            {
                continue;
            }
            ct.ThrowIfCancellationRequested();
            var text = await RecognizeSealInRegionAsync(pageImage, regions[index], ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(text))
            {
                results[index] = text;
            }
        }
        return results;
    }

    /// <summary>
    /// 整页印章兜底：仅当该页拿不到版面结构且非文字层页时跑一次整页检测——结构可用时再检测是纯成本，文字层页无识别预算会白跑推理；印章文字若已被同页正文完整包含，则不产出 <c>Seal</c> 片段，避免 <c>Text</c> 重复。
    /// </summary>
    public async Task AppendWholePageSealAsync(List<DocumentSection> sections, string pageText,
        DocumentLayoutPage? layout, IReadOnlyDictionary<int, string> regionSeals, DocumentPageImage page,
        int pageNumber, PdfPageTally tally, CancellationToken ct)
    {
        if (layout is not null || regionSeals.Count > 0)
        {
            return;
        }
        if (!ocrEngine.IsAvailable || !page.HasGeometry)
        {
            return;
        }
        ct.ThrowIfCancellationRequested();
        var outcome = await ocrEngine.RecognizeSealAsync(page.Bytes, ct).ConfigureAwait(false);
        var sealText = outcome.Text?.Trim();
        if (string.IsNullOrEmpty(sealText))
        {
            return;
        }
        if (ContainsAll(pageText, sealText))
        {
            // 整页识别已经把印章文字写进正文：以正文为准，不再重复产出
            return;
        }
        sections.Add(new DocumentSection(sealText, Page: pageNumber, Kind: DocumentSectionKind.Seal));
        tally.SealCount++;
        tally.Reason("seal-whole-page");
    }

    /// <summary>印章区域识别：从页面光栅裁出印章框再识别；失败返回 null（由调用方降级为正文）。</summary>
    private async Task<string?> RecognizeSealInRegionAsync(DocumentPageImage pageImage,
        DocumentLayoutRegion region, CancellationToken ct)
    {
        if (!pageImage.HasGeometry)
        {
            return null;
        }
        using var bitmap = BitmapOps.Decode(pageImage.Bytes);
        if (bitmap is null)
        {
            return null;
        }
        var scaleX = bitmap.Width / pageImage.PageWidth;
        var scaleY = bitmap.Height / pageImage.PageHeight;
        var left = Math.Clamp((int)Math.Floor(region.Left * scaleX), 0, bitmap.Width - 1);
        var top = Math.Clamp((int)Math.Floor(region.Top * scaleY), 0, bitmap.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling(region.Right * scaleX), left + 1, bitmap.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(region.Bottom * scaleY), top + 1, bitmap.Height);
        if (right - left < 8 || bottom - top < 8)
        {
            return null;
        }
        using var crop = new SKBitmap(new SKImageInfo(right - left, bottom - top,
            SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(crop))
        {
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, new SKRect(left, top, right, bottom),
                new SKRect(0, 0, crop.Width, crop.Height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        var png = BitmapOps.EncodePng(crop);
        var result = await ocrEngine.RecognizeSealAsync(png, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(result.Text) ? null : result.Text.Trim();
    }

    /// <summary>页面正文是否已完整包含给定印章文字（忽略空白，逐行判断）。</summary>
    private static bool ContainsAll(string pageText, string sealText)
    {
        if (pageText.Length == 0)
        {
            return false;
        }
        var body = Collapse(pageText);
        foreach (var line in sealText.Split('\n'))
        {
            var value = Collapse(line);
            if (value.Length > 0 && !body.Contains(value, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static string Collapse(string text)
        => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));
}
