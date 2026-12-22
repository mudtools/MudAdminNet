using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Options;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>
/// HybridCache L2 的 Redis 实现：每次操作都从稳定连接代理和当前库号解析 IDatabase，
/// 避免 StackExchange.Redis 缓存旧 IDatabase 后在安装热切换时继续访问旧连接或旧库。
/// </summary>
public sealed class RedisDistributedCache(IConnectionMultiplexer connection, IOptionsMonitor<RedisOptions> options)
    : IDistributedCache
{
    private IDatabase Database => LazyConnection.GetDatabase(connection, options.CurrentValue.Database);

    public byte[]? Get(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var value = Database.StringGet(key);
        return value.IsNullOrEmpty ? null : (byte[]?)value;
    }

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
    {
        var expiry = ResolveEntry(key, value, options);
        if (expiry == TimeSpan.Zero)
        {
            Database.KeyDelete(key);
            return;
        }

        Database.StringSet(key, value, expiry, When.Always);
    }

    public void Remove(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Database.KeyDelete(key);
    }

    public async Task<byte[]?> GetAsync(string key, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        var value = await Database.StringGetAsync(key).WaitAsync(token);
        return value.IsNullOrEmpty ? null : (byte[]?)value;
    }

    public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options,
        CancellationToken token = default)
    {
        var expiry = ResolveEntry(key, value, options);
        if (expiry == TimeSpan.Zero)
        {
            await Database.KeyDeleteAsync(key).WaitAsync(token);
            return;
        }

        await Database.StringSetAsync(key, value, expiry, When.Always).WaitAsync(token);
    }

    public async Task RemoveAsync(string key, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        await Database.KeyDeleteAsync(key).WaitAsync(token);
    }

    public void Refresh(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
    }

    // HybridCache 的 L2 路径不调用 Refresh；Redis 值未保存过期策略，不能凭空推定并延长 TTL。
    public Task RefreshAsync(string key, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 校验写入入参并把条目过期选项折算为 Redis TTL；
    /// null 表示不带过期（持久化），Zero 表示立即过期（按删除处理）。
    /// </summary>
    private static TimeSpan? ResolveEntry(string key, byte[] value, DistributedCacheEntryOptions options)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(options);

        // 这里是有意的静态 UTC：HybridCache 条目过期换算不引入时钟注入复杂度，语义与绝对过期同公式
        var now = DateTimeOffset.UtcNow;
        if (options.AbsoluteExpiration is { } absolute)
        {
            return absolute <= now ? TimeSpan.Zero : absolute - now;
        }

        if (options.AbsoluteExpirationRelativeToNow is { } relative)
        {
            return relative <= TimeSpan.Zero ? TimeSpan.Zero : relative;
        }

        return options.SlidingExpiration is { } sliding && sliding > TimeSpan.Zero ? sliding : null;
    }
}
