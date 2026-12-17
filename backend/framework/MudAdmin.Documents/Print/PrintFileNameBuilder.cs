namespace MudAdmin.Documents.Print;

/// <summary>打印结果文件名：清洗标题中的非法字符，追加本地时区时间戳。</summary>
internal static class PrintFileNameBuilder
{
    public static string Build(string? title, DateTimeOffset now)
    {
        var baseName = string.IsNullOrWhiteSpace(title) ? "打印文档" : title.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(baseName.Where(ch => !invalid.Contains(ch)).ToArray());
        if (cleaned.Length == 0)
        {
            cleaned = "打印文档";
        }
        if (cleaned.Length > 60)
        {
            cleaned = cleaned[..60];
        }
        var stamp = now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
        return $"{cleaned}-{stamp}";
    }
}
