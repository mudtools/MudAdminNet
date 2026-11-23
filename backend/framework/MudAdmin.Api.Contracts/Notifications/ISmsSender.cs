namespace MudAdmin.Api.Contracts.Notifications;

/// <summary>
/// 短信发送端口（对应源 SmsBlend/SmsFactory 的聚合能力）。
/// 默认实现仅记录日志（开发环境可用）；生产接入厂商 SDK 时替换实现，不改调用方。
/// </summary>
public interface ISmsSender
{
    /// <summary>发送验证码短信（模板 + 变量）</summary>
    Task SendCodeAsync(string phoneNumber, string templateId, string code, CancellationToken ct = default);
}
