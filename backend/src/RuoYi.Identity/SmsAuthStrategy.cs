using System.Text.RegularExpressions;

using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Models;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 短信验证码登录策略（对应源 SmsAuthStrategy，grantType=sms）：
/// 按手机号加载用户 → 校验短信验证码（captcha_codes:{phone}，一次性）→ 装配 LoginUser → 签发令牌。
/// 源端 checkLogin 重试锁定计数随密码策略一并引入时统一补齐（当前与 password 策略基线一致）。
/// </summary>
public sealed partial class SmsAuthStrategy(
    IFreeSql fsql,
    ILoginUserBuilder loginUserBuilder,
    LoginTokenIssuer tokenIssuer,
    ICacheStore cache,
    IMediator mediator,
    IClientInfo clientInfo,
    IOptions<AuthOptions> options,
    ILogger<SmsAuthStrategy> logger,
    TimeProvider timeProvider) : IAuthStrategy
{
    public string GrantType => "sms";

    public async Task<LoginVo> LoginAsync(LoginBody body, CancellationToken ct = default)
    {
        var clientId = string.IsNullOrEmpty(body.ClientId) ? options.Value.DefaultClientId : body.ClientId!;
        var phoneNumber = body.PhoneNumber?.Trim();
        var smsCode = body.SmsCode?.Trim();

        try
        {
            var loginVo = await AuthenticateAsync(clientId, phoneNumber, smsCode, ct);
            await TryPublishLoginEventAsync(phoneNumber, clientId, "0", "登录成功");
            return loginVo;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TryPublishLoginEventAsync(phoneNumber, clientId, "1", ex.Message);
            throw;
        }
    }

    private async Task<LoginVo> AuthenticateAsync(string clientId, string? phoneNumber, string? smsCode, CancellationToken ct)
    {
        // 1) 参数校验（源 @NotBlank + 手机号格式）
        if (string.IsNullOrWhiteSpace(phoneNumber) || !MobileRegex().IsMatch(phoneNumber))
        {
            throw new ServiceException("请输入正确的手机号！");
        }
        if (string.IsNullOrWhiteSpace(smsCode))
        {
            throw new CaptchaException("短信验证码不能为空");
        }

        // 2) 按手机号加载用户（全局过滤器已排除 del_flag='1'）
        var user = await fsql.Select<SysUser>()
            .Where(a => a.PhoneNumber == phoneNumber)
            .FirstAsync(ct);
        if (user is null)
        {
            throw new UserException("登录用户不存在");
        }
        if (user.Status == SystemConstants.Disable)
        {
            throw new UserException("对不起，您的账号已停用");
        }

        // 3) 校验短信验证码（一次性：取出即删；失败只抛异常，由 LoginAsync 外层 catch 统一发布一条日志）
        await ValidateSmsCodeAsync(phoneNumber, smsCode, ct);

        // 4) 装配 LoginUser + 签发令牌
        var loginUser = await loginUserBuilder.BuildAsync(user, clientId, options.Value.DefaultDeviceType, ct)
                        ?? throw new UserException("用户信息装配失败");
        await LoginRecordWriter.RecordAsync(fsql, user, clientInfo.Ip, logger, ct);
        return await tokenIssuer.IssueAsync(loginUser, clientId, ct);
    }

    private async Task ValidateSmsCodeAsync(string phoneNumber, string smsCode, CancellationToken ct)
    {
        var key = CacheConstants.CaptchaCodeKey + phoneNumber;
        var expected = await cache.GetAsync<string>(key, ct);
        await cache.RemoveAsync(key, ct);

        if (expected is null)
        {
            throw new CaptchaException("验证码已失效");
        }
        if (!string.Equals(expected, smsCode, StringComparison.Ordinal))
        {
            throw new CaptchaException("验证码错误");
        }
    }

    /// <summary>发布登录日志事件：日志失败不得影响登录结果</summary>
    private async Task TryPublishLoginEventAsync(string? userName, string clientId, string status, string message)
    {
        try
        {
            await mediator.Publish(new LoginInfoEvent(
                userName,
                clientId,
                options.Value.DefaultDeviceType,
                clientInfo.Ip,
                null,
                clientInfo.Browser,
                clientInfo.Os,
                status,
                message,
                timeProvider.GetUtcNow().UtcDateTime), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogWarning1(logger, ex, userName, status);
        }
    }

    [GeneratedRegex(@"^1[3-9]\d{9}$")]
    private static partial Regex MobileRegex();

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录日志写入失败（不影响登录结果）：user={UserName} status={Status}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string userName, string status);

    }
}