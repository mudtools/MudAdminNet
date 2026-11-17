using RuoYi.Domain.Common;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Domain.System;

/// <summary>角色信息表（sys_role）</summary>
public class SysRole : LogicalDeleteEntity
{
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
    public string? Status { get; set; } = "0";

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否超级管理员角色</summary>
    public bool IsAdmin => RoleKey == SystemConstants.SUPER_ADMIN_ROLE_KEY || RoleId == SystemConstants.SUPER_ADMIN_ROLE_ID;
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