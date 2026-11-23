using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Application.Auth;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Controllers;

/// <summary>
/// 验证码发送控制器（对应源 CaptchaController 的 /resource/sms|email/code）：
/// 匿名可访问（登录页需要），限流与验证码缓存逻辑在 Application 层。
/// </summary>
[ApiController]
[Route("resource")]
[AllowAnonymous]
public sealed class ResourceCodeController(IMediator mediator) : ControllerBase
{
    /// <summary>发送短信验证码（GET /resource/sms/code?phoneNumber=）</summary>
    [HttpGet("sms/code")]
    public async Task<R<object?>> SmsCode([FromQuery] string? phoneNumber, CancellationToken ct)
    {
        await mediator.Send(new SendSmsCodeCommand(phoneNumber), ct);
        return R.Ok();
    }

    /// <summary>发送邮箱验证码（GET /resource/email/code?email=）</summary>
    [HttpGet("email/code")]
    public async Task<R<object?>> EmailCode([FromQuery] string? email, CancellationToken ct)
    {
        await mediator.Send(new SendEmailCodeCommand(email), ct);
        return R.Ok();
    }
}
