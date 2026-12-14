using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>用户视图对象（字段与响应契约 1:1）：email/phoneNumber 按权限脱敏，deptName/avatarUrl 翻译回填，password 不输出。</summary>
public class SysUserVo
{
    public long UserId { get; set; }

    /// <summary>主部门id（冗余列，恒等于 sys_user_dept 中 is_primary='1' 的行）</summary>
    public long? DeptId { get; set; }

    /// <summary>完整部门集合（含主部门，主部门置首）</summary>
    public List<long>? DeptIds { get; set; }

    /// <summary>工号（三方通讯录工号）</summary>
    public string? EmployeeNo { get; set; }

    /// <summary>直属上级用户 id（工作流汇报线逐级审批的数据来源）</summary>
    public long? ManagerId { get; set; }

    public string? UserName { get; set; }

    public string? NickName { get; set; }

    /// <summary>用户类型（sys_user系统用户）</summary>
    public string? UserType { get; set; }

    /// <summary>用户邮箱（无 system:user:edit 权限时脱敏）</summary>
    [Sensitive(SensitiveStrategy.Email, Perms = ["system:user:edit"])]
    public string? Email { get; set; }

    /// <summary>手机号码（无 system:user:edit 权限时脱敏）</summary>
    [Sensitive(SensitiveStrategy.Phone, Perms = ["system:user:edit"])]
    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（0男 1女 2未知）</summary>
    public string? Gender { get; set; }

    /// <summary>头像 OSS ID</summary>
    public long? Avatar { get; set; }

    /// <summary>头像地址（翻译回填）</summary>
    [Translation(TranslationType.OssIdToUrl, Mapper = nameof(Avatar))]
    public string? AvatarUrl { get; set; }

    /// <summary>账号状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    public string? LoginIp { get; set; }

    /// <summary>最后登录时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? LoginDate { get; set; }

    public string? Remark { get; set; }

    public DateTime? CreateTime { get; set; }

    public DateTime? UpdateTime { get; set; }

    /// <summary>乐观锁版本号（详情回显，编辑提交回传做强 CAS）</summary>
    public int? Version { get; set; }

    /// <summary>主部门名（翻译回填）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }

    /// <summary>完整部门名（主部门 + 兼职，逗号分隔）</summary>
    public string? DeptNames { get; set; }

    /// <summary>兼职部门名（不含主部门，顺序同 <see cref="DeptIds"/>；列表标签用）</summary>
    public List<string>? PartTimeDeptNames { get; set; }

    /// <summary>直属上级昵称（翻译回填）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(ManagerId))]
    public string? ManagerName { get; set; }

    /// <summary>角色对象（详情接口回填）</summary>
    public List<SysRoleVo>? Roles { get; set; }

    public long[]? RoleIds { get; set; }

    public long[]? PostIds { get; set; }

    /// <summary>数据权限 当前角色ID</summary>
    public long? RoleId { get; set; }
}

/// <summary>用户业务对象（列表筛选 + 新增/修改表单共用）；userIds/excludeUserIds 为逗号分隔ID串。</summary>
public class SysUserBo
{
    /// <summary>用户ID（编辑必填）</summary>
    public long? UserId { get; set; }

    /// <summary>主部门id</summary>
    public long? DeptId { get; set; }

    /// <summary>完整部门集合（含主部门）；为空表示未提交</summary>
    public long[]? DeptIds { get; set; }

    /// <summary>工号（三方通讯录工号）</summary>
    public string? EmployeeNo { get; set; }

    /// <summary>直属上级用户 id（空表示无直属上级/清空）</summary>
    public long? ManagerId { get; set; }

    public string? UserName { get; set; }

    public string? NickName { get; set; }

    /// <summary>用户类型（sys_user系统用户）</summary>
    public string? UserType { get; set; }

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（0男 1女 2未知）</summary>
    public string? Gender { get; set; }

    public long? Avatar { get; set; }

    /// <summary>密码（新增时明文，落库前 BCrypt）</summary>
    public string? Password { get; set; }

    /// <summary>账号状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    public string? Remark { get; set; }

    public long[]? RoleIds { get; set; }

    public long[]? PostIds { get; set; }

    public long? RoleId { get; set; }

    /// <summary>用户ID串（逗号分隔，列表筛选）</summary>
    public string? UserIds { get; set; }

    /// <summary>排除查询的用户ID串（工作流等场景）</summary>
    public string? ExcludeUserIds { get; set; }

