using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 角色视图对象（对应源 SysRoleVo；字段与响应契约 1:1）。
/// 源端 Lombok 生成的 isFlag()/isSuperAdmin() 会被 Jackson 序列化为 flag/superAdmin，这里保持一致。
/// </summary>
public class SysRoleVo
{
    /// <summary>角色ID</summary>
    public long RoleId { get; set; }

    /// <summary>角色名称</summary>
    public string? RoleName { get; set; }

    /// <summary>角色权限字符串</summary>
    public string? RoleKey { get; set; }

    /// <summary>显示顺序</summary>
    public int RoleSort { get; set; }

    /// <summary>数据范围（1全部 2自定义 3本部门 4本部门及以下 5仅本人 6部门及以下或本人）</summary>
    public string? DataScope { get; set; }

    /// <summary>菜单树选择项是否关联显示</summary>
    public bool? MenuCheckStrictly { get; set; }

    /// <summary>部门树选择项是否关联显示</summary>
    public bool? DeptCheckStrictly { get; set; }

    /// <summary>角色状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>乐观锁版本号（W8：详情回显，编辑提交回传做强 CAS）</summary>
    public int? Version { get; set; }

    /// <summary>用户是否存在此角色标识（源默认 false）</summary>
    public bool Flag { get; set; }

    /// <summary>是否超级管理员角色（源 isSuperAdmin()）</summary>
    public bool SuperAdmin => RoleId == SystemConstants.SUPER_ADMIN_ROLE_ID;
}

/// <summary>
/// 角色业务对象（对应源 SysRoleBo；列表筛选 + 基础信息表单 + 权限表单三用）。
/// menuIds/deptIds 仅权限分配接口使用。
/// </summary>
public class SysRoleBo
{
    /// <summary>角色ID（编辑必填）</summary>
    public long? RoleId { get; set; }

    /// <summary>角色名称</summary>
    public string? RoleName { get; set; }

    /// <summary>角色权限字符串</summary>
    public string? RoleKey { get; set; }

    /// <summary>显示顺序</summary>
    public int? RoleSort { get; set; }

    /// <summary>数据范围</summary>
    public string? DataScope { get; set; }

    /// <summary>菜单树选择项是否关联显示</summary>
    public bool? MenuCheckStrictly { get; set; }

    /// <summary>部门树选择项是否关联显示</summary>
    public bool? DeptCheckStrictly { get; set; }

    /// <summary>角色状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>菜单组（权限分配）</summary>
    public long[]? MenuIds { get; set; }

    /// <summary>部门组（自定义数据权限）</summary>
    public long[]? DeptIds { get; set; }

    /// <summary>乐观锁版本号（W8：编辑/权限分配提交回传，强 CAS 期望版本）</summary>
    public int? Version { get; set; }
}

/// <summary>角色部门树下拉（对应源 DeptTreeSelectVo：checkedKeys + depts）</summary>
public class SysRoleDeptTreeVo
{
    /// <summary>已选中的部门ID集合</summary>
    public IReadOnlyCollection<long> CheckedKeys { get; set; } = [];

    /// <summary>部门下拉树</summary>
    public IReadOnlyList<SysDeptTreeVo> Depts { get; set; } = [];
}

/// <summary>用户-角色关联入参（对应源 SysUserRole，用于"取消授权用户"）</summary>
public class SysUserRoleBo
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>角色ID</summary>
    public long RoleId { get; set; }
}
