using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction;

/// <summary>文档抽取共用的标签剥离模式；安全清洗有更保守的独立规则，不得复用本模式。</summary>
internal static partial class HtmlTagStripPatterns
{
    [GeneratedRegex(@"(?s)<!--.*?-->", RegexOptions.Compiled)]
    public static partial Regex Comment();

    [GeneratedRegex(@"(?is)<title[^>]*>(.*?)</title>", RegexOptions.Compiled)]
    public static partial Regex Title();

    [GeneratedRegex(@"(?is)<(article|main)\b[^>]*>(.*?)</\1>", RegexOptions.Compiled)]
    public static partial Regex ArticleOrMain();

    /// <summary>标签属性键值对；邮件 HTML 清洗、EPUB/HTML 正文抽取共用，禁止在业务类型内复制同字面量。</summary>
    [GeneratedRegex(@"(\w+)\s*=\s*(""([^""]*)""|'([^']*)')", RegexOptions.Compiled)]
    public static partial Regex Attribute();

    [GeneratedRegex(@"(?s)<[^>]+>", RegexOptions.Compiled)]
    public static partial Regex AnyTag();
}