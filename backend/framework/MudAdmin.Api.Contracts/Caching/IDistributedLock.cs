namespace MudAdmin.Api.Contracts.Caching;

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
