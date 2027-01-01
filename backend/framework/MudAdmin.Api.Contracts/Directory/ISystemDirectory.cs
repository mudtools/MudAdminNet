namespace MudAdmin.Api.Contracts.Directory;

/// <summary>部门节点（只读目录，供模块选择办理人/组织范围）</summary>
public sealed record DirectoryDept(long Id, long ParentId, string? Name, int OrderNum);

/// <summary>目录条目（用户/角色/岗位的统一投影：id + 编码 + 名称 + 所属分组 + 创建时间）</summary>
public sealed record DirectoryItem(long Id, string? Code, string? Name, long? GroupId, DateTime? CreateTime);

/// <summary>目录分页结果</summary>
public sealed record DirectoryPage(long Total, IReadOnlyList<DirectoryItem> Items);

/// <summary>工作流人员选项：仅暴露选择所需的最小身份字段。</summary>
public sealed record DirectoryUserOption(long UserId, string UserName, string? NickName, long? DeptId);

/// <summary>工作流人员选项分页。</summary>
public sealed record DirectoryUserOptionPage(long Total, IReadOnlyList<DirectoryUserOption> Items);

/// <summary>
/// 系统目录只读端口（Contracts）：跨模块读取用户/角色/岗位/部门的唯一入口。
/// 用途：工作流设计器办理人选择与后续流程引擎的办理人解析（role:/dept:/post: → userId）。
/// 只暴露标量投影，不泄漏系统聚合实体，模块无需引用 MudAdmin.Domain。
/// </summary>
public interface ISystemDirectory
{
    /// <summary>部门树数据源（按排序号升序；不裁剪数据范围，治理类用途）</summary>
    Task<IReadOnlyList<DirectoryDept>> GetDeptsAsync(CancellationToken ct = default);

    /// <summary>
    /// 部门树（按当前登录用户数据范围裁剪：与 <c>@DataPermission</c> 同口径）。
    /// 超管、未登录或无参与角色时返回全量；范围解析为"仅本人"等无部门列语义时返回空集合。
    /// 供"普通使用者"读取组织信息（如 AI 只读工具）使用，避免整表泄漏。
    /// </summary>
    /// <param name="permissionKey">菜单权限码（用于从 DataScopeRoleMap 解析参与角色；null 表示全部角色）</param>
    Task<IReadOnlyList<DirectoryDept>> GetScopedDeptsAsync(string? permissionKey = null,
        CancellationToken ct = default);

    /// <summary>
    /// 用户分页（叠加当前登录用户数据范围，口径同 <see cref="GetScopedDeptsAsync"/>）。
    /// 与 <see cref="ListUsersAsync"/> 的区别：后者是治理/选择器用途，不裁剪。
    /// </summary>
    Task<DirectoryPage> ListUsersInScopeAsync(string? code, string? name, long? deptId, int pageNum,
        int pageSize, string? permissionKey = null, CancellationToken ct = default);

    /// <summary>用户分页（code 匹配账号、name 匹配昵称；deptId 限定部门）</summary>
    Task<DirectoryPage> ListUsersAsync(string? code, string? name, long? deptId, int pageNum, int pageSize,
        CancellationToken ct = default);

    /// <summary>工作流人员目录：复用用户列表数据范围，但不要求系统用户列表治理权限。</summary>
    Task<DirectoryUserOptionPage> ListWorkflowUserOptionsAsync(string? code, string? name, long? deptId,
        int pageNum, int pageSize, CancellationToken ct = default);

    /// <summary>角色分页（code 匹配权限字符、name 匹配角色名称）</summary>
    Task<DirectoryPage> ListRolesAsync(string? code, string? name, int pageNum, int pageSize,
        CancellationToken ct = default);

    /// <summary>
    /// 启用角色分页搜索（仅 Status=Normal；keyword 同时匹配角色名称与权限字符；
    /// 按角色排序号、角色 ID 稳定排序；页大小钳制在 1..100）。
    /// </summary>
    Task<DirectoryPage> ListEnabledRolesAsync(string? keyword, int pageNum, int pageSize,
        CancellationToken ct = default);

    /// <summary>岗位分页（code 匹配岗位编码、name 匹配岗位名称；deptId 限定岗位所属部门）</summary>
    Task<DirectoryPage> ListPostsAsync(string? code, string? name, long? deptId, int pageNum, int pageSize,
        CancellationToken ct = default);

