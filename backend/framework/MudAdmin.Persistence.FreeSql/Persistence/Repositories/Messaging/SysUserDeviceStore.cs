using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>设备登记持久化；按用户与设备复合主键幂等覆盖。</summary>
public sealed class SysUserDeviceStore(IFreeSql fsql) : IUserDeviceStore
{
    public Task SaveAsync(SysUserDevice device, CancellationToken ct = default)
        => fsql.InsertOrUpdate<SysUserDevice>().SetSource(device).ExecuteAffrowsAsync(ct);

    public Task DeleteAsync(long userId, string deviceId, string? expectedPushToken = null,
        CancellationToken ct = default)
    {
        var query = fsql.Delete<SysUserDevice>().Where(item => item.UserId == userId && item.DeviceId == deviceId);
        if (!string.IsNullOrEmpty(expectedPushToken))
        {
            query = query.Where(item => item.PushToken == expectedPushToken);
        }
        return query.ExecuteAffrowsAsync(ct);
    }

    public Task DeleteByUserAsync(long userId, CancellationToken ct = default)
        => fsql.Delete<SysUserDevice>().Where(item => item.UserId == userId).ExecuteAffrowsAsync(ct);

    public Task DeleteByDeviceAsync(long userId, string deviceId, CancellationToken ct = default)
        => fsql.Delete<SysUserDevice>().Where(item => item.UserId == userId && item.DeviceId == deviceId)
            .ExecuteAffrowsAsync(ct);

    public async Task<IReadOnlyList<NativePushTarget>> ListTargetsAsync(IReadOnlyList<long>? userIds,
        CancellationToken ct = default)
    {
        var query = fsql.Select<SysUserDevice>().Where(item => item.PushToken != null && item.PushToken != "");
        if (userIds is { Count: > 0 })
        {
            query = query.Where(item => userIds.Contains(item.UserId));
        }
        var rows = await query.ToListAsync(ct);
        return rows.Select(item => new NativePushTarget(item.UserId, item.DeviceId, item.Platform, item.PushToken))
            .ToList();
    }
}