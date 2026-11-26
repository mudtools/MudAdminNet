using MudAdmin.Api.Contracts.Push;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>用户设备与推送令牌端口；令牌不得进入日志或响应。</summary>
public interface IUserDeviceStore
{
    Task SaveAsync(SysUserDevice device, CancellationToken ct = default);
    Task DeleteAsync(long userId, string deviceId, string? expectedPushToken = null, CancellationToken ct = default);
    Task DeleteByUserAsync(long userId, CancellationToken ct = default);
    Task DeleteByDeviceAsync(long userId, string deviceId, CancellationToken ct = default);
    Task<IReadOnlyList<NativePushTarget>> ListTargetsAsync(IReadOnlyList<long>? userIds,
        CancellationToken ct = default);
}