using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Models;

namespace MudAdmin.Infrastructure.Hosting;

/// <summary>
/// 会话管理端口在执行端的空实现（docs/需求说明-01-系统基础设施.md）：
/// JobWorker / Worker / AiWorker 按引用面约束不装配 Identity，三方同步停用用户时经此兜底。
/// 真实撤销只发生在 Web 宿主（Api 触发的手动同步）；定时同步侧的状态变更以数据库为准，
/// 令牌在缓存 TTL 内仍有效，需在部署形态为 ApiOnly / Cluster 时通过 Api 触发同步或后续补可靠撤销事件。
/// </summary>
public sealed class NullUserSessionManager : IUserSessionManager
{
    public Task RevokeByUserAsync(long userId, CancellationToken ct = default) => Task.CompletedTask;

    public Task RevokeByTokenAsync(string accessToken, CancellationToken ct = default) => Task.CompletedTask;

    public Task RevokeByDeviceAsync(long userId, string deviceId, TimeSpan revokedMarkerTtl,
        CancellationToken ct = default) => Task.CompletedTask;

    public Task RefreshByUserAsync(long userId, CancellationToken ct = default) => Task.CompletedTask;

    public Task RevokeByRoleAsync(long roleId, CancellationToken ct = default) => Task.CompletedTask;

    public Task RefreshByRoleAsync(long roleId, CancellationToken ct = default) => Task.CompletedTask;

    public Task<LoginUser?> RebuildAsync(long userId, string? clientKey, CancellationToken ct = default)
        => Task.FromResult<LoginUser?>(null);
}
