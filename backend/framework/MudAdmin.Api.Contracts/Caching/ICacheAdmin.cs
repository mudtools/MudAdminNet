namespace MudAdmin.Api.Contracts.Caching;

/// <summary>Redis 命令统计项（源 CacheController 的 commandstats 解析结果：name/value 二元组）</summary>
public sealed record CacheCommandStat(string Name, string Value);

/// <summary>
/// 缓存运维端口（监控能力：键枚举、库大小、INFO、命令统计）。
/// 与 <see cref="ICacheStore"/> 分离：业务读写不应拿到键空间扫描能力，只有监控模块注入本端口。
/// 实现位于 Infrastructure.Caching，契约层不暴露 Redis 客户端类型。
/// 实现只允许发送 GodClassArchitectureTests 登记的白名单命令（INFO/DBSIZE/SCAN 与键读写），新增命令需先评审登记。
/// </summary>
public interface ICacheAdmin
{
    /// <summary>按模式枚举键（SCAN，非阻塞）。
    /// maxKeys 为本次枚举上限，缺省用 RedisOptions.MonitorScanMaxKeys；达到上限即停止（超限截断）。</summary>
    Task<IReadOnlyList<string>> ScanKeysAsync(string pattern, int? maxKeys = null, CancellationToken ct = default);

    /// <summary>当前库键总数（INFO keyspace / DBSIZE）</summary>
    Task<long> GetDatabaseSizeAsync(CancellationToken ct = default);

    /// <summary>服务端 INFO（section 为 null 表示全部）</summary>
    Task<IReadOnlyDictionary<string, string>> GetServerInfoAsync(string? section = null,
        CancellationToken ct = default);

    /// <summary>命令调用统计（INFO commandstats 解析为 name=calls 列表）</summary>
    Task<IReadOnlyList<CacheCommandStat>> GetCommandStatsAsync(CancellationToken ct = default);

    /// <summary>读取单键内容（字符串直出；集合/哈希按成员逐行拼接，供监控页展示）</summary>
    Task<string?> GetValueAsync(string key, CancellationToken ct = default);

    /// <summary>删除单键</summary>
    Task<bool> RemoveKeyAsync(string key, CancellationToken ct = default);

    /// <summary>按模式删除（SCAN+DEL）</summary>
    Task<long> RemoveByPatternAsync(string pattern, CancellationToken ct = default);
}
