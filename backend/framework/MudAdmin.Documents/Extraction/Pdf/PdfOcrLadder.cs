using System.Text;

using MudAdmin.Api.Contracts.Documents;

using UglyToad.PdfPig.Content;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// PDF 识别阶梯：整页 OCR、内嵌位图 OCR、页级乱码判定与无文字层失败分类；
/// 只做判定与收敛，不触发版面/区域流程，也不重写检测算法。
/// </summary>
internal sealed class PdfOcrLadder(IDocumentOcrEngine ocrEngine)
{
    /// <summary>本地 OCR 引擎是否可用（不可用时抽取链路不尝试识别、不消费预算）</summary>
    public bool IsAvailable => ocrEngine.IsAvailable;

    /// <summary>整页 OCR（入参为已完成方向校正/展平的页面光栅）</summary>
    public Task<OcrRecognitionResult> RecognizePageAsync(DocumentPageImage image, CancellationToken ct)
        => ocrEngine.RecognizeAsync(image.Bytes, ct);

    /// <summary>
    /// 二级兜底：单页内嵌位图 OCR（仅渲染失败时才走），页内所有可解码位图拼成一段文本；无可解码位图或识别为空返回 null，每页最多占用一次页数预算。
    /// </summary>
    public async Task<string?> RecognizeEmbeddedImagesAsync(Page page, CancellationToken ct)
    {
        var builder = new StringBuilder();
        try
        {
            foreach (var image in page.GetImages())
            {
                if (!image.TryGetPng(out var png) || png is null || png.Length == 0)
                {
                    continue;
                }
                var outcome = await ocrEngine.RecognizeAsync(png.ToArray(), ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(outcome.Text))
                {
                    builder.AppendLine(outcome.Text.Trim());
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 单页 OCR 失败不影响其余页（该页进入不可读）
        }
        return builder.Length == 0 ? null : builder.ToString();
    }

    /// <summary>页级乱码判定：单字符乱码（含 <c>(cid:N)</c>）或子集字体编码损坏。</summary>
    public static bool IsGarbledPage(Page page, string text)
    {
        if (PdfGarbledTextDetector.IsGarbledText(text))
        {
            return true;
        }
        var glyphs = page.Letters
            .Select(letter => new PdfTextGlyph(letter.Value, letter.FontName))
            .ToArray();
        return PdfGarbledTextDetector.IsGarbledByFontEncoding(glyphs);
    }

    /// <summary>
    /// 附加提示：截断（页数/字符）+ 不可读页 + 因预算未处理页数 + 乱码页处理结果，均无时返回 null；版面降级原因只进诊断与日志，不进用户文案。
    /// </summary>
    public static string? BuildNote(List<int> unreadablePages, int budgetSkipped, PdfPageRun run,
        bool pageCountTruncated = false, int pageCountLimit = 0, bool charTruncated = false)
    {
        const int maxListed = 10;
        string Join(List<int> pages) => pages.Count <= maxListed
            ? string.Join('、', pages)
            : string.Join('、', pages.Take(maxListed)) + " 等";

        var parts = new List<string>(6);
        // 截断属高优先级信息，置于最前：用户必须先知道结果不完整，再看缺了哪些页
        if (pageCountTruncated)
        {
            parts.Add($"文档页数超出上限，仅解析前 {pageCountLimit} 页");
        }
        if (charTruncated)
        {
            parts.Add("已超出字符上限，仅保留前段内容");
        }
        if (unreadablePages.Count > 0)
        {
            var listed = Join(unreadablePages);
            parts.Add(budgetSkipped > 0
                ? $"第 {listed} 页未能识别文字（其中 {budgetSkipped} 页超出识别预算未处理），内容可能不完整"
                : $"第 {listed} 页未能识别文字，内容可能不完整");
        }
        // 清空文字层后 OCR 仍未产出文本的页已落在“未能识别文字”里，不再重复声称“已改用图像识别”。
        var recovered = run.GarbledCleared.Where(page => !unreadablePages.Contains(page)).ToList();
        if (recovered.Count > 0)
        {
            parts.Add($"第 {Join(recovered)} 页检测到字体编码异常，已改用图像识别");
        }
        if (run.GarbledKept.Count > 0)
        {
            parts.Add($"第 {Join(run.GarbledKept)} 页检测到字体编码异常，但本地 OCR 不可用或无法表达该文字，已保留原文字层");
        }
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    /// <summary>
    /// 全篇无文本时的失败分类，优先级：引擎不可用 → 预算耗尽 → 页级超时 → 损坏页 → 确实无字，保证用户文案对应真实原因。
    /// </summary>
    public static DocumentOcrFailureKind ResolveNoTextFailureKind(bool engineAvailable, int budgetSkipped,
        List<int> ocrPages, PdfPageRun run)
    {
        if (!engineAvailable && ocrPages.Count == 0)
        {
            return DocumentOcrFailureKind.EngineUnavailable;
        }
        if (budgetSkipped > 0 && ocrPages.Count == 0)
        {
            return DocumentOcrFailureKind.BudgetExhausted;
        }
        if (run.TimeoutPages > 0)
        {
            return DocumentOcrFailureKind.PageTimeout;
        }
        if (run.CorruptedPages > 0)
        {
            return DocumentOcrFailureKind.Corrupted;
        }
        return DocumentOcrFailureKind.NoTextFound;
    }

    /// <summary>无文字层失败的可操作文案</summary>
    public static string BuildNoTextError(DocumentOcrFailureKind failureKind) => failureKind switch
    {
        DocumentOcrFailureKind.EngineUnavailable =>
            "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲），且本地 OCR 组件不可用（模型未加载）。"
            + "可改用支持视觉的模型重试，或把页面截图后以图片方式上传",
        DocumentOcrFailureKind.BudgetExhausted =>
            "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲），OCR 识别预算已用尽，仍有页面未处理。"
            + "可调大 OCR 页数/时长预算后重试，或把页面截图后以图片方式上传",
        DocumentOcrFailureKind.PageTimeout =>
            "该 PDF 部分页面识别超时（单页耗时超过设定上限），已按超时页降级处理。"
            + "可调高单页超时阈值或改用支持视觉的模型重试",
        DocumentOcrFailureKind.Corrupted =>
            "该 PDF 存在无法解码的页面（可能已损坏），请重新导出后再上传",
        _ => "该 PDF 未包含可提取的文本（可能是扫描件或文字已转曲）：已尝试整页识别。"
             + "可改用支持视觉的模型重试，或把页面截图后以图片方式上传"
    };
}
