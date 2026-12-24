using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction;

/// <summary>标题护栏正则族：源生成器统一产出，供 <see cref="HeadingGuards"/> 判定与层级推断复用。</summary>
internal static partial class HeadingGuardPatterns
{
    [GeneratedRegex(@"^[-*+•·▪◦]\s+", RegexOptions.Compiled)]
    public static partial Regex Bullet();

    [GeneratedRegex(@"^\|", RegexOptions.Compiled)]
    public static partial Regex TableRow();

    [GeneratedRegex(@"^[一二三四五六七八九十百千零〇]+[、.．]\s*\S", RegexOptions.Compiled)]
    public static partial Regex ChineseNumbered();

    [GeneratedRegex(@"^(\d{1,3}(?:\.\d{1,3})*)[.、．)]?\s+\S", RegexOptions.Compiled)]
    public static partial Regex Numbered();

    [GeneratedRegex(@"^第\s*[一二三四五六七八九十百千零〇\d]+\s*([编章节条款])", RegexOptions.Compiled)]
    public static partial Regex LawArticle();
}
