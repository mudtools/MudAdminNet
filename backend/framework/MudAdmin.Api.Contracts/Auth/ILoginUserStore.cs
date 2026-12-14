namespace MudAdmin.Api.Contracts.Auth;

/// <summary>
/// 登录账号快照（认证策略定位用户所需的最小字段集）。
/// 只暴露标量投影，不泄漏系统聚合实体。
/// </summary>
public sealed record LoginAccount(
    long UserId,
    string? UserName,
    string? NickName,
    long? DeptId,
    string? UserType,
    string? Password,
    string? Status);

/// <summary>登录角色投影（仅装配 LoginUser 所需字段）。</summary>
public sealed record LoginRole(long RoleId, string RoleName, string RoleKey, string? DataScope, string? Status);

/// <summary>登录岗位投影。</summary>
public sealed record LoginPost(long PostId, string PostCode, string PostName);

/// <summary>菜单权限授权行：权限码 + 实际授予该菜单的角色（数据权限按此子集解析）。</summary>
public sealed record LoginPermissionGrant(string Permission, long RoleId);

/// <summary>
/// 登录用户组织与角色快照（主部门 + 完整部门集合 + 启用角色 + 岗位）。
/// </summary>
public sealed record LoginUserGrants(
    string? DeptName,
    string? DeptCategory,
    IReadOnlyList<LoginRole> Roles,
    IReadOnlyList<LoginPost> Posts,
    IReadOnlyList<long> DeptIds);

/// <summary>
/// 第三方绑定查询结果：区分"未绑定"与"绑定用户已失效"，保持认证策略的错误语义。
/// </summary>
public sealed record LoginSocialBinding(bool Bound, LoginAccount? User);

/// <summary>
/// 登录账号数据端口（Contracts）：认证流程读取 sys_user / sys_social 与权限装配数据的唯一入口，
/// 以及登录成功后的审计字段回写。由 Persistence.FreeSql 实现，Identity 只依赖本契约而不直接持有 ORM。
/// </summary>
public interface ILoginUserStore
{
    /// <summary>按账号查找用户（全局过滤器已排除逻辑删除）。</summary>
    Task<LoginAccount?> FindByUserNameAsync(string userName, CancellationToken ct = default);

    /// <summary>按手机号查找用户。</summary>
    Task<LoginAccount?> FindByPhoneNumberAsync(string phoneNumber, CancellationToken ct = default);

    /// <summary>按邮箱查找用户。</summary>
    Task<LoginAccount?> FindByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>按第三方授权标识（source + uuid）查找绑定用户；未绑定返回 Bound=false。</summary>
    Task<LoginSocialBinding> FindBySocialAuthIdAsync(string authId, CancellationToken ct = default);

    /// <summary>按 openid + 平台查找绑定用户；未绑定返回 Bound=false。</summary>
    Task<LoginSocialBinding> FindBySocialOpenIdAsync(string openId, string source,
        CancellationToken ct = default);

    /// <summary>按用户 id 获取账号快照；用户不存在返回 null。</summary>
    Task<LoginAccount?> GetAsync(long userId, CancellationToken ct = default);

    /// <summary>
    /// 登录装配：主部门名/类别 + 完整部门集合（主部门置首）+ 启用角色 + 岗位。
    /// </summary>
    Task<LoginUserGrants> GetGrantsAsync(long userId, long? deptId, CancellationToken ct = default);

    /// <summary>启用菜单中授予指定角色的权限码行（按客户端域过滤）。</summary>
    Task<IReadOnlyList<LoginPermissionGrant>> GetPermissionsAsync(IReadOnlyCollection<long> roleIds,
        string domain, CancellationToken ct = default);

    /// <summary>角色关联的用户 id（按角色撤销/刷新会话）。</summary>
    Task<IReadOnlyList<long>> GetUserIdsByRoleIdAsync(long roleId, CancellationToken ct = default);

    /// <summary>登录成功回写 sys_user.login_ip / login_date（审计性字段，调用方保证失败不阻断登录）。</summary>
    Task RecordLoginAsync(long userId, string? ip, CancellationToken ct = default);
}
