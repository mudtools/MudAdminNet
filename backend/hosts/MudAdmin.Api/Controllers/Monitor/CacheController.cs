using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Filters;
using MudAdmin.Application.Monitor;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Monitor;

/// <summary>
/// 缓存监控控制器（对应源 CacheController，/monitor/cache）。
/// 数据来源：ICacheAdmin（INFO / DBSIZE / commandstats），不暴露 Redis 客户端类型。
/// </summary>
[ApiController]
[OperLog("缓存监控")]
[Route("monitor/cache")]
[Authorize]
public sealed class CacheController(IMediator mediator) : ControllerBase
{
    /// <summary>Redis 监控信息（GET /monitor/cache）</summary>
    [OperLog("缓存监控", BusinessType.Other, Action = "查询缓存监控", Target = "缓存")]
    [HttpGet]
    [RequirePermission("monitor:cache:list")]
    public async Task<R<CacheListInfoVo>> GetInfo(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetCacheMonitorQuery(), ct));

    /// <summary>缓存名称清单（GET /monitor/cache/getNames）</summary>
    [OperLog("缓存监控", BusinessType.Other, Action = "查询缓存名称", Target = "缓存")]
    [HttpGet("getNames")]
    [RequirePermission("monitor:cache:list")]
    public async Task<R<IReadOnlyList<CacheNameVo>>> GetNames(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetCacheNamesQuery(), ct));

    /// <summary>某缓存下的键列表（GET /monitor/cache/getKeys/{cacheName}）</summary>
    [OperLog("缓存监控", BusinessType.Other, Action = "查询缓存键", Target = "缓存", TargetRouteKey = "cacheName")]
    [HttpGet("getKeys/{cacheName}")]
    [RequirePermission("monitor:cache:list")]
    public async Task<R<IReadOnlyList<string>>> GetKeys([FromRoute] string cacheName, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetCacheKeysQuery(cacheName), ct));

    /// <summary>缓存键值详情（GET /monitor/cache/getValue/{cacheName}/{cacheKey}）</summary>
    [OperLog("缓存监控", BusinessType.Other, Action = "查询缓存值", Target = "缓存", TargetRouteKey = "cacheKey")]
    [HttpGet("getValue/{cacheName}/{cacheKey}")]
    [RequirePermission("monitor:cache:list")]
    public async Task<R<CacheInfoVo>> GetValue([FromRoute] string cacheName, [FromRoute] string cacheKey,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetCacheValueQuery(cacheName, cacheKey), ct));

    /// <summary>按缓存名称清理（DELETE /monitor/cache/clearCacheName/{cacheName}）</summary>
    [HttpDelete("clearCacheName/{cacheName}")]
    [OperLog("缓存监控", BusinessType.Clean, Action = "清理缓存名称", Target = "缓存", TargetRouteKey = "cacheName")]
    [RequirePermission("monitor:cache:remove")]
    public async Task<R<bool>> ClearCacheName([FromRoute] string cacheName, CancellationToken ct)
        => R.Ok(await mediator.Send(new ClearCacheNameCommand(cacheName), ct));

    /// <summary>按缓存键清理（DELETE /monitor/cache/clearCacheKey/{cacheKey}）</summary>
    [HttpDelete("clearCacheKey/{cacheKey}")]
    [OperLog("缓存监控", BusinessType.Clean, Action = "清理缓存键", Target = "缓存", TargetRouteKey = "cacheKey")]
    [RequirePermission("monitor:cache:remove")]
    public async Task<R<bool>> ClearCacheKey([FromRoute] string cacheKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new ClearCacheKeyCommand(cacheKey), ct));

    /// <summary>清空当前库（DELETE /monitor/cache/clearCacheAll；高危）</summary>
    [HttpDelete("clearCacheAll")]
    [OperLog("缓存监控", BusinessType.Clean, Action = "清空缓存", Target = "缓存")]
    [RequirePermission("monitor:cache:remove")]
    [RepeatSubmit(IntervalSeconds = 30, Message = "缓存清理过于频繁，请稍后再试")]
    public async Task<R<bool>> ClearCacheAll(CancellationToken ct)
        => R.Ok(await mediator.Send(new ClearCacheAllCommand(), ct));
}
