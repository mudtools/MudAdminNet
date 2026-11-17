using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Models;
using RuoYi.Application.Auth;
using RuoYi.Infrastructure.Identity;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Controllers;

/// <summary>
/// 认证控制器（对应源 AuthController：/auth/login、/auth/logout）。
/// 契约：统一 R&lt;T&gt; 包装由 ResultWrapperFilter 完成，此处直接返回业务对象。
/// </summary>
[ApiController]
[Route("auth")]
public sealed class AuthController(IMediator mediator) : ControllerBase
{
    /// <summary>登录（POST /auth/login，body=LoginBody，grantType 路由到 IAuthStrategy）</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<LoginVo> Login([FromBody] LoginBody body, CancellationToken ct)
        => await mediator.Send(new LoginCommand(body), ct);

    /// <summary>登出（POST /auth/logout；token 从 Header/Query/Cookie 提取）</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task Logout(CancellationToken ct)
    {
        var token = AuthenticationExtensions.ExtractToken(Request);
        await mediator.Send(new LogoutCommand(token), ct);
    }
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
    public async Task<UserInfoVo> GetInfo(CancellationToken ct)
        => await mediator.Send(new GetUserInfoQuery(), ct);
}
