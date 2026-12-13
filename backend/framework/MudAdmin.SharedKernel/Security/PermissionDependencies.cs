namespace MudAdmin.SharedKernel.Security;

/// <summary>
/// 权限依赖目录（写权限 → 只读查询）：授予左侧权限码时，必须同时生效右侧只读权限码，
/// 否则会出现"按钮可见但点开详情 403"（典型：有 role:edit 却没有 role:query）。
/// <para>
/// 约束由 <c>PermissionDependencyCatalogTests</c> 强制：目标码必须存在基线、只允许 <c>:query</c> 只读码、
/// 父子码种子同域、目标在域内唯一 F 按钮、无环无自环。
/// 本目录是唯一事实来源，前端常量由 <c>permission-dependencies.json</c> 生成，禁止在前端另维护一份。
/// </para>
/// </summary>
public static class PermissionDependencies
{
    /// <summary>依赖映射：父权限码 → 需要一并生效的只读权限码</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Map =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            // 角色编辑：授权弹窗要回读角色详情、部门树与菜单树
            ["system:role:edit"] = ["system:role:query"],
            // 用户新增/修改：表单要回读用户详情、角色下拉与岗位下拉
            ["system:user:add"] = ["system:user:query", "system:role:query", "system:post:query"],
            ["system:user:edit"] = ["system:user:query", "system:role:query", "system:post:query"],
        };
}
