using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Authentication;
using MudAdmin.Application.Auth;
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
public sealed class AuthController(IMediator mediator) : ControllerBase
{
    /// <summary>登录（POST /auth/login，body=LoginBody，grantType 路由到 IAuthStrategy；源 @ApiEncrypt 加密请求体）</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ApiEncrypt]
    public async Task<R<LoginVo>> Login([FromBody] LoginBody body, CancellationToken ct)
        => R.Ok(await mediator.Send(new LoginCommand(body), ct));

    /// <summary>登出（POST /auth/logout；token 从 Header/Query/Cookie 提取）</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<R<object?>> Logout(CancellationToken ct)
    {
        var token = AuthenticationExtensions.ExtractToken(Request);
        await mediator.Send(new LogoutCommand(token), ct);
        return R.Ok();
    }

    /// <summary>刷新令牌（POST /auth/refresh；refresh 单次使用，轮换 access + refresh）</summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<R<LoginVo>> Refresh([FromBody] RefreshTokenBody body, CancellationToken ct)
        => R.Ok(await mediator.Send(new RefreshTokenCommand(body.RefreshToken), ct));

    /// <summary>用户注册（POST /auth/register；源 @ApiEncrypt 加密请求体）</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [ApiEncrypt]
    public async Task<R<object?>> Register([FromBody] RegisterBody body, CancellationToken ct)
    {
        await mediator.Send(new RegisterCommand(body), ct);
        return R.Ok();
    }

    /// <summary>获取第三方绑定跳转地址（GET /auth/binding/{source}；匿名，源 AuthController.authBinding）</summary>
    [OperLog("账号授权", BusinessType.Other, Action = "查询绑定跳转地址", Target = "第三方账号", TargetRouteKey = "source")]
    [HttpGet("binding/{source}")]
    [AllowAnonymous]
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
