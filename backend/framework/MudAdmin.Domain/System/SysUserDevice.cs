using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Domain.System;

/// <summary>用户设备推送登记；同一用户与设备仅保留一行，pushToken 属于敏感数据。</summary>
public class SysUserDevice : AuditableEntity
{
    public long UserId { get; set; }
    public string DeviceId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string? DeviceName { get; set; }
    public string? OsName { get; set; }
    public string? OsVersion { get; set; }
    public string? AppVersion { get; set; }
    public string Platform { get; set; } = string.Empty;

    [Sensitive(SensitiveStrategy.ClearToNull)]
    public string PushToken { get; set; } = string.Empty;

    public DateTime LastActiveAt { get; set; }
}