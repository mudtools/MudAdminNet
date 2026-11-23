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
/// 在线用户监控控制器（对应源 SysUserOnlineController，/monitor/online 路由 1:1 复刻）。
/// 会话事实源为 Redis 会话快照（TokenConstants.LOGIN_TOKEN_PREFIX 键空间）。
/// </summary>
[ApiController]
[OperLog("在线用户")]
[Route("monitor/online")]
[Authorize]
public sealed class SysUserOnlineController(IMediator mediator) : ControllerBase
{
    /// <summary>在线用户列表（GET /monitor/online/list；ipaddr/userName 精确过滤）</summary>
    [OperLog("在线用户", BusinessType.Other, Action = "查询在线用户", Target = "在线用户")]
    [HttpGet("list")]
    [RequirePermission("monitor:online:list")]
    public async Task<R<PageResult<SysUserOnlineVo>>> List([FromQuery] string? ipaddr,
        [FromQuery] string? userName, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOnlineUserPageQuery(ipaddr, userName, keyword), ct));

    /// <summary>当前登录用户的在线设备（GET /monitor/online）</summary>
    [OperLog("在线用户", BusinessType.Other, Action = "查询我的在线设备", Target = "在线用户")]
    [HttpGet]
    public async Task<R<PageResult<SysUserOnlineVo>>> GetInfo(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOnlineSelfQuery(), ct));

    /// <summary>强制下线指定会话（DELETE /monitor/online/{tokenId}；会话不存在时幂等成功）</summary>
    [HttpDelete("{tokenId}")]
    [OperLog("在线用户", BusinessType.Force, Action = "强制下线", Target = "会话", TargetRouteKey = "tokenId")]
    [RequirePermission("monitor:online:forceLogout")]
    public async Task<R<object?>> ForceLogout([FromRoute] string tokenId, CancellationToken ct)
    {
        await mediator.Send(new ForceLogoutCommand(tokenId), ct);
        return R.Ok();
    }

    /// <summary>强退当前账号下指定设备（DELETE /monitor/online/myself/{tokenId}）</summary>
    [HttpDelete("myself/{tokenId}")]
    [OperLog("在线用户", BusinessType.Force, Action = "退出设备", Target = "会话", TargetRouteKey = "tokenId")]
    public async Task<R<object?>> RemoveSelf([FromRoute] string tokenId, CancellationToken ct)
    {
        await mediator.Send(new RemoveSelfOnlineCommand(tokenId), ct);
        return R.Ok();
    }
}
