using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Dtos.Monitor;

namespace RuoYi.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/CacheMonitorQueryHandler.cs。

/// <summary>
/// Redis 缓存监控信息（对应源 GET /monitor/cache）：
/// 服务端 INFO（扁平化）+ 当前库键数 + 命令调用统计。
/// </summary>
public sealed record GetCacheMonitorQuery : IQuery<CacheListInfoVo>;

/// <summary>缓存名称清单（对应源 GET /monitor/cache/getNames）</summary>
public sealed record GetCacheNamesQuery : IQuery<IReadOnlyList<CacheNameVo>>;

/// <summary>某缓存下的键列表（对应源 GET /monitor/cache/getKeys/{cacheName}）</summary>
public sealed record GetCacheKeysQuery(string CacheName) : IQuery<IReadOnlyList<string>>;

/// <summary>缓存键值详情（对应源 GET /monitor/cache/getValue/{cacheName}/{cacheKey}）</summary>
public sealed record GetCacheValueQuery(string CacheName, string CacheKey) : IQuery<CacheInfoVo>;

/// <summary>按缓存名称清理（对应源 DELETE /monitor/cache/clearCacheName/{cacheName}）</summary>
public sealed record ClearCacheNameCommand(string CacheName) : ICommand<bool>;

/// <summary>按缓存键清理（对应源 DELETE /monitor/cache/clearCacheKey/{cacheKey}）</summary>
public sealed record ClearCacheKeyCommand(string CacheKey) : ICommand<bool>;

/// <summary>清空当前库（对应源 DELETE /monitor/cache/clearCacheAll；高危，仅管理员菜单可达）</summary>
public sealed record ClearCacheAllCommand : ICommand<bool>;

/// <summary>按名称清理：名称必须在目录内，避免用接口误删任意前缀</summary>
public sealed class ClearCacheNameCommandHandler(ICacheAdmin cacheAdmin)
    : ICommandHandler<ClearCacheNameCommand, bool>
{
    public async ValueTask<bool> Handle(ClearCacheNameCommand command, CancellationToken cancellationToken)
    {
        var descriptor = CacheCatalog.Find(command.CacheName)
                         ?? throw new DomainException($"未知的缓存名称[{command.CacheName}]");
        await cacheAdmin.RemoveByPatternAsync(descriptor.KeyPattern, cancellationToken);
        return true;
    }
}

/// <summary>按键清理：键必须属于目录内任一缓存前缀（防越权删除会话等关键键）</summary>
public sealed class ClearCacheKeyCommandHandler(ICacheAdmin cacheAdmin)
    : ICommandHandler<ClearCacheKeyCommand, bool>
{
    public async ValueTask<bool> Handle(ClearCacheKeyCommand command, CancellationToken cancellationToken)
    {
        var key = command.CacheKey?.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new DomainException("缓存键不能为空");
        }
        if (!CacheCatalog.IsManagedKey(key))
        {
            throw new DomainException($"缓存键[{key}]不在可管理范围内");
        }
        return await cacheAdmin.RemoveKeyAsync(key, cancellationToken);
    }
}

/// <summary>清空当前库（返回被清理的键数，便于审计）</summary>
public sealed class ClearCacheAllCommandHandler(ICacheAdmin cacheAdmin)
    : ICommandHandler<ClearCacheAllCommand, bool>
{
    public async ValueTask<bool> Handle(ClearCacheAllCommand command, CancellationToken cancellationToken)
    {
        await cacheAdmin.FlushDatabaseAsync(cancellationToken);
        return true;
    }
}
