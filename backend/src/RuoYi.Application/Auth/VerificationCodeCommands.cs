using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.RateLimiting;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Application.Auth;

/// <summary>发送短信验证码（对应源 GET /resource/sms/code；匿名 + 60 秒 1 次限流）</summary>
public sealed record SendSmsCodeCommand(string? PhoneNumber) : ICommand<object?>;

/// <summary>发送邮箱验证码（对应源 GET /resource/email/code；匿名 + 60 秒 1 次限流）</summary>
public sealed record SendEmailCodeCommand(string? Email) : ICommand<object?>;

/// <summary>
/// 验证码发送公共逻辑（源 CaptchaController.smsCode/emailCode）：
/// 60 秒 1 次限流 → 校验格式 → 生成 4 位数字 → 发送 → 写入 captcha_codes:{account}（默认 2 分钟）。
/// 注意：验证码缓存仅在发送成功后写入（与源端一致），发送失败不占用用户重试额度。
/// </summary>
internal static partial class VerificationCodeRules
{
    /// <summary>验证码有效期（分钟，源 Constants.CAPTCHA_EXPIRATION）</summary>
    public const int ExpirationMinutes = 2;

    /// <summary>同一账号发送间隔（秒，源 @RateLimiter time=60）</summary>
    public const int RateLimitSeconds = 60;

    /// <summary>同一账号窗口内允许次数（源 count=1）</summary>
    public const int RateLimitCount = 1;

    /// <summary>生成 4 位随机数字验证码（源 RandomUtil.randomNumbers(4)）</summary>
    public static string NewCode() => RandomNumberGenerator.GetInt32(1000, 10000).ToString(CultureInfo.CurrentCulture);

    /// <summary>手机号格式（源 RegexValidator.isMobile）</summary>
    public static bool IsMobile(string? value) => !string.IsNullOrWhiteSpace(value) && MobileRegex().IsMatch(value);

    /// <summary>邮箱格式（源 RegexValidator.isEmail）</summary>
    public static bool IsEmail(string? value) => !string.IsNullOrWhiteSpace(value) && EmailRegex().IsMatch(value);

    [GeneratedRegex(@"^1[3-9]\d{9}$")]
    private static partial Regex MobileRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();
}

/// <summary>短信验证码 Handler</summary>
public sealed class SendSmsCodeCommandHandler(
    ISmsSender smsSender,
    IRateLimiter rateLimiter,
    ICacheStore cache) : ICommandHandler<SendSmsCodeCommand, object?>
{
    public async ValueTask<object?> Handle(SendSmsCodeCommand command, CancellationToken cancellationToken)
    {
        var phoneNumber = command.PhoneNumber?.Trim();
        if (!VerificationCodeRules.IsMobile(phoneNumber))
        {
            throw new ServiceException("请输入正确的手机号！");
        }

        var allowed = await rateLimiter.TryAcquireAsync(
            CacheConstants.RateLimitKey + "sms:" + phoneNumber,
            TimeSpan.FromSeconds(VerificationCodeRules.RateLimitSeconds),
            VerificationCodeRules.RateLimitCount, cancellationToken);
        if (!allowed)
        {
            throw new ServiceException("访问过于频繁，请稍候再试");
        }

        var code = VerificationCodeRules.NewCode();
        // 模板 id 由部署方按厂商配置；源码同样留空由业务方决定
        await smsSender.SendCodeAsync(phoneNumber!, string.Empty, code, cancellationToken);

        await cache.SetAsync(CacheConstants.CaptchaCodeKey + phoneNumber, code,
            TimeSpan.FromMinutes(VerificationCodeRules.ExpirationMinutes), cancellationToken);
        return null;
    }
}

/// <summary>邮箱验证码 Handler</summary>
public sealed class SendEmailCodeCommandHandler(
    IEmailSender emailSender,
    IRateLimiter rateLimiter,
    ICacheStore cache) : ICommandHandler<SendEmailCodeCommand, object?>
{
    public async ValueTask<object?> Handle(SendEmailCodeCommand command, CancellationToken cancellationToken)
    {
        if (!emailSender.Enabled)
        {
            throw new ServiceException("当前系统没有开启邮箱功能！");
        }

        var email = command.Email?.Trim();
        if (!VerificationCodeRules.IsEmail(email))
        {
            throw new ServiceException("请输入正确的邮箱地址！");
        }

        var allowed = await rateLimiter.TryAcquireAsync(
            CacheConstants.RateLimitKey + "email:" + email,
            TimeSpan.FromSeconds(VerificationCodeRules.RateLimitSeconds),
            VerificationCodeRules.RateLimitCount, cancellationToken);
        if (!allowed)
        {
            throw new ServiceException("访问过于频繁，请稍候再试");
        }

        var code = VerificationCodeRules.NewCode();
        await emailSender.SendAsync(email!, "登录验证码",
            $"您本次验证码为：{code}，有效性为{VerificationCodeRules.ExpirationMinutes}分钟，请尽快填写。", cancellationToken);

        await cache.SetAsync(CacheConstants.CaptchaCodeKey + email, code,
            TimeSpan.FromMinutes(VerificationCodeRules.ExpirationMinutes), cancellationToken);
        return null;
    }
}
