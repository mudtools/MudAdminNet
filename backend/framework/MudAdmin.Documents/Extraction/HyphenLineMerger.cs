using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 英文跨行断词合并：上一行以连字符结尾、下一行以小写英文字母开头时删除连字符与换行直接拼接。
/// <para>只处理同一段落内的相邻行，中文与全大写缩写不合并，避免误并型号/代码。</para>
/// </summary>
internal static class HyphenLineMerger
{
    public static List<DocumentSection> Merge(IReadOnlyList<DocumentSection> sections)
    {
        var result = new List<DocumentSection>(sections.Count);
        foreach (var section in sections)
        {
            result.Add(section with { Text = MergeSection(section.Text) });
        }

        return result;
    }

    private static string MergeSection(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var lines = text.Split('\n').ToList();
        for (var index = 1; index < lines.Count; index++)
        {
            if (!CanMerge(lines[index - 1], lines[index]))
            {
                continue;
            }

            lines[index - 1] = lines[index - 1].TrimEnd() + lines[index].TrimStart();
            lines.RemoveAt(index);
            index--;
        }

        return string.Join('\n', lines);
    }

    private static bool CanMerge(string previous, string current)
    {
        var left = previous.TrimEnd();
        var right = current.TrimStart();
        if (left.Length < 2 || right.Length == 0)
        {
            return false;
        }

        var hyphen = left[^1];
        if (hyphen is not ('-' or '\u00AD'))
        {
            return false;
        }

        if (!IsAsciiLower(right[0]) || !IsAsciiLetter(left[^2]))
        {
            return false;
        }

        return true;

        static bool IsAsciiLetter(char value) => value is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
        static bool IsAsciiLower(char value) => value is >= 'a' and <= 'z';
    }
}
