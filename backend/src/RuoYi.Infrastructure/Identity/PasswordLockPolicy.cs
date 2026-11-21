using RuoYi.Api.Contracts.Caching;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 密码错误计数与账号锁定策略（W6/B8，对齐源端 SysPasswordService）：
/// - 登录前检查锁定键（pwd_err_lock:{userName}），存在即拒绝；
/// - 密码校验失败递增计数键（pwd_err_cnt:{userName}），达到阈值写锁定键（TTL = lockTime 分钟）并清计数键；
/// - 参数（最大错误次数/锁定时长）由调用方从 sys_config 读取后传入，本类保持纯逻辑可测。
/// </summary>
public sealed class PasswordLockPolicy(ICacheStore cache)
{
    public async Task EnsureNotLockedAsync(string? username, int maxRetryCount, int lockMinutes,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(username))
        {
            return;
        }
        if (await cache.ExistsAsync(CacheConstants.PWD_ERR_LOCK_KEY + username, ct))
        {
            throw new UserException($"密码输入错误{maxRetryCount}次，帐户锁定{lockMinutes}分钟");
        }
    }

    public async Task RecordFailureAsync(string? username, int maxRetryCount, int lockMinutes,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(username))
        {
            return;
        }

        var count = await cache.IncrementAsync(CacheConstants.PWD_ERR_CNT_KEY + username, ct: ct);
        if (count >= maxRetryCount)
        {
            await cache.SetAsync(CacheConstants.PWD_ERR_LOCK_KEY + username, "1",
                TimeSpan.FromMinutes(lockMinutes), ct);
            await cache.RemoveAsync(CacheConstants.PWD_ERR_CNT_KEY + username, ct);
        }
    }
}