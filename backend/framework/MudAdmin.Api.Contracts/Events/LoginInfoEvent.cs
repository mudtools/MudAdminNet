using Mediator;

namespace MudAdmin.Api.Contracts.Events;

/// <summary>
/// 登录日志事件（登录策略发 LoginInfoEvent）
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
