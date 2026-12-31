namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>版面护栏清洗注记：只向用户暴露剔除数量、目录保留页与回滚页。</summary>
internal static class LayoutCleanNote
{
    public static string? Build(LayoutCleanResult clean)
    {
        if (clean.FilteredSpanCount == 0 && clean.TocRetainedPages.Count == 0
            && clean.WatermarkSuspectCount == 0)
        {
            return null;
        }

        var parts = new List<string>();
        if (clean.FilteredSpanCount > 0)
        {
            parts.Add($"版面清洗剔除 {clean.FilteredSpanCount} 处（{clean.FilteredCharCount} 字符）");
        }

        if (clean.TocRetainedPages.Count > 0)
        {
            parts.Add($"整页目录原样保留：{string.Join("、", clean.TocRetainedPages)} 页");
        }

        if (clean.RollbackPages.Count > 0)
        {
            parts.Add($"正文保留率不足已回滚：{string.Join("、", clean.RollbackPages)} 页");
        }

        if (clean.WatermarkSuspectCount > 0)
        {
            parts.Add($"疑似水印 {clean.WatermarkSuspectCount} 处（仅标记，未删除）");
        }

        return string.Join("；", parts);
    }

    public static string? Combine(string? first, string? second)
        => string.IsNullOrWhiteSpace(first) ? second : string.IsNullOrWhiteSpace(second) ? first : $"{first}；{second}";
}
