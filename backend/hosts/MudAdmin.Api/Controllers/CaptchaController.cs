using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Captcha;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dtos;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Controllers;

/// <summary>
/// 验证码控制器（对应源 CaptchaController 的 GET /auth/code）：
/// 匿名可访问（登录页需要）；生成 math/char 两类验证码 → 渲染 PNG → Base64 返回，
/// 答案缓存 captcha_codes:{uuid}（2 分钟，源 Constants.CAPTCHA_EXPIRATION）。
/// 60 秒内同一 IP 最多 10 次（源 @RateLimiter(time=60, count=10, limitType=IP)），
/// 由 RateLimitMiddleware 统一拦截（不再在用例内手工计数，避免双重限流）。
/// </summary>
[ApiController]
[Route("auth")]
[AllowAnonymous]
public sealed class CaptchaController(
    ICacheStore cache,
    IOptions<AuthOptions> authOptions,
    IOptions<CaptchaOptions> captchaOptions)
    : ControllerBase
{
    /// <summary>验证码有效期（分钟，源 Constants.CAPTCHA_EXPIRATION）</summary>
    private const int ExpirationMinutes = 2;

    /// <summary>获取图片验证码（GET /auth/code）</summary>
    [HttpGet("code")]
    [RateLimit(Count = 10, Seconds = 60, Partition = RateLimitPartition.Ip)]
    public async Task<R<CaptchaVo>> GetCode(CancellationToken ct)
    {
        // 唯一开关：Auth:CaptchaEnabled（与登录/注册校验共用同一事实来源）
        if (!authOptions.Value.CaptchaEnabled)
        {
            return R.Ok(CaptchaVo.Disabled());
        }

        var options = captchaOptions.Value;

        // 生成验证码 + 渲染（源 getCodeImpl）
        CaptchaCodeGenerator.Generate(options, out var display, out var answer);
        var uuid = Guid.NewGuid().ToString("N"); // 源 IdUtil.simpleUUID（32 位无连字符）
        var png = CaptchaImageGenerator.RenderPng(display);

        await cache.SetAsync(
            CacheConstants.CaptchaCodeKey + uuid,
            answer,
            TimeSpan.FromMinutes(ExpirationMinutes), ct);

        return R.Ok(CaptchaVo.Of(uuid, Convert.ToBase64String(png)));
    }
}