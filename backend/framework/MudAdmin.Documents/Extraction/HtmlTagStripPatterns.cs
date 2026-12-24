using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction;

/// <summary>文档抽取共用的标签剥离模式；安全清洗有更保守的独立规则，不得复用本模式。</summary>
internal static partial class HtmlTagStripPatterns
{
    [GeneratedRegex(@"(?s)<[^>]+>", RegexOptions.Compiled)]
    public static partial Regex AnyTag();
}