using MudAdmin.Api.Contracts.Context;

namespace MudAdmin.Api.Contracts.Auth;

/// <summary>
/// 用户会话管理端口（docs/需求说明-02-组织机构权限架构.md）：
/// 停用/改密/删除即时撤销会话，授权变更即时刷新权限快照。
/// 命令 Handler 在仓储保存后同步调用（Redis 不参与数据库事务；回滚时撤销已发生属 fail-safe）。
/// </summary>
public interface IUserSessionManager
{
    /// <summary>撤销用户全部会话与 refresh（停用/改密/删除）</summary>
    Task RevokeByUserAsync(long userId, CancellationToken ct = default);

    /// <summary>
    /// 按 accessToken 撤销单个会话（强退/缓存会话清理统一入口）：
    /// 会话 + refresh 清理 + session-revoked 广播一次完成；会话不存在时仍经反向键清 refresh，幂等。
    /// </summary>
    Task RevokeByTokenAsync(string accessToken, CancellationToken ct = default);

    /// <summary>撤销指定设备的会话、刷新令牌并向匹配的 SSE 连接广播。</summary>
    Task RevokeByDeviceAsync(long userId, string deviceId, TimeSpan revokedMarkerTtl, CancellationToken ct = default);

    /// <summary>重建用户全部会话的权限快照，保留 Token/RefreshToken/ExpireTime（授权变更）</summary>
    Task RefreshByUserAsync(long userId, CancellationToken ct = default);

    /// <summary>撤销持有指定角色的全部用户会话（角色停用/删除）</summary>
    Task RevokeByRoleAsync(long roleId, CancellationToken ct = default);

    /// <summary>刷新持有指定角色的全部用户快照（角色菜单/数据范围变更）</summary>
    Task RefreshByRoleAsync(long roleId, CancellationToken ct = default);

    /// <summary>按用户重建新鲜 LoginUser 快照（refresh 兑换/会话刷新用）；用户不存在或停用返回 null</summary>
    Task<LoginUser?> RebuildAsync(long userId, string? clientKey, CancellationToken ct = default);
}