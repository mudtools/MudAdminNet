namespace MudAdmin.Api.Contracts.Caching;

/// <summary>
/// 原子脚本端口（限流令牌桶/幂等/看门狗等需要 Redis 端原子性的场景）。
/// 参数只接受基元类型，避免把 Redis 客户端类型带入契约层；返回值约定为数值结果。
/// </summary>
public interface IAtomicScript
{
    /// <summary>执行 Lua 脚本；<paramref name="keys"/> 对应 KEYS，<paramref name="args"/> 对应 ARGV</summary>
    Task<long?> ExecuteAsync(string script, string[] keys, string[]? args = null, CancellationToken ct = default);
}
