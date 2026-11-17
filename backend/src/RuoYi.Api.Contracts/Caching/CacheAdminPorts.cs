namespace RuoYi.Api.Contracts.Caching;

/// <summary>Redis 命令统计项（源 CacheController 的 commandstats 解析结果：name/value 二元组）</summary>
public sealed record CacheCommandStat(string Name, string Value);

/// <summary>
/// 缓存运维端口（对应源 RedisConnection.commands() 的监控能力：键枚举、库大小、INFO、命令统计）。
/// 与 <see cref="ICacheStore"/> 分离：业务读写不应拿到键空间扫描能力，只有监控模块注入本端口。
/// 实现位于 Infrastructure.Caching，契约层不暴露 Redis 客户端类型。
/// </summary>
public interface ICacheAdmin
{
    /// <summary>按模式枚举键（SCAN，非阻塞；对应源 RedisUtils.keys）</summary>
    Task<IReadOnlyList<string>> ScanKeysAsync(string pattern, CancellationToken ct = default);

    /// <summary>当前库键总数（INFO keyspace / DBSIZE）</summary>
    Task<long> GetDatabaseSizeAsync(CancellationToken ct = default);

    /// <summary>服务端 INFO（section 为 null 表示全部）</summary>
    Task<IReadOnlyDictionary<string, string>> GetServerInfoAsync(string? section = null,
        CancellationToken ct = default);

    /// <summary>命令调用统计（INFO commandstats 解析为 name=calls 列表）</summary>
    Task<IReadOnlyList<CacheCommandStat>> GetCommandStatsAsync(CancellationToken ct = default);
}
