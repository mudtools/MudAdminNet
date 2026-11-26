using FreeSql;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 客户端策略只读实现（sys_client）：与 <see cref="SystemDirectory"/> 同源读侧，
/// 结果进缓存（60 秒 TTL），避免鉴权热路径每请求一次 SQL；
/// 客户端 CRUD 变更后最多 60 秒生效（与源端 sa-token 会话刷新粒度同量级）。
/// </summary>
public sealed class ClientPolicyReader(IFreeSql fsql, ICacheStore cache) : IClientPolicyReader
{
    private static readonly TimeSpan CacheExpiry = TimeSpan.FromSeconds(60);

    public async Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return null;
        }

        var cacheKey = CacheConstants.SysClientKey + clientId;
        var cached = await cache.GetAsync<ClientPolicy>(cacheKey, ct);
        if (cached is not null)
        {
            return cached;
        }

        // del_flag 由全局过滤器排除，无需显式条件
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
            Name = entity.ClientKey ?? entity.ClientId ?? clientId,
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
}
