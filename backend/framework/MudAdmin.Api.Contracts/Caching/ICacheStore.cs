namespace MudAdmin.Api.Contracts.Caching;

/// <summary>
/// 缓存端口（对应源 RedisUtils 的通用读写语义）。
/// 实现位于 Infrastructure.Caching；契约层不暴露任何 Redis 客户端类型，序列化策略由实现统一负责
/// （双跑期 LoginUser 的编码一致性依赖该约定，见 docs/需求说明-01-系统基础设施.md）。
/// </summary>
public interface ICacheStore
{
    /// <summary>读取并反序列化</summary>
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);

    /// <summary>批量读取（一次 MGET）；未命中的键不出现在结果中</summary>
    Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys, CancellationToken ct = default);

    /// <summary>写入（expiry 为 null 表示持久化）</summary>
    Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default);

    /// <summary>批量写入（一次 pipeline，expiry 为 null 表示持久化）</summary>
    Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null, CancellationToken ct = default);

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

    /// <summary>原子读取并删除（GETDEL 语义）；key 不存在返回 null。用于 refresh 单次兑换等防重放场景</summary>
    Task<T?> TakeAsync<T>(string key, CancellationToken ct = default);

    /// <summary>集合添加成员（SADD；expiry 非 null 时刷新集合 TTL）</summary>
    Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default);

    /// <summary>集合移除成员（SREM）</summary>
    Task SetRemoveAsync(string key, string member, CancellationToken ct = default);

    /// <summary>集合全部成员（SMEMBERS）</summary>
    Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default);
}
