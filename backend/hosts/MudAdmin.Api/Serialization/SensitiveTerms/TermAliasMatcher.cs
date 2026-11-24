using System.Text;
using System.Text.Encodings.Web;

namespace MudAdmin.Api.Serialization.SensitiveTerms;

/// <summary>
/// 文本替换器：按"来源长度降序"做单次扫描，最长优先、命中后跳过整个来源串（不递归替换）。
/// 来源串预先按首字符分组，避免每个位置遍历全部规则；同时缓存 UTF-8 原文与默认编码器的
/// <c>\uXXXX</c> 转义形式，供响应体字节级快速探测（默认编码器会把中文转义，直接匹配原文不会命中）。
/// </summary>
public sealed class TermAliasMatcher
{
    private sealed record Entry(string From, string To, byte[] RawBytes, byte[]? EscapedBytes);

    /// <summary>空匹配器（任何文本原样返回）</summary>
    public static readonly TermAliasMatcher Empty = new([]);

    private readonly Entry[] _entries;
    private readonly Dictionary<char, Entry[]> _byFirstChar;

    private TermAliasMatcher(Entry[] entries)
    {
        _entries = entries;
        _byFirstChar = entries
            .GroupBy(static entry => entry.From[0])
            .ToDictionary(static group => group.Key, static group => group.ToArray());
    }

    public bool IsEmpty => _entries.Length == 0;

    /// <summary>构造匹配器；重复来源串只保留首次出现</summary>
    public static TermAliasMatcher Create(IEnumerable<(string From, string To)> pairs)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<Entry>();
        foreach (var (from, to) in pairs)
        {
            if (string.IsNullOrEmpty(from) || !seen.Add(from))
            {
                continue;
            }

            var encoded = JavaScriptEncoder.Default.Encode(from);
            var escaped = encoded.Equals(from, StringComparison.Ordinal)
                ? null
                : Encoding.UTF8.GetBytes(encoded);
            entries.Add(new Entry(from, to, Encoding.UTF8.GetBytes(from), escaped));
        }

        if (entries.Count == 0)
        {
            return Empty;
        }

        entries.Sort(static (left, right) => right.From.Length.CompareTo(left.From.Length));
        return new TermAliasMatcher(entries.ToArray());
    }

    /// <summary>对文本应用替换；未命中时返回原引用</summary>
    public string Replace(string value)
    {
        if (_entries.Length == 0 || value.Length == 0)
        {
            return value;
        }

        StringBuilder? builder = null;
        var index = 0;
        var last = 0;
        while (index < value.Length)
        {
            var entry = FindAt(value, index);
            if (entry is null)
            {
                index++;
                continue;
            }

            builder ??= new StringBuilder(value.Length + 8);
            builder.Append(value, last, index - last).Append(entry.To);
            index += entry.From.Length;
            last = index;
        }

        return builder is null ? value : builder.Append(value, last, value.Length - last).ToString();
    }

    public bool TryReplace(string value, int maxResultLength, out string result)
    {
        result = value;
        if (_entries.Length == 0 || value.Length == 0)
        {
            return true;
        }

        long length = value.Length;
        for (var index = 0; index < value.Length;)
        {
            var entry = FindAt(value, index);
            if (entry is null)
            {
                index++;
                continue;
            }

            length += entry.To.Length - entry.From.Length;
            if (length > maxResultLength)
            {
                return false;
            }
            index += entry.From.Length;
        }

        result = Replace(value);
        return true;
    }

    /// <summary>文本是否包含任一来来源串</summary>
    public bool Contains(string value)
    {
        if (_entries.Length == 0 || value.Length == 0)
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            if (FindAt(value, index) is not null)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>字节级快速探测：命中已知形式，或报文含 JSON 转义时保守进入令牌解析</summary>
    public bool MayMatch(ReadOnlySpan<byte> payload)
    {
        foreach (var entry in _entries)
        {
            if (payload.IndexOf(entry.RawBytes) >= 0)
            {
                return true;
            }
            if (entry.EscapedBytes is not null && payload.IndexOf(entry.EscapedBytes) >= 0)
            {
                return true;
            }
        }

        return payload.IndexOf((byte)'\\') >= 0;
    }

    private Entry? FindAt(string value, int index)
    {
        if (!_byFirstChar.TryGetValue(value[index], out var candidates))
        {
            return null;
        }

        foreach (var candidate in candidates)
        {
            if (value.AsSpan(index).StartsWith(candidate.From.AsSpan(), StringComparison.Ordinal))
            {
                return candidate;
            }
        }
        return null;
    }
}
