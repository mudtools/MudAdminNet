namespace MudAdmin.Domain.System;

/// <summary>
/// 角色聚合（sys_role）。
/// 领域规则：名称/权限字符必填与限长、内置超级管理员角色不可操作（标识符不可新增/修改）、
/// 状态流转与数据范围配置收敛在行为方法内；属性 setter 仅为 FreeSql 映射保留。
/// </summary>
public class SysRole : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>角色名称长度上限（源 @Size(max=30)）</summary>
    public const int MaxRoleNameLength = 30;

    /// <summary>角色权限字符长度上限（源 @Size(max=100)）</summary>
    public const int MaxRoleKeyLength = 100;

    /// <summary>角色ID</summary>
    public long RoleId { get; set; }

    /// <summary>角色名称</summary>
    public string RoleName { get; set; } = string.Empty;

    /// <summary>角色权限字符串</summary>
    public string RoleKey { get; set; } = string.Empty;

    /// <summary>显示顺序</summary>
    public int RoleSort { get; set; }

    /// <summary>
    /// 数据范围（1：全部数据权限 2：自定数据权限 3：本部门数据权限
    /// 4：本部门及以下数据权限 5：仅本人数据权限 6：部门及以下或本人数据权限）
    /// </summary>
    public string? DataScope { get; set; } = "1";

    /// <summary>菜单树选择项是否关联显示</summary>
    public bool? MenuCheckStrictly { get; set; } = true;

    /// <summary>部门树选择项是否关联显示</summary>
    public bool? DeptCheckStrictly { get; set; } = true;

    /// <summary>角色状态（0正常 1停用）</summary>
    public string? Status { get; set; } = SystemConstants.Normal;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否超级管理员角色（源 SystemConstants.SUPER_ADMIN_ROLE_ID 判定）</summary>
    /// <summary>
    /// 是否内置超级管理员角色（源 SUPER_ADMIN_ROLE_ID）。
    /// 仅用于「内置角色不允许改写/删除」的保护语义；用户豁免判定统一走 <c>LoginUser.IsSuperAdmin</c>。
    /// </summary>
    public bool IsSuperAdmin => RoleId == SystemConstants.SuperAdminRoleId;

    /// <summary>是否停用</summary>
    public bool IsDisabled => Status == SystemConstants.Disable;

    /// <summary>是否为内置管理员角色标识符（源 checkRoleAllowed 的 @superadmin 判定）</summary>
    public static bool IsSuperAdminKey(string? roleKey)
        => string.Equals(roleKey, SystemConstants.SuperAdminRoleKey, StringComparison.Ordinal);

    /// <summary>新增角色（对应源 insertRole 的实体装配部分；菜单授权由用例随后写入）</summary>
    public static SysRole Create(string? roleName, string? roleKey, int roleSort, string? dataScope,
        bool? menuCheckStrictly, bool? deptCheckStrictly, string? status, string? remark)
    {
        Validate(roleName, roleKey);

        return new SysRole
        {
            RoleName = roleName!,
            RoleKey = roleKey!,
            RoleSort = roleSort,
            DataScope = dataScope ?? "1",
            MenuCheckStrictly = menuCheckStrictly ?? true,
            DeptCheckStrictly = deptCheckStrictly ?? true,
            Status = status ?? SystemConstants.Normal,
            Remark = remark
        };
    }

    /// <summary>
    /// 修改角色基础信息（对应源 updateRoleBaseInfo；与源 MP 默认 NOT_NULL 策略一致：null 字段不参与 SET）。
    /// 菜单与数据权限不在此处变更。
    /// </summary>
    public void UpdateDetails(string? roleName, string? roleKey, int? roleSort, string? status, string? remark)
    {
        // 允许局部提交（如仅改备注）：Validate 对 null 跳过，非空字段仍走不变量
        Validate(roleName, roleKey);
        ApplyDetails(roleName, roleKey, roleSort, status, remark);
    }

    /// <summary>
    /// 修改菜单授权树联动开关（按域授权接口使用；菜单关联由用例按域重建，数据权限不在此处变更）。
    /// </summary>
    public void UpdateMenuSettings(bool? menuCheckStrictly)
    {
        if (menuCheckStrictly.HasValue)
        {
            MenuCheckStrictly = menuCheckStrictly.Value;
        }
    }

    /// <summary>
    /// 修改数据权限（数据范围 + 部门树联动；部门关联由用例重建，菜单授权不在此处变更）。
    /// </summary>
    public void UpdateDataScopeSettings(string? dataScope, bool? deptCheckStrictly)
    {
        if (dataScope is not null)
        {
            if (dataScope is not ("1" or "2" or "3" or "4" or "5" or "6"))
            {
                throw new DomainException($"角色数据范围异常 => {dataScope}");
            }
            DataScope = dataScope;
        }
        if (deptCheckStrictly.HasValue)
        {
            DeptCheckStrictly = deptCheckStrictly.Value;
        }
    }

    /// <summary>改用例状态（对应源 updateRoleStatus；已分配用户禁止停用由用例判定）</summary>
    public void ChangeStatus(string? status)
    {
        if (status is null)
        {
            return;
        }
        ApplyStatus(status);
    }

    /// <summary>停用角色（幂等）</summary>
    public void Disable()
    {
        Status = SystemConstants.Disable;
    }

    /// <summary>启用角色（幂等）</summary>
    public void Enable()
    {
        Status = SystemConstants.Normal;
    }

    private void ApplyDetails(string? roleName, string? roleKey, int? roleSort, string? status, string? remark)
    {
        if (roleName is not null)
        {
            RoleName = roleName;
        }
        if (roleKey is not null)
        {
            RoleKey = roleKey;
        }
        if (roleSort.HasValue)
        {
            RoleSort = roleSort.Value;
        }
        if (status is not null)
        {
            Status = status;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
    }

    private void ApplyStatus(string status)
    {
        // 状态值严格归一——非法值显式拒绝，杜绝"传任意值静默启用"
        if (status != SystemConstants.Normal && status != SystemConstants.Disable)
        {
            throw new DomainException("状态值非法");
        }
        Status = status;
    }

    private static void Validate(string? roleName, string? roleKey)
    {
        if (roleName is not null)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new DomainException("角色名称不能为空");
            }
            if (roleName.Length > MaxRoleNameLength)
            {
                throw new DomainException($"角色名称长度不能超过 {MaxRoleNameLength} 个字符");
            }
        }
        if (roleKey is not null)
        {
            if (string.IsNullOrWhiteSpace(roleKey))
            {
                throw new DomainException("角色权限字符串不能为空");
            }
            if (roleKey.Length > MaxRoleKeyLength)
            {
                throw new DomainException($"权限字符长度不能超过 {MaxRoleKeyLength} 个字符");
            }
        }
    }
}

/// <summary>用户和角色关联表（sys_user_role，复合主键）</summary>
public class SysUserRole
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>角色ID</summary>
    public long RoleId { get; set; }
}

/// <summary>角色和菜单关联表（sys_role_menu，复合主键）</summary>
public class SysRoleMenu
{
    /// <summary>角色ID</summary>
    public long RoleId { get; set; }

    /// <summary>菜单ID</summary>
    public long MenuId { get; set; }
}

/// <summary>角色和部门关联表（sys_role_dept，复合主键；自定数据权限）</summary>
public class SysRoleDept
{
    /// <summary>角色ID</summary>
    public long RoleId { get; set; }

    /// <summary>部门ID</summary>
    public long DeptId { get; set; }
}
