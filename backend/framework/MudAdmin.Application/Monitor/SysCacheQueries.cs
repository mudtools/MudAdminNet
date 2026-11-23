using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.Monitor;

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

/// <summary>清空目录内全部缓存（对应源 DELETE /monitor/cache/clearCacheAll；高危，仅超管；不触目录外基础设施键）</summary>
public sealed record ClearCacheAllCommand : ICommand<bool>;

/// <summary>按名称清理：名称必须在目录内；会话缓存走完整撤销链（refresh + SSE 联动），不直删键</summary>
public sealed class ClearCacheNameCommandHandler(
    ICacheAdmin cacheAdmin,
    ICurrentUser currentUser,
    IUserSessionManager sessionManager)
    : ICommandHandler<ClearCacheNameCommand, bool>
{
    public async ValueTask<bool> Handle(ClearCacheNameCommand command, CancellationToken cancellationToken)
    {
        var descriptor = CacheCatalog.Find(command.CacheName)
                         ?? throw new DomainException($"未知的缓存名称[{command.CacheName}]");
        CacheCatalog.EnsureAccessible(descriptor, currentUser);

        if (descriptor.CacheName == CacheCatalog.LoginTokens)
        {
            await SessionCacheCleaner.RevokeAllAsync(cacheAdmin, sessionManager, descriptor, cancellationToken);
            return true;
        }

        await cacheAdmin.RemoveByPatternAsync(descriptor.KeyPattern, cancellationToken);
        return true;
    }
}

/// <summary>按键清理：键必须属于目录内任一缓存前缀；会话键走完整撤销链，不直删键</summary>
public sealed class ClearCacheKeyCommandHandler(
    ICacheAdmin cacheAdmin,
    ICurrentUser currentUser,
    IUserSessionManager sessionManager)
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
        CacheCatalog.EnsureKeyAccessible(key, currentUser);

        if (key.StartsWith(TokenConstants.LoginTokenPrefix, StringComparison.OrdinalIgnoreCase))
        {
            await sessionManager.RevokeByTokenAsync(key[TokenConstants.LoginTokenPrefix.Length..], cancellationToken);
            return true;
        }
        return await cacheAdmin.RemoveKeyAsync(key, cancellationToken);
    }
}

/// <summary>清空目录内全部缓存（仅超管；会话走撤销链，其余按前缀批量删除；目录外键不受影响）</summary>
public sealed class ClearCacheAllCommandHandler(
    ICacheAdmin cacheAdmin,
    ICurrentUser currentUser,
    IUserSessionManager sessionManager)
    : ICommandHandler<ClearCacheAllCommand, bool>
{
    public async ValueTask<bool> Handle(ClearCacheAllCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.LoginUser?.IsSuperAdmin != true)
        {
            throw new DomainException("没有访问权限");
        }

        foreach (var descriptor in CacheCatalog.All)
        {
            if (descriptor.CacheName == CacheCatalog.LoginTokens)
            {
                await SessionCacheCleaner.RevokeAllAsync(cacheAdmin, sessionManager, descriptor, cancellationToken);
            }
            else
            {
                await cacheAdmin.RemoveByPatternAsync(descriptor.KeyPattern, cancellationToken);
            }
        }
        return true;
    }
}

/// <summary>会话缓存清理：枚举会话键后逐个走撤销链（撤销 + refresh 清理 + SSE 广播）</summary>
internal static class SessionCacheCleaner
{
    public static async Task RevokeAllAsync(ICacheAdmin cacheAdmin, IUserSessionManager sessionManager,
        CacheNameDescriptor descriptor, CancellationToken ct)
    {
        var prefix = descriptor.KeyPattern.TrimEnd('*');
        foreach (var key in await cacheAdmin.ScanKeysAsync(descriptor.KeyPattern, ct: ct))
        {
            await sessionManager.RevokeByTokenAsync(key[prefix.Length..], ct);
        }
    }
}
