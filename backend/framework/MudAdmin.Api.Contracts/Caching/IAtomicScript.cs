namespace MudAdmin.Api.Contracts.Caching;

/// <summary>
/// 原子脚本端口（限流固定窗口、配额预扣等需要 Redis 端原子性的场景）。
/// 参数只接受基元类型，避免把 Redis 客户端类型带入契约层；返回值约定为整数结果。
/// 脚本正文统一经 <see cref="RedisScript"/> 载体传入，不允许调用方传裸脚本文本。
/// </summary>
public interface IAtomicScript
{
    /// <summary>执行 <see cref="RedisScript"/> 声明的 Lua 脚本；<paramref name="keys"/> 对应 KEYS，<paramref name="args"/> 对应 ARGV</summary>
    Task<long?> ExecuteAsync(RedisScript script, string[] keys, string[]? args = null,
        CancellationToken ct = default);
}