    /// <summary>用户昵称映射（id → 昵称）</summary>
    Task<IReadOnlyDictionary<long, string>> GetUserNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>用户账号映射（id → 登录账号；供治理列表展示，不泄漏敏感字段）</summary>
    Task<IReadOnlyDictionary<long, string>> GetUserCodesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>用户直属部门 id 映射（缺失或未配置部门的用户跳过；供按用户反查所属部门）</summary>
    Task<IReadOnlyDictionary<long, long>> GetUserDeptIdMapAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>存在且启用的用户 id（排除逻辑删除与停用用户；供跨模块写入前校验）</summary>
    Task<IReadOnlyList<long>> GetEnabledUserIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>存在且启用的角色 id（供跨模块写入前校验）</summary>
    Task<IReadOnlyList<long>> GetEnabledRoleIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>角色名称映射（id → 名称）</summary>
    Task<IReadOnlyDictionary<long, string>> GetRoleNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>岗位名称映射（id → 名称）</summary>
    Task<IReadOnlyDictionary<long, string>> GetPostNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>存在且启用的部门 id（供跨模块写入前校验）</summary>
    Task<IReadOnlyList<long>> GetEnabledDeptIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>部门名称映射（id → 名称）</summary>
    Task<IReadOnlyDictionary<long, string>> GetDeptNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>角色下用户 id（源 selectUserIdsByRoleIds；流程办理人 role: 前缀解析）</summary>
    Task<IReadOnlyList<long>> GetUserIdsByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default);

    /// <summary>部门下用户 id（includeChildren=true 时含全部后代部门）</summary>
    Task<IReadOnlyList<long>> GetUserIdsByDeptIdsAsync(IReadOnlyCollection<long> deptIds, bool includeChildren,
        CancellationToken ct = default);

    /// <summary>
    /// 按部门统计启用用户数（deptId → 本部门及全部下级部门的启用用户数）。
    /// 供治理列表批量回填覆盖人数，避免逐部门查询造成 N+1。
    /// </summary>
    Task<IReadOnlyDictionary<long, int>> CountEnabledUsersByDeptIdsAsync(IReadOnlyCollection<long> deptIds,
        CancellationToken ct = default);

    /// <summary>按角色统计启用成员数（roleId → 启用用户数；治理列表批量回填）</summary>
    Task<IReadOnlyDictionary<long, int>> CountUsersByRoleIdsAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default);

    /// <summary>岗位下用户 id（流程办理人 post: 前缀解析）</summary>
    Task<IReadOnlyList<long>> GetUserIdsByPostIdsAsync(IReadOnlyCollection<long> postIds,
        CancellationToken ct = default);

    /// <summary>当前用户的启用角色 id；用户停用或不存在的返回空集合。</summary>
    Task<IReadOnlyList<long>> GetUserRoleIdsAsync(long userId, CancellationToken ct = default);

    /// <summary>用户直属部门 id（后台触发器按实际发起人解析，不依赖当前登录用户；用户不存在返回 null）。</summary>
    Task<long?> GetUserDeptIdAsync(long userId, CancellationToken ct = default);

    /// <summary>用户直属上级 id（流程办理人 manager 标记与 level:manager 逐级解析；未配置返回 null）</summary>
    Task<long?> GetUserManagerIdAsync(long userId, CancellationToken ct = default);

    /// <summary>部门链路（自身 → 根，按层级升序；逐级审批 level:dept 的来源）</summary>
    Task<IReadOnlyList<long>> GetDeptChainAsync(long deptId, CancellationToken ct = default);

    /// <summary>部门负责人 id（按传入顺序返回，未配置负责人的部门跳过；逐级审批 level:dept 解析）</summary>
    Task<IReadOnlyList<long>> GetDeptLeaderIdsAsync(IReadOnlyCollection<long> deptIds,
        CancellationToken ct = default);

    /// <summary>
    /// 部门负责人 id（源 <c>DeptService.selectDeptLeaderById</c>）：SpEL 内置 Bean
    /// <c>#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}</c> 走同步表达式求值，故此处保持同步契约。
    /// </summary>
    long? GetDeptLeaderId(long deptId);
}
