using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Identity;

/// <summary>
/// 短信验证码登录策略（grantType=sms）
/// 按手机号加载用户 → 校验短信验证码（captcha_codes:{phone}，一次性）→ 装配 LoginUser → 签发令牌。
/// 源端 checkLogin 重试锁定计数随密码策略一并引入时统一补齐（当前与 password 策略基线一致）。
/// </summary>
public sealed partial class SmsAuthStrategy(
    ILoginUserStore loginUsers,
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
            var (loginVo, userName) = await AuthenticateAsync(body, clientId, phoneNumber, smsCode, ct);
            // 成功日志用户名取装配结果（手机号只是登录标识，不是账号）
            await TryPublishLoginEventAsync(userName, clientId, body.DeviceType, "0", "登录成功");
            return loginVo;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 失败时账号尚不可知：保留提交标识作为定位线索
            await TryPublishLoginEventAsync(phoneNumber, clientId, body.DeviceType, "1", ex.Message);
            throw;
        }
    }

    private async Task<(LoginVo Vo, string? UserName)> AuthenticateAsync(LoginBody body, string clientId, string? phoneNumber, string? smsCode, CancellationToken ct)
    {
        // 1) 参数校验（源 @NotBlank + 手机号格式）
        if (string.IsNullOrWhiteSpace(phoneNumber) || !ValidationPatterns.Mobile().IsMatch(phoneNumber))
        {
            throw new ServiceException("请输入正确的手机号！");
        }
        if (string.IsNullOrWhiteSpace(smsCode))
        {
            throw new CaptchaException("短信验证码不能为空");
        }

        // 2) 按手机号加载用户（全局过滤器已排除 del_flag='1'）
        var user = await loginUsers.FindByPhoneNumberAsync(phoneNumber, ct);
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
        var loginUser = await loginUserBuilder.BuildAsync(user, clientId, body.DeviceType ?? options.Value.DefaultDeviceType, ct)
                        ?? throw new UserException("用户信息装配失败");
        await LoginRecordWriter.RecordAsync(loginUsers, user, clientInfo.Ip, logger, ct);
        return (await tokenIssuer.IssueAsync(loginUser, clientId, body.DeviceId, body.ClientVersion, ct), loginUser.Username);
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
    private Task TryPublishLoginEventAsync(string? userName, string clientId, string? deviceType, string status, string message)
        => LoginEventPublisher.TryPublishAsync(mediator, clientInfo, deviceType ?? options.Value.DefaultDeviceType, timeProvider, logger,
            userName, clientId, status, message);

}