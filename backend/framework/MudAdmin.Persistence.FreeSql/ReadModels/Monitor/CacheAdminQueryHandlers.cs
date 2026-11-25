using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Application.Monitor;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

// 缓存运维读侧（对应源 CacheController 的 getNames/getKeys/getValue）：
// 名称→键前缀的映射集中在 CacheCatalog，Handler 只做校验与投影；会话缓存整体仅超管可见。

/// <summary>缓存名称清单（静态目录，不依赖 Redis；非超管过滤 SuperAdminOnly 项）</summary>
public sealed class GetCacheNamesQueryHandler(ICurrentUser currentUser)
    : IQueryHandler<GetCacheNamesQuery, IReadOnlyList<CacheNameVo>>
{
    public ValueTask<IReadOnlyList<CacheNameVo>> Handle(GetCacheNamesQuery query, CancellationToken cancellationToken)
    {
        var isSuperAdmin = currentUser.LoginUser?.IsSuperAdmin == true;
        return ValueTask.FromResult<IReadOnlyList<CacheNameVo>>(CacheCatalog.All
            .Where(item => isSuperAdmin || !item.SuperAdminOnly)
            .Select(item => new CacheNameVo { CacheName = item.CacheName, Remark = item.Remark })
            .ToList());
    }
}

/// <summary>某缓存下的键列表（SCAN 前缀，非阻塞）</summary>
public sealed class GetCacheKeysQueryHandler(ICacheAdmin cacheAdmin, ICurrentUser currentUser)
    : IQueryHandler<GetCacheKeysQuery, IReadOnlyList<string>>
{
    public async ValueTask<IReadOnlyList<string>> Handle(GetCacheKeysQuery query, CancellationToken cancellationToken)
    {
        var descriptor = CacheCatalog.Find(query.CacheName)
                         ?? throw new DomainException($"未知的缓存名称[{query.CacheName}]");
        CacheCatalog.EnsureAccessible(descriptor, currentUser);
        return await cacheAdmin.ScanKeysAsync(descriptor.KeyPattern, ct: cancellationToken);
    }
}

/// <summary>缓存键值详情（键必须属于所选缓存，避免跨缓存读取）</summary>
public sealed class GetCacheValueQueryHandler(ICacheAdmin cacheAdmin, ICurrentUser currentUser)
    : IQueryHandler<GetCacheValueQuery, CacheInfoVo>
{
    public async ValueTask<CacheInfoVo> Handle(GetCacheValueQuery query, CancellationToken cancellationToken)
    {
        var descriptor = CacheCatalog.Find(query.CacheName)
                         ?? throw new DomainException($"未知的缓存名称[{query.CacheName}]");
        CacheCatalog.EnsureAccessible(descriptor, currentUser);
        var key = query.CacheKey?.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new DomainException("缓存键不能为空");
        }
        if (!key.StartsWith(descriptor.KeyPattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException($"缓存键[{key}]不属于缓存[{descriptor.CacheName}]");
        }

        var value = await cacheAdmin.GetValueAsync(key, cancellationToken)
                    ?? throw new ServiceException("缓存键不存在或已过期");
        return new CacheInfoVo { CacheName = descriptor.CacheName, CacheKey = key, CacheValue = value };
    }
}
