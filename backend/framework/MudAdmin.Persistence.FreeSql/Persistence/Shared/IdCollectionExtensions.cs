namespace MudAdmin.Persistence.FreeSql;

/// <summary>
/// ID 集合归一：仓储/目录读取里"null → 空数组、去重可选"的重复守卫收敛到一处。
/// </summary>
internal static class IdCollectionExtensions
{
    /// <summary>归一为数组：null / 空 → 空数组；已是数组则原样返回，否则拷贝。</summary>
    public static long[] Normalize(this IReadOnlyCollection<long>? ids)
        => ids is null || ids.Count == 0 ? [] : ids as long[] ?? [.. ids];
}
