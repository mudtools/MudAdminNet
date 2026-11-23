namespace RuoYi.Infrastructure.Excel;

/// <summary>
/// .NET 日期格式串 → Excel 单元格格式串的受支持子集映射。
/// 只接受 <c>yyyy/yy/MM/dd/HH/mm/ss</c> 与常见分隔符，其余 token（<c>fff</c>、单引号转义、<c>tt</c>、<c>zzz</c>、<c>K</c> 等）
/// 返回 <c>null</c>，由调用方把该列退化为文本输出——宁可退化，也不产生错误格式（Excel 无 <c>fff</c> 等 token）。
/// </summary>
internal static class ExcelDateFormat
{
    /// <summary>受支持的 .NET token（按长度倒序匹配，避免 yyyy 被 yy 抢先命中）</summary>
    private static readonly string[] SupportedTokens = ["yyyy", "yy", "MM", "dd", "HH", "mm", "ss"];

    // 注意：不含 'T'（ISO 的 "yyyy-MM-ddTHH:mm:ss" 在 Excel 里 T 会被当字面量误显），该类格式退化为文本
    private static readonly char[] SupportedSeparators = ['-', '/', ':', '.', ' ', '年', '月', '日', '时', '分', '秒'];

    /// <summary>默认格式（源端习惯）</summary>
    public const string DefaultFormat = "yyyy-MM-dd HH:mm:ss";

    /// <summary>
    /// 映射为 Excel 格式串；子集外返回 <c>null</c>。
    /// <c>HH</c> → <c>hh</c>（Excel 24 小时制），<c>MM</c>/<c>mm</c> 原样保留（Excel 按上下文区分月/分）。
    /// </summary>
    public static string? ToExcelFormat(string? netFormat)
    {
        if (string.IsNullOrWhiteSpace(netFormat))
        {
            return DefaultFormat;
        }

        var format = netFormat.Trim();
        var builder = new System.Text.StringBuilder(format.Length);

        for (var i = 0; i < format.Length;)
        {
            if (TryMatchToken(format, i, out var token))
            {
                builder.Append(token == "HH" ? "hh" : token);
                i += token.Length;
                continue;
            }

            var ch = format[i];
            if (Array.IndexOf(SupportedSeparators, ch) < 0)
            {
                // 子集外字符（转义符、tt、zzz、K 等）：整体退化为文本
                return null;
            }

            builder.Append(ch);
            i++;
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    private static bool TryMatchToken(string format, int index, out string token)
    {
        foreach (var candidate in SupportedTokens)
        {
            if (index + candidate.Length <= format.Length
                && string.CompareOrdinal(format, index, candidate, 0, candidate.Length) == 0)
            {
                token = candidate;
                return true;
            }
        }

        token = string.Empty;
        return false;
    }
}
