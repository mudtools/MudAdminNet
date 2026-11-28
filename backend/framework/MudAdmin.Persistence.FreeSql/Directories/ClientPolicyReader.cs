using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 客户端策略读取与缓存失效实现（sys_client）。缓存回填与失效共用同键锁，
/// 防止“读旧库 → 提交后失效 → 旧值回填”；锁内查库保证获得锁后总能看到已提交策略。
/// </summary>
public sealed partial class ClientPolicyReader(
    IFreeSql fsql,
    ICacheStore cache,
    IDistributedLock distributedLock,
    TimeProvider? timeProvider = null,
    ILogger<ClientPolicyReader>? logger = null)
    : IClientPolicyReader, IClientPolicyCacheInvalidator
{
    private static readonly TimeSpan CacheExpiry = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LockExpiry = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LockWaitLimit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(50);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ILogger<ClientPolicyReader> _logger = logger ?? NullLogger<ClientPolicyReader>.Instance;

    public async Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return null;
        }

        var cacheKey = CacheConstants.SysClientKey + clientId;
        try
        {
            var cached = await cache.GetAsync<ClientPolicy>(cacheKey, ct);
            if (cached is not null)
            {
                return cached;
            }

            await using var lease = await AcquireAsync(clientId, ct);
            // 等锁期间可能已有请求回填，或变更消费者已完成失效，必须重新判断。
            cached = await cache.GetAsync<ClientPolicy>(cacheKey, ct);
            if (cached is not null)
            {
                return cached;
            }

            // del_flag 由全局过滤器排除；整个读取与回填均在锁内完成。
            var entity = await fsql.Select<SysClient>()
                .Where(a => a.ClientId == clientId)
                .FirstAsync(ct);
            if (entity is null)
            {
                return null;
            }

            var policy = new ClientPolicy(
                entity.ClientId ?? clientId,
                !entity.IsDisabled,
                SysClient.SplitRules(entity.AccessPath, SysClient.NormalizeAccessPath),
                SysClient.SplitRules(entity.IpWhitelist))
            {
                Name = BrandingConstants.ResolveClientName(entity.ClientKey),
                Domain = entity.Domain,
                GrantTypes = SysClient.SplitRules(entity.GrantType),
                DeviceType = entity.DeviceType ?? "pc",
                MinClientVersion = entity.MinClientVersion,
                ActiveTimeout = entity.ActiveTimeout ?? 0,
                Timeout = entity.Timeout ?? 0
            };

            await cache.SetAsync(cacheKey, policy, CacheExpiry, ct);
            return policy;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 读取失败必须与“不存在/停用”区分，交由中间件按 FailOpen 配置决策。
            Log.LogReadFailed(_logger, ex, clientId);
            throw;
        }
    }

    public async Task InvalidateAsync(string clientId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return;
        }

        await using var lease = await AcquireAsync(clientId, ct);
        await cache.RemoveAsync(CacheConstants.SysClientKey + clientId, ct);
    }

    private async ValueTask<PolicyCacheLease> AcquireAsync(string clientId, CancellationToken ct)
    {
        var lockKey = CacheConstants.SysClientKey + clientId + ":lock";
        var token = Guid.NewGuid().ToString("N");
        var deadline = _timeProvider.GetUtcNow() + LockWaitLimit;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (await distributedLock.LockTakeAsync(lockKey, token, LockExpiry, ct))
            {
                return new PolicyCacheLease(distributedLock, lockKey, token);
            }
            if (_timeProvider.GetUtcNow() >= deadline)
            {
                throw new TimeoutException($"获取客户端策略缓存锁超时：{clientId}");
            }
            await Task.Delay(LockRetryDelay, _timeProvider, ct);
        }
    }

    private sealed class PolicyCacheLease(
        IDistributedLock distributedLock,
        string lockKey,
        string token) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            // 请求取消不能跳过释放；只释放本持有者的 token。
            await distributedLock.LockReleaseAsync(lockKey, token, CancellationToken.None);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "读取客户端策略失败（客户端 {ClientId}）")]
        public static partial void LogReadFailed(ILogger logger, Exception exception, string clientId);
    }
}
