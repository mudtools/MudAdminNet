using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Api.Authentication;
using RuoYi.Application.Auth;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Controllers;

/// <summary>
/// 认证控制器（对应源 AuthController：/auth/login、/auth/logout）。
/// 契约：显式返回 R&lt;T&gt;（code/msg/data），与 OpenAPI 文档一致；异常由 GlobalExceptionFilter 转 R 错误体。
/// </summary>
[ApiController]
[Route("auth")]
public sealed class AuthController(IMediator mediator) : ControllerBase
{
    /// <summary>登录（POST /auth/login，body=LoginBody，grantType 路由到 IAuthStrategy）</summary>
    [HttpPost("login")]
    [AllowAnonymous]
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
}

/// <summary>
/// 用户信息控制器（对应源 SysUserController /system/user/getInfo）。
/// </summary>
[ApiController]
[Route("system/user")]
[Authorize]
public sealed class UserInfoController(IMediator mediator) : ControllerBase
{
    /// <summary>当前用户信息 + 角色 + 权限（GET /system/user/getInfo）</summary>
    [HttpGet("getInfo")]
    public async Task<R<UserInfoVo>> GetInfo(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetUserInfoQuery(), ct));
}
