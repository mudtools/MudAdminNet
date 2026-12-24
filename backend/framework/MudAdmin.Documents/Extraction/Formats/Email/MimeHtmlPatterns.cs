using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction.Formats.Email;

/// <summary>邮件 HTML 清洗正则族：源生成器统一产出，供 <see cref="MimeMessageParser"/> 复用。</summary>
internal static partial class MimeHtmlPatterns
{
    [GeneratedRegex(@"(?is)<(script|style|noscript|template)\b[^>]*>.*?</\1\s*>", RegexOptions.Compiled, "zh-CN")]
    public static partial Regex ScriptAndStyleBlock();

    [GeneratedRegex(@"(?s)<!--.*?-->", RegexOptions.Compiled)]
    public static partial Regex Comment();

    [GeneratedRegex(@"(?i)<br\s*/?>", RegexOptions.Compiled, "zh-CN")]
    public static partial Regex BreakTag();

    [GeneratedRegex(@"(?i)</(p|div|h[1-6]|tr|li|ul|ol|table|blockquote|pre|section|article)>", RegexOptions.Compiled, "zh-CN")]
    public static partial Regex BlockCloseTag();
}
