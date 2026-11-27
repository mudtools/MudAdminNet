using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.Auth;

/// <summary>用户注册命令（对应源 POST /auth/register；@ApiEncrypt 加密体）</summary>
public sealed record RegisterCommand(RegisterBody Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 注册 Handler（对应源 SysRegisterService.register）：
/// 1) 校验用户名/密码长度 + 用户类型；
/// 2) 验证码开关开启时校验图片验证码（一次性，取出即删）；
/// 3) 用户名唯一校验 → BCrypt 哈希 → 创建用户；
/// 4) 发布注册登录日志（REGISTER）。失败同样记录登录日志（源端语义）。
/// </summary>
public sealed partial class RegisterCommandHandler(
    ISysUserRepository userRepository,
    ISysConfigRepository configRepository,
    IPasswordVerifier passwordVerifier,
    ICacheStore cache,
    IMediator mediator,
    IClientInfo clientInfo,
    IClientPolicyReader policies,
    IOptions<AuthOptions> options,
    ILogger<RegisterCommandHandler> logger,
    TimeProvider timeProvider)
    : ICommandHandler<RegisterCommand, object?>
{
    /// <summary>用户注册开关（源端 sys.account.registerUser）</summary>
    public const string RegisterUserConfigKey = "sys.account.registerUser";

    public async ValueTask<object?> Handle(RegisterCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var clientId = clientInfo.ClientId ?? string.Empty;
        var policy = ClientPolicyValidator.RequireEnabled(
            await policies.GetAsync(clientId, cancellationToken), clientId);
        ClientPolicyValidator.ValidateRequest(policy, clientInfo.Ip, clientInfo.RequestPath);

        var username = body.Username?.Trim();
        var password = body.Password;

        if (string.IsNullOrWhiteSpace(username))
        {
            throw new ServiceException("用户名不能为空");
        }
        if (username.Length is < SysUser.MinUserNameLength or > SysUser.MaxUserNameLength)
        {
            throw new ServiceException($"账号长度必须在 {SysUser.MinUserNameLength} 到 {SysUser.MaxUserNameLength} 个字符之间");
        }
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 5 or > 30)
        {
            throw new ServiceException("密码长度必须在 5 到 30 个字符之间");
        }

        // 用户类型（源 UserType.getUserType：仅 sys_user / app_user）
        var userType = ResolveUserType(body.UserType);

        try
        {
            // 注册开关（源端 sys.account.registerUser，管理端"系统参数"可配；缺省视为开启以兼容未初始化场景）
            var registerSwitch = await configRepository.GetByKeyAsync(RegisterUserConfigKey, cancellationToken);
            if (registerSwitch is not null
                && string.Equals(registerSwitch.ConfigValue, "false", StringComparison.OrdinalIgnoreCase))
            {
                throw new ServiceException("当前系统未开放注册，请联系管理员");
            }

            // 验证码开关（唯一来源 AuthOptions.CaptchaEnabled）
            if (options.Value.CaptchaEnabled)
            {
                await ValidateCaptchaAsync(body.Code, body.Uuid, cancellationToken);
            }

            var exists = await userRepository.ExistsByUserNameAsync(username, ct: cancellationToken);
            if (exists)
            {
                throw new ServiceException("用户注册失败：该用户名已存在");
            }

            var user = SysUser.Create(
                userName: username,
                nickName: username,
                deptId: null,
                userType: userType,
                email: null,
                phoneNumber: null,
                gender: null,
                avatar: null,
                passwordHash: passwordVerifier.Hash(password!),
                status: SystemConstants.Normal,
                remark: null);

            await userRepository.AddAsync(user, cancellationToken);

            await TryPublishLoginEventAsync(username, "3", "注册成功");
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TryPublishLoginEventAsync(username, "1", ex.Message);
            throw;
        }
    }

    /// <summary>解析用户类型（源 UserType.getUserType：包含匹配，未匹配抛错）</summary>
    private static string ResolveUserType(string? userType)
    {
        if (userType is not null && userType.Contains(UserTypeConstants.SysUser, StringComparison.Ordinal))
        {
            return UserTypeConstants.SysUser;
        }
        if (userType is not null && userType.Contains(UserTypeConstants.AppUser, StringComparison.Ordinal))
        {
            return UserTypeConstants.AppUser;
        }
        throw new ServiceException($"'UserType' not found By {userType}");
    }

    /// <summary>校验图片验证码（源 validateCaptcha：取出即删；失败只抛异常，由外层 catch 统一发布一条日志）</summary>
    private async Task ValidateCaptchaAsync(string? code, string? uuid, CancellationToken ct)
    {
        var key = CacheConstants.CaptchaCodeKey + (string.IsNullOrWhiteSpace(uuid) ? string.Empty : uuid);
        var expected = await cache.GetAsync<string>(key, ct);
        await cache.RemoveAsync(key, ct);

        if (expected is null)
        {
            throw new CaptchaException("验证码已失效");
        }
        if (!string.Equals(expected, code, StringComparison.OrdinalIgnoreCase))
        {
            throw new CaptchaException("验证码错误");
        }
    }

    /// <summary>发布登录日志事件（失败不影响主流程）</summary>
    private async Task TryPublishLoginEventAsync(string username, string status, string message)
    {
        try
        {
            await mediator.Publish(new LoginInfoEvent(
                username,
                options.Value.DefaultClientId,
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
            Log.LogWarning1(logger, ex, username, status);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "注册日志写入失败（不影响注册结果）：user={UserName} status={Status}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string userName, string status);

    }
}

/// <summary>用户类型常量（源 UserType 枚举）</summary>
public static class UserTypeConstants
{
    /// <summary>后台系统用户</summary>
    public const string SysUser = "sys_user";

    /// <summary>移动客户端用户</summary>
    public const string AppUser = "app_user";
}