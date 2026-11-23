namespace MudAdmin.SharedKernel.Utils;

/// <summary>
/// 逗号分隔 ID 串解析（源端 <c>@PathVariable Long[]</c> 的等价绑定）：
/// 空项与非法项直接跳过，保持源端宽松绑定语义。
/// </summary>
public static class IdListUtils
{
    /// <summary>解析逗号分隔的长整型 ID 串；空/空白返回空数组</summary>
    public static long[] ParseLongIds(string? ids)
    {
        if (string.IsNullOrWhiteSpace(ids))
        {
            return [];
        }

        var result = new List<long>();
        foreach (var item in ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(item, out var id))
            {
                result.Add(id);
            }
        }

        return [.. result];
    }
}
