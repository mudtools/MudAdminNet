namespace MudAdmin.Caching.Redis;

/// <summary>
/// 缓存连接热替换阶段：未应用 / 连接已切换但订阅处理器未就绪 / 全部就绪。
/// 连接切换与订阅重建是两件事，混为一谈会让"订阅降级"被误报成"需重启"。
/// </summary>
public enum RedisReloadPhase
{
    /// <summary>未配置、探活失败或切换被拒绝，当前进程仍使用旧连接</summary>
    NotApplied = 0,

    /// <summary>连接已切换到新目标，但订阅处理器重放失败（下次调用只补处理器，不重复建连）</summary>
    ConnectionReady = 1,

    /// <summary>连接与订阅处理器均已就绪</summary>
    HandlersReady = 2
}

/// <summary>
/// 热替换结果。<see cref="Success"/> 只在全部就绪时为 true；
/// 连接已切换而订阅降级时 Phase 为 <see cref="RedisReloadPhase.ConnectionReady"/>，
/// 调用方据此区分"自愈中"与"需重启"。
/// </summary>
public sealed record RedisReloadOutcome(RedisReloadPhase Phase, string? Failure)
{
    /// <summary>是否全部就绪（连接 + 订阅处理器）</summary>
    public bool Success => Phase == RedisReloadPhase.HandlersReady;

    /// <summary>连接是否已切换到新目标（含订阅待重建的中间态）</summary>
    public bool ConnectionApplied => Phase >= RedisReloadPhase.ConnectionReady;

    public static RedisReloadOutcome Ready { get; } = new(RedisReloadPhase.HandlersReady, null);

    public static RedisReloadOutcome Failed(RedisReloadPhase phase, string failure) => new(phase, failure);
}
