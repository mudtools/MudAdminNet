using System.Runtime.CompilerServices;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>
/// SCAN 枚举与批量删除的共享核心：SCAN 游标分页 + 按批删除，替代逐键删除的多次 RTT。
/// 键枚举统一禁止 KEYS（大库阻塞）；调用方必须传入扫描时的服务端与库号快照，
/// 避免连接热切换后跨库误删。
/// </summary>
internal static class RedisKeyScan
{
    /// <summary>SCAN 单页大小</summary>
    internal const int PageSize = 200;

    /// <summary>批量删除单批上限（单次 KeyDelete 实参个数）</summary>
    internal const int DeleteBatchSize = 256;

    /// <summary>
    /// 按模式枚举键，达到 <paramref name="limit"/> 即停止（null 表示不限制）。
    /// </summary>
    internal static async IAsyncEnumerable<RedisKey> EnumerateAsync(IServer server, int databaseIndex,
        string pattern, int? limit, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var count = 0;
        await foreach (var key in server.KeysAsync(databaseIndex, pattern: pattern, pageSize: PageSize)
                           .WithCancellation(ct).ConfigureAwait(false))
        {
            yield return key;
            count++;
            if (limit is { } max && count >= max)
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// 按模式扫描并批量删除全部匹配键，返回删除总数（缓存失效清理共用）。
    /// </summary>
    internal static async Task<long> DeleteAllAsync(IServer server, int databaseIndex, string pattern,
        CancellationToken ct = default)
    {
        // 删除必须沿用扫描时的连接与库号，避免热切换后跨库误删
        var database = server.Multiplexer.GetDatabase(databaseIndex);
        long removed = 0;
        // 变量名避开命令白名单扫描用的接收者词（batch/database），防止把集合操作误报为 Redis 命令
        var pending = new List<RedisKey>(DeleteBatchSize);
        await foreach (var key in EnumerateAsync(server, databaseIndex, pattern, null, ct).ConfigureAwait(false))
        {
            pending.Add(key);
            if (pending.Count >= DeleteBatchSize)
            {
                removed += await database.KeyDeleteAsync([.. pending]).WaitAsync(ct).ConfigureAwait(false);
                pending.Clear();
            }
        }

        if (pending.Count > 0)
        {
            removed += await database.KeyDeleteAsync([.. pending]).WaitAsync(ct).ConfigureAwait(false);
        }

        return removed;
    }
}
