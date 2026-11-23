using Mediator;

namespace MudAdmin.Api.Contracts.Events;

/// <summary>
/// 登录日志事件（对应源登录成功/失败 → sys_login_info；登录策略发 LoginInfoEvent）
/// </summary>
public sealed record LoginInfoEvent(
    string? UserName,
    string? ClientKey,
    string? DeviceType,
    string? Ipaddr,
    string? LoginLocation,
    string? Browser,
    string? Os,
    string Status,
    string? Msg,
    DateTime? LoginTime)
    : INotification;
