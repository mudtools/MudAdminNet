using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using RuoYi.Api.Captcha;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Api.Controllers;

/// <summary>
/// 验证码控制器（对应源 CaptchaController 的 GET /auth/code）：
/// 匿名可访问（登录页需要）；生成 math/char 两类验证码 → 渲染 PNG → Base64 返回，
/// 答案缓存 captcha_codes:{uuid}（2 分钟，源 Constants.CAPTCHA_EXPIRATION）。
/// 60 秒内同一 IP 最多 10 次（源 @RateLimiter(time=60, count=10, limitType=IP)）。
/// </summary>
[ApiController]
[Route("auth")]
[AllowAnonymous]
public sealed class CaptchaController(
    ICacheStore cache,
    IRateLimiter rateLimiter,
    IClientInfo clientInfo,
    IOptions<CaptchaOptions> captchaOptions)
    : ControllerBase
{
    /// <summary>验证码有效期（分钟，源 Constants.CAPTCHA_EXPIRATION）</summary>
    private const int ExpirationMinutes = 2;

    /// <summary>窗口内最大次数（源 count=10）</summary>
    private const int RateLimitCount = 10;

    /// <summary>窗口长度（秒，源 time=60）</summary>
    private static readonly TimeSpan RateLimitWindow = TimeSpan.FromSeconds(60);

    /// <summary>获取图片验证码（GET /auth/code）</summary>
    [HttpGet("code")]
    public async Task<R<CaptchaVo>> GetCode(CancellationToken ct)
    {
        var options = captchaOptions.Value;
        if (!options.Enable)
        {
            return R.Ok(CaptchaVo.Disabled());
        }

        // 限流（源 @RateLimiter：窗口外不计数；窗口内超限则请求被拦截）
        var allowed = await rateLimiter.TryAcquireAsync(
            CacheConstants.RATE_LIMIT_KEY + "captcha:" + clientInfo.Ip,
            RateLimitWindow, RateLimitCount, ct);
        if (!allowed)
        {
            throw new ServiceException("访问过于频繁，请稍候再试");
        }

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