    /// <summary>乐观锁版本号（编辑提交回传，强 CAS 期望版本）</summary>
    public int? Version { get; set; }
}

/// <summary>个人中心用户信息：刻意不下发 status/createTime/remark 等管理字段，避免脱敏与越权暴露。</summary>
public class SysProfileUserVo
{
    public long UserId { get; set; }

    public long? DeptId { get; set; }

    public string? UserName { get; set; }

    public string? NickName { get; set; }

    public string? UserType { get; set; }

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（0男 1女 2未知）</summary>
    public string? Gender { get; set; }

    public long? Avatar { get; set; }

    /// <summary>头像地址（翻译回填）</summary>
    [Translation(TranslationType.OssIdToUrl, Mapper = nameof(Avatar))]
    public string? AvatarUrl { get; set; }

    public string? LoginIp { get; set; }

    public DateTime? LoginDate { get; set; }

    /// <summary>部门名（翻译回填）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }
}

/// <summary>个人中心返回（user + roleGroup + postGroup）</summary>
public class SysProfileVo
{
    public SysProfileUserVo? User { get; set; }

    /// <summary>所属角色组（角色名逗号拼接）</summary>
    public string? RoleGroup { get; set; }

    /// <summary>所属岗位组（岗位名逗号拼接）</summary>
    public string? PostGroup { get; set; }
}

/// <summary>用户导出模型：部门名/负责人名读模型联表回填，性别/账号状态按字典转标签。</summary>
public class SysUserExportVo
{
    [ExcelColumn("用户序号", Order = 1)]
    public long UserId { get; set; }

    [ExcelColumn("用户账号", Order = 2)]
    public string? UserName { get; set; }

    [ExcelColumn("部门名称", Order = 3)]
    public string? DeptName { get; set; }

    [ExcelColumn("用户昵称", Order = 4)]
    public string? NickName { get; set; }

    [ExcelColumn("用户邮箱", Order = 5)]
    public string? Email { get; set; }

    [ExcelColumn("手机号码", Order = 6)]
    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（字典 sys_user_gender）</summary>
    [ExcelColumn("用户性别", Order = 7, DictType = "sys_user_gender")]
    public string? Gender { get; set; }

    /// <summary>账号状态（字典 sys_normal_disable）</summary>
    [ExcelColumn("账号状态", Order = 8, DictType = "sys_normal_disable")]
    public string? Status { get; set; }

    [ExcelColumn("最后登录IP", Order = 9)]
    public string? LoginIp { get; set; }

    [ExcelColumn("最后登录时间", Order = 10)]
    public DateTime? LoginDate { get; set; }

    [ExcelColumn("部门负责人", Order = 11)]
    public string? LeaderName { get; set; }
}

/// <summary>用户导入模型：部门按名称录入；性别/账号状态按字典标签录入，导入时反查为值。</summary>
public class SysUserImportVo
{
    [ExcelColumn("部门名称", Order = 1)]
    public string? DeptName { get; set; }

    /// <summary>兼职部门名称（分号分隔，可空）</summary>
    [ExcelColumn("兼职部门", Order = 8)]
    public string? PartTimeDeptNames { get; set; }

    [ExcelColumn("用户账号", Order = 2, Required = true)]
    public string? UserName { get; set; }

    [ExcelColumn("用户昵称", Order = 3, Required = true)]
    public string? NickName { get; set; }

    [ExcelColumn("用户邮箱", Order = 4)]
    public string? Email { get; set; }

    [ExcelColumn("手机号码", Order = 5)]
    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（字典标签，如 男/女/未知）</summary>
    [ExcelColumn("用户性别", Order = 6)]
    public string? Gender { get; set; }

    /// <summary>账号状态（字典标签，如 正常/停用）</summary>
    [ExcelColumn("账号状态", Order = 7)]
    public string? Status { get; set; }
}

/// <summary>个人改密入参（oldPassword/newPassword 均必填）</summary>
public class SysUserPasswordBo
{
    public string? OldPassword { get; set; }

    public string? NewPassword { get; set; }
}

/// <summary>用户详情返回（user + roleIds + roles + postIds + posts），用于 /system/user/{userId} 与 /system/user/authRole/{userId}。</summary>
public class SysUserInfoVo
{
    public SysUserVo? User { get; set; }

    public List<long>? RoleIds { get; set; }

    /// <summary>角色列表（flag 标记是否已拥有）</summary>
    public List<SysRoleVo>? Roles { get; set; }

    public List<long>? PostIds { get; set; }

    public List<SysPostVo>? Posts { get; set; }
}
