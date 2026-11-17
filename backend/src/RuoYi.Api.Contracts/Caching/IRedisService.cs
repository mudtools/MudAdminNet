using StackExchange.Redis;

namespace RuoYi.Api.Contracts.Caching;

/// <summary>
/// Redis 服务抽象（对应源 RedisUtils/Redisson；实现见 Infrastructure.Caching.RedisService）。
/// </summary>
public interface IRedisService
{
    IDatabase Database { get; }

    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);

    Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default);

    Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default);

    Task<bool> RemoveAsync(string key, CancellationToken ct = default);

    Task<bool> ExistsAsync(string key, CancellationToken ct = default);

    Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default);

    Task<bool> LockTakeAsync(string key, string token, TimeSpan expiry);

    Task<bool> LockReleaseAsync(string key, string token);

    /// <summary>执行 Lua 脚本（限流令牌桶等原子操作）</summary>
    Task<object?> ExecuteLuaAsync(string key, RedisKey[] keys, RedisValue[]? values = null);
}