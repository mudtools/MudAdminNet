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
    private readonly Dictionary<byte, Entry[]> _byFirstByte;
    private readonly byte[] _candidateFirstBytes;

    private TermAliasMatcher(Entry[] entries)
    {
        _entries = entries;
        _byFirstChar = entries
            .GroupBy(static entry => entry.From[0])
            .ToDictionary(static group => group.Key, static group => group.ToArray());

        var firstBytes = new HashSet<byte> { (byte)'\\' };
        var byteGroups = new Dictionary<byte, List<Entry>>();
        foreach (var entry in entries)
        {
            AddByteCandidate(entry.RawBytes[0], entry);
            if (entry.EscapedBytes is not null)
            {
                AddByteCandidate(entry.EscapedBytes[0], entry);
            }
        }

        _candidateFirstBytes = firstBytes.ToArray();
        _byFirstByte = byteGroups.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToArray());

        void AddByteCandidate(byte firstByte, Entry entry)
        {
            firstBytes.Add(firstByte);
            if (!byteGroups.TryGetValue(firstByte, out var group))
            {
                group = [];
                byteGroups.Add(firstByte, group);
            }

            if (group.Count == 0 || !ReferenceEquals(group[^1], entry))
            {
                group.Add(entry);
            }
        }
    }

    public bool IsEmpty => _entries.Length == 0;

    /// <summary>最长来源串长度（E-6 流式滑窗的保留窗口大小依据；空匹配器为 0）</summary>
    public int MaxPatternLength => _entries.Length == 0 ? 0 : _entries[0].From.Length;

    /// <summary>
    /// 枚举文本中全部命中区间（与 <see cref="Replace"/> 同口径：最长优先、从左到右、命中后跳过整个来源串）。
    /// E-6 流式掩码用它定位命中位置以做跨帧安全切分。
    /// </summary>
    public IReadOnlyList<(int Start, int Length, string To)> FindMatches(string value)
    {
        if (_entries.Length == 0 || value.Length == 0)
        {
            return [];
        }

        var matches = new List<(int Start, int Length, string To)>();
        var index = 0;
        while (index < value.Length)
        {
            var entry = FindAt(value, index);
            if (entry is null)
            {
                index++;
                continue;
            }

            matches.Add((index, entry.From.Length, entry.To));
            index += entry.From.Length;
        }

        return matches;
    }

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
        var matched = false;
        for (var index = 0; index < value.Length;)
        {
            var entry = FindAt(value, index);
            if (entry is null)
            {
                index++;
                continue;
            }

            matched = true;
            length += entry.To.Length - entry.From.Length;
            if (length > maxResultLength)
            {
                return false;
            }
            index += entry.From.Length;
        }

        if (matched)
        {
            result = Replace(value);
        }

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
        var remaining = payload;
        while (!remaining.IsEmpty)
        {
            var relativeIndex = remaining.IndexOfAny(_candidateFirstBytes);
            if (relativeIndex < 0)
            {
                return false;
            }

            var index = payload.Length - remaining.Length + relativeIndex;
            if (payload[index] == (byte)'\\')
            {
                return true;
            }

            remaining = remaining.Slice(relativeIndex + 1);
            if (!_byFirstByte.TryGetValue(payload[index], out var candidates))
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                if (payload.Slice(index).StartsWith(candidate.RawBytes)
                    || (candidate.EscapedBytes is not null
                        && payload.Slice(index).StartsWith(candidate.EscapedBytes)))
                {
                    return true;
                }
            }
        }

        return false;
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
