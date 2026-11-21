using System.Globalization;

namespace RuoYi.Infrastructure.Serialization.Translation.Providers;

/// <summary>
/// 逗号分隔 ID 串的解析与拼接（对应源 TranslationInterface.parseLongIds / joinMappedValues）：
/// 支持单个 ID 与 "1,2,3" 形式的多值，译文按原顺序以逗号拼接，未命中的 ID 不占位。
/// </summary>
public static class TranslationIds
{
    /// <summary>多值分隔符（与源 DictService.SEPARATOR 一致）</summary>
    public const char Separator = ',';

    /// <summary>解析 ID 串（非数字片段忽略，重复 ID 去重并保持出现顺序）</summary>
    public static long[] Parse(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return [];
        }

        var seen = new HashSet<long>();
        var ids = new List<long>();
        foreach (var part in source.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && seen.Add(id))
            {
                ids.Add(id);
            }
        }
        return [.. ids];
    }

    /// <summary>按原顺序拼接译文；全部未命中返回 null</summary>
    public static string? Join(IReadOnlyList<long> ids, IReadOnlyDictionary<long, string?> values)
    {
        if (ids.Count == 0)
        {
            return null;
        }

        var parts = new List<string>(ids.Count);
        foreach (var id in ids)
        {
            if (values.TryGetValue(id, out var text) && !string.IsNullOrEmpty(text))
            {
                parts.Add(text);
            }
        }
        return parts.Count == 0 ? null : string.Join(Separator, parts);
    }
}
