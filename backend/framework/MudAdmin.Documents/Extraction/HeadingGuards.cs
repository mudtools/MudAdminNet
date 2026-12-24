using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 标题护栏：启发式标题来源（YOLO <c>title</c> 区域、Markdown/docx 标题样式）
/// 统一先过同一套护栏，避免把整段正文、列表项或表格行误判成标题；
/// 编号/中文数字/法律条文正则族用于从标题文本推断层级。
/// </summary>
internal static partial class HeadingGuards
{
    private const int MaxWords = 12;
    private const int MaxNoSpaceChars = 32;

    private static readonly Regex Bullet = GetBullet();

    private static readonly Regex TableRow = GetTableRow();

    private static readonly Regex Numbered = GetNumbered();

    private static readonly Regex ChineseNumbered = GetChineseNumbered();

    private static readonly Regex LawArticle = GetLawArticle();

    /// <summary>标题护栏：非空、非无序列表项、非表格行，且不超过 12 词或 32 个无空格字符。</summary>
    public static bool IsPlausibleHeading(string? text)
    {
        var heading = text?.Trim();
        if (string.IsNullOrEmpty(heading))
        {
            return false;
        }
        if (Bullet.IsMatch(heading) || TableRow.IsMatch(heading))
        {
            return false;
        }
        if (heading.Length >= MaxNoSpaceChars && !heading.Any(char.IsWhiteSpace))
        {
            return false;
        }
        var words = heading.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= MaxWords;
    }

    /// <summary>按编号/中文数字/法律条文推断标题层级（1–6）；无编号信号时返回 null。</summary>
    public static int? TryInferLevel(string? text)
    {
        var heading = text?.Trim();
        if (string.IsNullOrEmpty(heading))
        {
            return null;
        }
        if (Numbered.Match(heading) is { Success: true } numbered)
        {
            return Math.Clamp(numbered.Groups[1].Value.Count(ch => ch == '.') + 1, 1, 6);
        }
        if (LawArticle.Match(heading) is { Success: true } law)
        {
            return law.Groups[1].Value switch
            {
                "编" or "章" => 1,
                "节" => 2,
                _ => 3
            };
        }
        return ChineseNumbered.IsMatch(heading) ? 1 : null;
    }

    [GeneratedRegex(@"^[-*+•·▪◦]\s+", RegexOptions.Compiled)]
    private static partial Regex GetBullet();
    [GeneratedRegex(@"^\|", RegexOptions.Compiled)]
    private static partial Regex GetTableRow();
    [GeneratedRegex(@"^[一二三四五六七八九十百千零〇]+[、.．]\s*\S", RegexOptions.Compiled)]
    private static partial Regex GetChineseNumbered();
    [GeneratedRegex(@"^(\d{1,3}(?:\.\d{1,3})*)[.、．)]?\s+\S", RegexOptions.Compiled)]
    private static partial Regex GetNumbered();
    [GeneratedRegex(@"^第\s*[一二三四五六七八九十百千零〇\d]+\s*([编章节条款])", RegexOptions.Compiled)]
    private static partial Regex GetLawArticle();
}
