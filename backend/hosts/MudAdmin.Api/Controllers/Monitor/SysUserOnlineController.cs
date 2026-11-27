using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Filters;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System;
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
    [ClientAccess("admin,biz", "pc,app")]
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

    /// <summary>登记当前设备的原生推送令牌；不返回或审计令牌。</summary>
    [HttpPut("myself/push-token")]
    [ClientAccess("biz", "app")]
    [OperLog("在线用户", BusinessType.Update, Action = "登记设备推送令牌", Target = "当前设备",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<object?>> RegisterPushToken([FromBody] DevicePushRegistrationBo body, CancellationToken ct)
    {
        await mediator.Send(new RegisterDevicePushTokenCommand(body), ct);
        return R.Ok();
    }

    /// <summary>注销当前设备的原生推送令牌；旧令牌不能误删新登记。</summary>
    [HttpDelete("myself/push-token")]
    [ClientAccess("biz", "app")]
    [OperLog("在线用户", BusinessType.Delete, Action = "注销设备推送令牌", Target = "当前设备",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<object?>> RemovePushToken([FromBody] DevicePushRegistrationBo body, CancellationToken ct)
    {
        await mediator.Send(new RemoveDevicePushTokenCommand(body), ct);
        return R.Ok();
    }

    /// <summary>强退当前账号下指定设备（DELETE /monitor/online/myself/{tokenId}）</summary>
    [HttpDelete("myself/{tokenId}")]
    [ClientAccess("admin,biz", "pc,app")]
    [OperLog("在线用户", BusinessType.Force, Action = "退出设备", Target = "会话", TargetRouteKey = "tokenId")]
    public async Task<R<object?>> RemoveSelf([FromRoute] string tokenId, CancellationToken ct)
    {
        await mediator.Send(new RemoveSelfOnlineCommand(tokenId), ct);
        return R.Ok();
    }
}
