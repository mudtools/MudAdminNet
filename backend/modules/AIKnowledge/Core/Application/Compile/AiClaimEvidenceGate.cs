namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// 逐字证据门归一化定位：折叠空白、统一全半角与常见标点、忽略大小写，
/// 同时维护归一化下标到原文 UTF-16 字符下标的映射，返回原文真实区间（不含终点）。
/// </summary>
public static class AiClaimEvidenceGate
{
    /// <summary>定位 quote 在 original 中的原文区间；未定位成功返回 false。</summary>
    public static bool TryLocate(string? original, string? quote, out int start, out int end)
    {
        start = 0;
        end = 0;
        if (string.IsNullOrEmpty(original) || string.IsNullOrWhiteSpace(quote))
        {
            return false;
        }

        var source = Normalize(original);
        var needle = Normalize(quote.Trim());
        if (needle.Norm.Length == 0 || source.Norm.Length < needle.Norm.Length)
        {
            return false;
        }

        var index = source.Norm.IndexOf(needle.Norm, StringComparison.Ordinal);
        if (index < 0)
        {
            return false;
        }

        start = source.Indices[index];
        end = source.Indices[index + needle.Norm.Length - 1] + 1;
        return start >= 0 && end > start && end <= original.Length;
    }

    private static NormalizedText Normalize(string text)
    {
        var chars = new List<char>(text.Length);
        var indices = new List<int>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsWhiteSpace(ch) || ch == '　')
            {
                // 连续空白折叠为单个空格；映射到该段空白的首字符下标，区间终点由后续非空白字符决定。
                if (chars.Count > 0 && chars[^1] != ' ')
                {
                    chars.Add(' ');
                    indices.Add(i);
                }
                continue;
            }

            chars.Add(MapChar(ch));
            indices.Add(i);
        }

        if (chars.Count > 0 && chars[^1] == ' ')
        {
            chars.RemoveAt(chars.Count - 1);
            indices.RemoveAt(indices.Count - 1);
        }

        return new NormalizedText(new string([.. chars]), [.. indices]);
    }

    private static char MapChar(char ch)
    {
        if (ch is >= '！' and <= '～')
        {
            ch = (char)(ch - 0xFEE0);
        }

        var folded = ch switch
        {
            '，' or '、' => ',',
            '。' => '.',
            '：' => ':',
            '；' => ';',
            '！' => '!',
            '？' => '?',
            '（' => '(',
            '）' => ')',
            '【' => '[',
            '】' => ']',
            '“' or '”' or '„' => '"',
            '‘' or '’' => '\'',
            '《' => '<',
            '》' => '>',
            _ => ch
        };
        return char.ToLowerInvariant(folded);
    }

    private sealed record NormalizedText(string Norm, int[] Indices);
}
