using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Authentication;
using MudAdmin.Application.Auth;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers;

/// <summary>
/// 认证控制器（对应源 AuthController：/auth/login、/auth/logout）。
/// 契约：显式返回 R&lt;T&gt;（code/msg/data），与 OpenAPI 文档一致；异常由 GlobalExceptionFilter 转 R 错误体。
/// </summary>
[ApiController]
[Route("auth")]
[ClientAccess("admin,biz", "pc,app")]
public sealed class AuthController(IMediator mediator) : ControllerBase
{
    /// <summary>登录（POST /auth/login，body=LoginBody，grantType 路由到 IAuthStrategy；源 @ApiEncrypt 加密请求体）</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [RateLimit(5, 60, Partition = RateLimitPartition.Ip)]
    [ApiEncrypt]
    public async Task<R<LoginVo>> Login([FromBody] LoginBody body, CancellationToken ct)
    {
        body.ClientId = FirstNonEmpty(body.ClientId, Request.Headers[TokenConstants.ClientId]);
        body.ClientVersion = FirstNonEmpty(body.ClientVersion, Request.Headers["X-Client-Version"]);
        body.DeviceId = FirstNonEmpty(body.DeviceId, Request.Headers["X-Device-Id"]);
        return R.Ok(await mediator.Send(new LoginCommand(body), ct));
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    /// <summary>登出（POST /auth/logout；token 从 Header/Query/Cookie 提取）</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    [RateLimit(30, 60, Partition = RateLimitPartition.Ip)]
    public async Task<R<object?>> Logout(CancellationToken ct)
    {
        var token = AuthenticationExtensions.ExtractToken(Request);
        await mediator.Send(new LogoutCommand(token), ct);
        return R.Ok();
    }

    /// <summary>刷新令牌（POST /auth/refresh；refresh 单次使用，轮换 access + refresh）</summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [RateLimit(10, 60, Partition = RateLimitPartition.Ip)]
    public async Task<R<LoginVo>> Refresh([FromBody] RefreshTokenBody body, CancellationToken ct)
    {
        var version = FirstNonEmpty(body.ClientVersion, Request.Headers["X-Client-Version"]);
        return R.Ok(await mediator.Send(new RefreshTokenCommand(body.RefreshToken, version), ct));
    }

    /// <summary>入口公开配置（POST /auth/entry/config；匿名，不返回 secret）</summary>
    [HttpPost("entry/config")]
    [AllowAnonymous]
    [RateLimit(60, 60, Partition = RateLimitPartition.Ip)]
    public async Task<R<MudAdmin.Api.Contracts.Dtos.Auth.EntryConfigVo>> EntryConfig(
        [FromBody] MudAdmin.Api.Contracts.Dtos.Auth.EntryConfigBody body, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetEntryConfigQuery(body.ClientId), ct));

    /// <summary>签发入口票据（POST /auth/entry/ticket；登录，60 秒一次性）</summary>
    [HttpPost("entry/ticket")]
    [OperLog("入口切换", BusinessType.Other, Action = "签发入口票据", Target = "业务入口",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    [Authorize]
    public async Task<R<MudAdmin.Api.Contracts.Dtos.Auth.EntryTicketVo>> EntryTicket(
        [FromBody] MudAdmin.Api.Contracts.Dtos.Auth.EntryTicketBody body, CancellationToken ct)
        => R.Ok(await mediator.Send(new IssueEntryTicketCommand(body), ct));

    /// <summary>兑换入口票据（POST /auth/entry/exchange；匿名，GETDEL 原子消费）</summary>
    [HttpPost("entry/exchange")]
    [OperLog("入口切换", BusinessType.Other, Action = "兑换入口票据", Target = "业务入口",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    [AllowAnonymous]
    [RateLimit(10, 60, Partition = RateLimitPartition.Ip)]
    public async Task<R<LoginVo>> EntryExchange(
        [FromBody] MudAdmin.Api.Contracts.Dtos.Auth.EntryExchangeBody body, CancellationToken ct)
        => R.Ok(await mediator.Send(new ExchangeEntryTicketCommand(body), ct));

    /// <summary>用户注册（POST /auth/register；源 @ApiEncrypt 加密请求体）</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [RateLimit(5, 300, Partition = RateLimitPartition.Ip)]
    [ApiEncrypt]
    public async Task<R<object?>> Register([FromBody] RegisterBody body, CancellationToken ct)
    {
        await mediator.Send(new RegisterCommand(body), ct);
        return R.Ok();
    }

    /// <summary>获取第三方绑定跳转地址（GET /auth/binding/{source}；匿名，源 AuthController.authBinding）</summary>
    [OperLog("账号授权", BusinessType.Query, Action = "查询绑定跳转地址", Target = "第三方账号", TargetRouteKey = "source")]
    [HttpGet("binding/{source}")]
    [AllowAnonymous]
    [RateLimit(20, 60, Partition = RateLimitPartition.Ip)]
    public async Task<R<string>> Binding(string source, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSocialBindingUrlQuery(source), ct));

    /// <summary>社交账号绑定回调（POST /auth/social/callback；需登录，源 socialCallback → socialRegister）</summary>
    [HttpPost("social/callback")]
    [Authorize]
    public async Task<R<object?>> SocialCallback([FromBody] LoginBody body, CancellationToken ct)
    {
        await mediator.Send(new SocialCallbackCommand(body), ct);
        return R.Ok();
    }

    /// <summary>取消社交账号授权（DELETE /auth/unlock/{socialId}；需登录，源 unlockSocial）</summary>
    [HttpDelete("unlock/{socialId:long}")]
    [OperLog("账号授权", BusinessType.Force, Action = "取消社交授权", Target = "社交账号", TargetRouteKey = "socialId")]
    [Authorize]
    public async Task<R<object?>> Unlock(long socialId, CancellationToken ct)
    {
        await mediator.Send(new SocialUnbindCommand(socialId), ct);
        return R.Ok();
    }
}

// 说明：/system/user/getInfo 已随用户模块迁至 SysUserController（返回完整 SysUserVo，与源契约一致）。
