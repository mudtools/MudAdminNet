using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>登记当前登录设备的原生推送令牌。</summary>
public sealed record RegisterDevicePushTokenCommand(DevicePushRegistrationBo Body) : ICommand<object?>;

/// <summary>注销当前登录设备的推送令牌；旧令牌不能误删后来登记的新令牌。</summary>
public sealed record RemoveDevicePushTokenCommand(DevicePushRegistrationBo Body) : ICommand<object?>;

public sealed class DevicePushTokenCommandHandler(
    IUserDeviceStore devices,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<RegisterDevicePushTokenCommand, object?>,
    ICommandHandler<RemoveDevicePushTokenCommand, object?>
{
    public ValueTask<object?> Handle(RegisterDevicePushTokenCommand command, CancellationToken cancellationToken)
        => HandleCoreAsync(command.Body, true, cancellationToken);

    public ValueTask<object?> Handle(RemoveDevicePushTokenCommand command, CancellationToken cancellationToken)
        => HandleCoreAsync(command.Body, false, cancellationToken);

    private async ValueTask<object?> HandleCoreAsync(DevicePushRegistrationBo body, bool register,
        CancellationToken ct)
    {
        var user = currentUser.LoginUser
                   ?? throw new NotLoginException();
        if (user.UserId is not { } userId
            || !string.Equals(user.DeviceType, "app", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(user.DeviceId)
            || !string.Equals(user.DeviceId, body.DeviceId?.Trim(), StringComparison.Ordinal))
        {
            throw new DomainException("设备标识与当前登录会话不匹配");
        }

        var platform = body.Platform?.Trim().ToLowerInvariant() ?? string.Empty;
        var token = body.PushToken ?? string.Empty;
        if (register)
        {
            if (platform is not ("android" or "ios"))
            {
                throw new DomainException("推送平台仅支持 android 或 ios");
            }
            // 与 sys_user_device.push_token 列宽一致（跨库安全上限 2000，兼顾 Oracle NVARCHAR2 标准模式）。
            if (token.Length is < 8 or > 2000 || token.Any(char.IsWhiteSpace) || token.Any(char.IsControl))
            {
                throw new DomainException("推送令牌格式无效");
            }
            ValidateLength(body.DeviceName, 100, "设备名称");
            ValidateLength(body.OsName, 50, "操作系统");
            ValidateLength(body.OsVersion, 50, "系统版本");
            ValidateLength(body.AppVersion, 50, "应用版本");

            await devices.SaveAsync(new SysUserDevice
            {
                UserId = userId,
                DeviceId = user.DeviceId,
                ClientId = user.ClientId ?? string.Empty,
                DeviceName = body.DeviceName?.Trim(),
                OsName = body.OsName?.Trim(),
                OsVersion = body.OsVersion?.Trim(),
                AppVersion = body.AppVersion?.Trim(),
                Platform = platform,
                PushToken = token,
                LastActiveAt = timeProvider.GetUtcNow().UtcDateTime
            }, ct);
        }
        else
        {
            await devices.DeleteAsync(userId, user.DeviceId, token, ct);
        }
        return null;
    }

    private static void ValidateLength(string? value, int maxLength, string label)
    {
        if (value?.Length > maxLength)
        {
            throw new DomainException($"{label}不能超过{maxLength}个字符");
        }
    }
}