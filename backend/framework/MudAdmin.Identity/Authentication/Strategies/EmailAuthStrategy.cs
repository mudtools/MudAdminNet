using MudAdmin.SharedKernel.Utils;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Identity;

/// <summary>
/// 邮箱验证码登录策略（grantType=email）
/// 按邮箱加载用户 → 校验邮箱验证码（captcha_codes:{email}，一次性）→ 装配 LoginUser → 签发令牌。
/// </summary>
public sealed partial class EmailAuthStrategy(
    ILoginUserStore loginUsers,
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
            var (loginVo, userName) = await AuthenticateAsync(body, clientId, email, emailCode, ct);
            // 成功日志用户名取装配结果（邮箱只是登录标识，不是账号）
            await TryPublishLoginEventAsync(userName, clientId, body.DeviceType, "0", "登录成功");
            return loginVo;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 失败时账号尚不可知：保留提交标识作为定位线索
            await TryPublishLoginEventAsync(email, clientId, body.DeviceType, "1", ex.Message);
            throw;
        }
    }

    private async Task<(LoginVo Vo, string? UserName)> AuthenticateAsync(LoginBody body, string clientId, string? email, string? emailCode, CancellationToken ct)
    {
        // 1) 参数校验（源 @NotBlank + 邮箱格式）
        if (string.IsNullOrWhiteSpace(email) || !ValidationPatterns.Email().IsMatch(email))
        {
            throw new ServiceException("请输入正确的邮箱地址！");
        }
        if (string.IsNullOrWhiteSpace(emailCode))
        {
            throw new CaptchaException("邮箱验证码不能为空");
        }

        // 2) 按邮箱加载用户（全局过滤器已排除 del_flag='1'）
        var user = await loginUsers.FindByEmailAsync(email, ct);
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
        var loginUser = await loginUserBuilder.BuildAsync(user, clientId, body.DeviceType ?? options.Value.DefaultDeviceType, ct)
                        ?? throw new UserException("用户信息装配失败");
        await LoginRecordWriter.RecordAsync(loginUsers, user, clientInfo.Ip, logger, ct);
        return (await tokenIssuer.IssueAsync(loginUser, clientId, body.DeviceId, body.ClientVersion, ct), loginUser.Username);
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
    private Task TryPublishLoginEventAsync(string? email, string clientId, string? deviceType, string status, string message)
        => LoginEventPublisher.TryPublishAsync(mediator, clientInfo, deviceType ?? options.Value.DefaultDeviceType, timeProvider, logger,
            email, clientId, status, message);

}