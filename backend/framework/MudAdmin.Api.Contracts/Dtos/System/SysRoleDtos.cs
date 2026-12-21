using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 角色视图对象（字段与响应契约 1:1）。
/// 源端 Lombok 生成的 isFlag/isSuperAdmin 会被 Jackson 序列化为 flag/superAdmin，这里保持一致。
/// </summary>
public class SysRoleVo
{
    /// <summary>角色ID</summary>
    [ExcelColumn("角色序号", Order = 1)]
    public long RoleId { get; set; }

    /// <summary>角色名称</summary>
    [ExcelColumn("角色名称", Order = 2)]
    public string? RoleName { get; set; }

    /// <summary>角色权限字符串</summary>
    [ExcelColumn("权限字符", Order = 3)]
    public string? RoleKey { get; set; }

    /// <summary>显示顺序</summary>
    [ExcelColumn("角色排序", Order = 4)]
    public int RoleSort { get; set; }

    /// <summary>数据范围（1全部 2自定义 3本部门 4本部门及以下 5仅本人 6部门及以下或本人）</summary>
    [ExcelColumn("数据范围", Order = 5, ReadConverterExp =
        "1=全部数据权限,2=自定数据权限,3=本部门数据权限,4=本部门及以下数据权限,5=仅本人数据权限,6=部门及以下或本人数据权限")]
    public string? DataScope { get; set; }

    /// <summary>菜单树选择项是否关联显示</summary>
    public bool? MenuCheckStrictly { get; set; }

    /// <summary>部门树选择项是否关联显示</summary>
    public bool? DeptCheckStrictly { get; set; }

    /// <summary>角色状态（0正常 1停用）</summary>
    [ExcelColumn("角色状态", Order = 6, DictType = "sys_normal_disable")]
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    [ExcelColumn("创建时间", Order = 7)]
    public DateTime? CreateTime { get; set; }

    /// <summary>乐观锁版本号（详情回显，编辑提交回传做强 CAS）</summary>
    public int? Version { get; set; }

    /// <summary>用户是否存在此角色标识（源默认 false）</summary>
    public bool Flag { get; set; }

    /// <summary>是否超级管理员角色（源 isSuperAdmin）</summary>
    public bool SuperAdmin => RoleId == SystemConstants.SuperAdminRoleId;

    /// <summary>
    /// 已授权菜单所属域（admin/biz，按 sys_menu.domain 聚合）；空集合表示尚未授权任何菜单。
    /// 产品可见性：一眼看出角色服务于哪端。
    /// </summary>
    public IReadOnlyList<string> AuthorizedDomains { get; set; } = [];
}

/// <summary>
/// 角色业务对象（列表筛选 + 基础信息表单两用）。
/// 菜单与数据权限授权已拆分为 <see cref="SysRoleMenusBo"/> / <see cref="SysRoleDataScopeBo"/>。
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

    /// <summary>乐观锁版本号（编辑提交回传，强 CAS 期望版本）</summary>
    public int? Version { get; set; }
}

/// <summary>
/// 角色菜单授权入参：按域整体替换该角色的菜单关联，另一域不受影响。
/// 接口回传提交后的新版本号，供前端连续保存多个页签时回写。
/// </summary>
public class SysRoleMenusBo
{
    /// <summary>角色ID（必填）</summary>
    public long? RoleId { get; set; }

    /// <summary>菜单所属域（admin/biz，必填）</summary>
    public string? Domain { get; set; }

    /// <summary>该域的完整菜单勾选集合（替代语义，非增量）</summary>
    public long[]? MenuIds { get; set; }

    /// <summary>菜单树选择项是否关联显示（角色级，两域共用一个值）</summary>
    public bool? MenuCheckStrictly { get; set; }

    /// <summary>乐观锁版本号（必填）</summary>
    public int? Version { get; set; }

    /// <summary>角色名称（仅用于错误文案）</summary>
    public string? RoleName { get; set; }
}

/// <summary>角色数据权限入参：数据范围 + 自定义部门范围，与菜单授权解耦。</summary>
public class SysRoleDataScopeBo
{
    /// <summary>角色ID（必填）</summary>
    public long? RoleId { get; set; }

    /// <summary>数据范围（1全部 2自定义 3本部门 4本部门及以下 5仅本人 6部门及以下或本人）</summary>
    public string? DataScope { get; set; }

    /// <summary>部门树选择项是否关联显示</summary>
    public bool? DeptCheckStrictly { get; set; }

    /// <summary>自定义数据权限部门集合（dataScope≠2 时服务端忽略）</summary>
    public long[]? DeptIds { get; set; }

    /// <summary>乐观锁版本号（必填）</summary>
    public int? Version { get; set; }

    /// <summary>角色名称（仅用于错误文案）</summary>
    public string? RoleName { get; set; }
}

/// <summary>角色部门树下拉（checkedKeys + depts）</summary>
public class SysRoleDeptTreeVo
{
    /// <summary>已选中的部门ID集合</summary>
    public IReadOnlyCollection<long> CheckedKeys { get; set; } = [];

    /// <summary>部门下拉树</summary>
    public IReadOnlyList<SysDeptTreeVo> Depts { get; set; } = [];
}

/// <summary>用户-角色关联入参（用于"取消授权用户"）</summary>
public class SysUserRoleBo
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>角色ID</summary>
    public long RoleId { get; set; }
}
