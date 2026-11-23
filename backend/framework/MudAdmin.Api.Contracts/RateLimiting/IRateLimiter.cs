namespace MudAdmin.Api.Contracts.RateLimiting;

/// <summary>
/// 限流端口（对应源 @RateLimiter(key, time, count)）：
/// Redis 计数器 + 固定窗口，超限返回 false，由调用方转为业务错误。
/// </summary>
public interface IRateLimiter
{
    /// <summary>在 <paramref name="window"/> 内最多允许 <paramref name="limit"/> 次</summary>
    Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default);
}
