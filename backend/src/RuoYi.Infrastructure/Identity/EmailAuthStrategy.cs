using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Events;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 邮箱验证码登录策略（对应源 EmailAuthStrategy，grantType=email）：
/// 按邮箱加载用户 → 校验邮箱验证码（captcha_codes:{email}，一次性）→ 装配 LoginUser → 签发令牌。
/// </summary>
public sealed partial class EmailAuthStrategy(
    IFreeSql fsql,
    ILoginUserBuilder loginUserBuilder,
    LoginTokenIssuer tokenIssuer,
    ICacheStore cache,
    IMediator mediator,
    IClientInfo clientInfo,
    IOptions<AuthOptions> options,
    ILogger<EmailAuthStrategy> logger,
    TimeProvider timeProvider) : IAuthStrategy
{
    public string GrantType => "email";

    public async Task<LoginVo> LoginAsync(LoginBody body, CancellationToken ct = default)
    {
        var clientId = string.IsNullOrEmpty(body.ClientId) ? options.Value.DefaultClientId : body.ClientId!;
        var email = body.Email?.Trim();
        var emailCode = body.EmailCode?.Trim();

        try
        {
            var loginVo = await AuthenticateAsync(clientId, email, emailCode, ct);
            await TryPublishLoginEventAsync(email, clientId, "0", "登录成功");
            return loginVo;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TryPublishLoginEventAsync(email, clientId, "1", ex.Message);
            throw;
        }
    }

    private async Task<LoginVo> AuthenticateAsync(string clientId, string? email, string? emailCode, CancellationToken ct)
    {
        // 1) 参数校验（源 @NotBlank + 邮箱格式）
        if (string.IsNullOrWhiteSpace(email) || !EmailRegex().IsMatch(email))
        {
            throw new ServiceException("请输入正确的邮箱地址！");
        }
        if (string.IsNullOrWhiteSpace(emailCode))
        {
            throw new CaptchaException("邮箱验证码不能为空");
        }

        // 2) 按邮箱加载用户（全局过滤器已排除 del_flag='1'）
        var user = await fsql.Select<SysUser>()
            .Where(a => a.Email == email)
            .FirstAsync(ct);
        if (user is null)
        {
            throw new UserException("登录用户不存在");
        }
        if (user.Status == SystemConstants.Disable)
        {
            throw new UserException("对不起，您的账号已停用");
        }

        // 3) 校验邮箱验证码（一次性：取出即删；失败只抛异常，由 LoginAsync 外层 catch 统一发布一条日志）
        await ValidateEmailCodeAsync(email, emailCode, ct);

        // 4) 装配 LoginUser + 签发令牌
        var loginUser = await loginUserBuilder.BuildAsync(user, clientId, options.Value.DefaultDeviceType, ct)
                        ?? throw new UserException("用户信息装配失败");
        await LoginRecordWriter.RecordAsync(fsql, user, clientInfo.Ip, logger, ct);
        return await tokenIssuer.IssueAsync(loginUser, clientId, ct);
    }

    private async Task ValidateEmailCodeAsync(string email, string emailCode, CancellationToken ct)
    {
        var key = CacheConstants.CaptchaCodeKey + email;
        var expected = await cache.GetAsync<string>(key, ct);
        await cache.RemoveAsync(key, ct);

        if (expected is null)
        {
            throw new CaptchaException("验证码已失效");
        }
        if (!string.Equals(expected, emailCode, StringComparison.Ordinal))
        {
            throw new CaptchaException("验证码错误");
        }
    }

    /// <summary>发布登录日志事件：日志失败不得影响登录结果</summary>
    private async Task TryPublishLoginEventAsync(string? email, string clientId, string status, string message)
    {
        try
        {
            await mediator.Publish(new LoginInfoEvent(
                email,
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
            Log.LogWarning1(logger, ex, email, status);
        }
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录日志写入失败（不影响登录结果）：user={Email} status={Status}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string email, string status);

    }
}