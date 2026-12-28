using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Api.Contracts.Dtos.Monitor;

/// <summary>当前设备推送令牌登记；deviceId 必须与登录会话一致。</summary>
public sealed class DevicePushRegistrationBo
{
    public string DeviceId { get; set; } = string.Empty;

    [Sensitive(SensitiveStrategy.MaskHighSecurity)]
    public string PushToken { get; set; } = string.Empty;

    public string Platform { get; set; } = string.Empty;
    public string? DeviceName { get; set; }
    public string? OsName { get; set; }
    public string? OsVersion { get; set; }
    public string? AppVersion { get; set; }
}
