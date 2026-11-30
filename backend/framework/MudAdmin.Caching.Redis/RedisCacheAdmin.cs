using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>
/// 缓存运维实现（对应源 CacheController / RedisUtils.keys 的监控面）：
/// 仅监控模块注入本端口；键枚举统一走 SCAN，禁止 KEYS 阻塞生产库。
/// </summary>
public sealed class RedisCacheAdmin(IConnectionMultiplexer connection, IOptionsMonitor<RedisOptions> options)
    : ICacheAdmin
{
    /// <summary>库号按调用读取当前配置（安装期热替换连接后监控页不会仍指向旧库）</summary>
    private (IServer Server, int DatabaseIndex) Target
        => LazyConnection.GetServerTarget(connection, options.CurrentValue.Database);

    public async Task<IReadOnlyList<string>> ScanKeysAsync(string pattern, int? maxKeys = null,
        CancellationToken ct = default)
    {
        var (server, databaseIndex) = Target;
        var limit = maxKeys ?? options.CurrentValue.MonitorScanMaxKeys;
        var keys = new List<string>();
        await foreach (var key in server.KeysAsync(databaseIndex, pattern: pattern, pageSize: 200)
                           .WithCancellation(ct))
        {
            keys.Add(key.ToString());
            if (keys.Count >= limit)
            {
                break;
            }
        }
        return keys;
    }

    public async Task<long> GetDatabaseSizeAsync(CancellationToken ct = default)
    {
        var (server, databaseIndex) = Target;
        return await server.DatabaseSizeAsync(databaseIndex).WaitAsync(ct);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetServerInfoAsync(string? section = null,
        CancellationToken ct = default)
    {
        var (server, _) = Target;
        var info = await server.InfoAsync(section).WaitAsync(ct);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in info)
        {
            foreach (var item in group)
            {
                result[item.Key] = item.Value;
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<CacheCommandStat>> GetCommandStatsAsync(CancellationToken ct = default)
    {
        var info = await GetServerInfoAsync("commandstats", ct);
        var list = new List<CacheCommandStat>();
        foreach (var (key, value) in info)
        {
            if (!key.StartsWith("cmdstat_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = key["cmdstat_".Length..];
            var calls = ExtractNumber(value, "calls=", ",usec");
            list.Add(new CacheCommandStat(name, calls));
        }
        return list;
    }

    public async Task<string?> GetValueAsync(string key, CancellationToken ct = default)
    {
        var database = LazyConnection.GetDatabase(connection, options.CurrentValue.Database);
        var type = await database.KeyTypeAsync(key).WaitAsync(ct);
        switch (type)
        {
            case RedisType.None:
                return null;
            case RedisType.String:
                return await database.StringGetAsync(key).WaitAsync(ct);
            case RedisType.Set:
            {
                var members = await database.SetMembersAsync(key).WaitAsync(ct);
                return string.Join('\n', members.Select(member => member.ToString()));
            }
            case RedisType.Hash:
            {
                var entries = await database.HashGetAllAsync(key).WaitAsync(ct);
                return string.Join('\n', entries.Select(entry => $"{entry.Name}: {entry.Value}"));
            }
            case RedisType.List:
            {
                var items = await database.ListRangeAsync(key).WaitAsync(ct);
                return string.Join('\n', items.Select(item => item.ToString()));
            }
            default:
                // ZSet/Stream 等复杂类型不在监控页展开（避免一次性拉全量）
                return $"<{type}>";
        }
    }

    public async Task<bool> RemoveKeyAsync(string key, CancellationToken ct = default)
        => await LazyConnection.GetDatabase(connection, options.CurrentValue.Database)
            .KeyDeleteAsync(key).WaitAsync(ct);

    public async Task<long> RemoveByPatternAsync(string pattern, CancellationToken ct = default)
    {
        var (server, databaseIndex) = Target;
        var database = server.Multiplexer.GetDatabase(databaseIndex);
        long removed = 0;
        var batch = new List<RedisKey>(256);
        await foreach (var key in server.KeysAsync(databaseIndex, pattern: pattern, pageSize: 200)
                           .WithCancellation(ct))
        {
            batch.Add(key);
            if (batch.Count >= 256)
            {
                removed += await database.KeyDeleteAsync([.. batch]).WaitAsync(ct);
                batch.Clear();
            }
        }
        if (batch.Count > 0)
        {
            removed += await database.KeyDeleteAsync([.. batch]).WaitAsync(ct);
        }
        return removed;
    }

    /// <summary>从 "calls=12,usec=34,usec_per_call=2.8" 中截取数值（对应源 StringUtils.substringBetween）</summary>
    private static string ExtractNumber(string property, string start, string end)
    {
        var from = property.IndexOf(start, StringComparison.OrdinalIgnoreCase);
        if (from < 0)
        {
            return string.Empty;
        }
        from += start.Length;
        var to = property.IndexOf(end, from, StringComparison.OrdinalIgnoreCase);
        return to < 0 ? property[from..] : property[from..to];
    }
}
