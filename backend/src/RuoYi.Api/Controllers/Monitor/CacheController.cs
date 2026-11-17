using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos.Monitor;
using RuoYi.Api.Filters;
using RuoYi.Application.Monitor;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Controllers.Monitor;

/// <summary>
/// 缓存监控控制器（对应源 CacheController，/monitor/cache）。
/// 数据来源：ICacheAdmin（INFO / DBSIZE / commandstats），不暴露 Redis 客户端类型。
/// </summary>
[ApiController]
[Route("monitor/cache")]
[Authorize]
public sealed class CacheController(IMediator mediator) : ControllerBase
{
    /// <summary>Redis 监控信息（GET /monitor/cache）</summary>
    [HttpGet]
    [RequirePermission("monitor:cache:list")]
    public async Task<R<CacheListInfoVo>> GetInfo(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetCacheMonitorQuery(), ct));
}
