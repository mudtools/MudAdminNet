namespace RuoYi.Api.Contracts.Caching;

/// <summary>
/// 缓存端口（对应源 RedisUtils 的通用读写语义）。
/// 实现位于 Infrastructure.Caching；契约层不暴露任何 Redis 客户端类型，序列化策略由实现统一负责
/// （双跑期 LoginUser 的编码一致性依赖该约定，见 docs §5.1/0.4）。
/// </summary>
public interface ICacheStore
{
    /// <summary>读取并反序列化</summary>
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);

    /// <summary>写入（expiry 为 null 表示持久化）</summary>
    Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default);

    /// <summary>仅当 key 不存在时写入（SETNX 语义）</summary>
    Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default);

    /// <summary>删除</summary>
    Task<bool> RemoveAsync(string key, CancellationToken ct = default);

    /// <summary>按模式删除（Redis SCAN+DEL；对应源 CacheUtils.clear(cacheNames) 的批量清空语义）</summary>
    Task RemoveByPatternAsync(string pattern, CancellationToken ct = default);

    /// <summary>是否存在</summary>
    Task<bool> ExistsAsync(string key, CancellationToken ct = default);

    /// <summary>原子自增（首次写入可带过期，用于计数/限流窗口）</summary>
    Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default);
}

/// <summary>
/// 分布式锁端口（对应源 lock4j + Redisson；token 为持有者标识，释放时校验防误删）。
/// </summary>
public interface IDistributedLock
{
    /// <summary>尝试获取锁</summary>
    Task<bool> LockTakeAsync(string key, string token, TimeSpan expiry, CancellationToken ct = default);

    /// <summary>释放锁（仅 token 匹配时成功）</summary>
    Task<bool> LockReleaseAsync(string key, string token, CancellationToken ct = default);
}

/// <summary>
/// 原子脚本端口（限流令牌桶/幂等/看门狗等需要 Redis 端原子性的场景）。
/// 参数只接受基元类型，避免把 Redis 客户端类型带入契约层；返回值约定为数值结果。
/// </summary>
public interface IAtomicScript
{
    /// <summary>执行 Lua 脚本；<paramref name="keys"/> 对应 KEYS，<paramref name="args"/> 对应 ARGV</summary>
    Task<long?> ExecuteAsync(string script, string[] keys, string[]? args = null, CancellationToken ct = default);
}
