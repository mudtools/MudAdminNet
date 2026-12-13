namespace MudAdmin.Application.System.Ports;

/// <summary>路由冲突判定所需的菜单候选行（源 checkRouteConfigUnique 的比较维度）</summary>
public sealed record SysMenuRouteCandidate(
    long MenuId,
    long ParentId,
    string? Path,
    string? MenuType,
    string? IsFrame,
    string? MenuName);

/// <summary>
/// 菜单读侧端口：写用例需要的存在性/冲突判定查询（只读，由 Infrastructure.ReadModels 实现）。
/// </summary>
public interface ISysMenuReader
{
    /// <summary>是否存在子菜单（源 hasChildByMenuId）</summary>
    Task<long> CountChildrenAsync(long menuId, CancellationToken ct = default);

    /// <summary>
    /// 给定菜单ID中实际存在（未删除）且属于指定域的数量。
    /// 用于角色按域授权时的存在性与域一致性校验（跨域提交必须拒绝）。
    /// </summary>
    Task<long> CountInDomainAsync(string domain, IReadOnlyCollection<long> menuIds, CancellationToken ct = default);

    /// <summary>给定集合之外是否仍有子菜单（源 hasChildByMenuId(Collection)：父在集合内则不算）</summary>
    Task<long> CountChildrenOutsideAsync(IReadOnlyCollection<long> menuIds, CancellationToken ct = default);

    /// <summary>菜单是否已分配给角色（源 checkMenuExistRole）</summary>
    Task<bool> ExistsRoleAssignmentAsync(long menuId, CancellationToken ct = default);

    /// <summary>
    /// 业务应用关联的目录/菜单数量；usableOnly=true 时只统计状态正常、可参与路由的菜单（发布校验）。
    /// </summary>
    Task<long> CountBusinessAppMenusAsync(long businessAppId, bool usableOnly, CancellationToken ct = default);

    /// <summary>是否至少存在一个目录链完整、路径有效的业务应用 C 型入口（发布校验）。</summary>
    Task<bool> HasValidBusinessAppEntryAsync(long businessAppId, CancellationToken ct = default);

    /// <summary>取全部目录/菜单类候选行（源 checkRouteConfigUnique 的候选集：menu_type in M/C）</summary>
    Task<IReadOnlyList<SysMenuRouteCandidate>> GetRouteCandidatesAsync(CancellationToken ct = default);

    /// <summary>
    /// 角色已授权菜单ID（源 selectMenuListByRoleId：角色须正常；menuCheckStrictly=true 时剔除作为父节点的中间项）。
    /// domain 非空时只返回该域菜单，供按域授权弹窗回显。
    /// </summary>
    Task<IReadOnlyList<long>> GetRoleMenuIdsAsync(long roleId, bool menuCheckStrictly, string? domain,
        CancellationToken ct = default);

    /// <summary>取指定域内给定菜单的非空权限码（授权保存时用于计算只读依赖补齐）</summary>
    Task<IReadOnlyList<string>> GetMenuPermsAsync(string domain, IReadOnlyCollection<long> menuIds,
        CancellationToken ct = default);

    /// <summary>
    /// 按权限码反查域内 F 型按钮菜单 ID（0/1/N 由调用方判定）。
    /// 必须限定 F 型：种子中 <c>system:role:edit</c> 同时是隐藏 C 菜单与 F 按钮，含 C 会反查到错误菜单。
    /// </summary>
    Task<IReadOnlyList<long>> GetMenuIdsByPermsAsync(string domain, IReadOnlyCollection<string> perms,
        CancellationToken ct = default);
}
