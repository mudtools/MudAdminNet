using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 用户视图对象（对应源 SysUserVo；字段与响应契约 1:1）。
/// email/phoneNumber 按源 @Sensitive(perms="system:user:edit") 脱敏；deptName/avatarUrl 由翻译管线回填；
/// password 不输出（源 @JsonIgnore）。
/// </summary>
public class SysUserVo
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>部门ID</summary>
    public long? DeptId { get; set; }

    /// <summary>直属上级用户 id（工作流汇报线逐级审批的数据来源）</summary>
    public long? ManagerId { get; set; }

    /// <summary>用户账号</summary>
    public string? UserName { get; set; }

    /// <summary>用户昵称</summary>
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

    /// <summary>最后登录IP</summary>
    public string? LoginIp { get; set; }

    /// <summary>最后登录时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? LoginDate { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>乐观锁版本号（W8：详情回显，编辑提交回传做强 CAS）</summary>
    public int? Version { get; set; }

    /// <summary>部门名（翻译回填）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }

    /// <summary>直属上级昵称（翻译回填）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(ManagerId))]
    public string? ManagerName { get; set; }

    /// <summary>角色对象（详情接口回填）</summary>
    public List<SysRoleVo>? Roles { get; set; }

    /// <summary>角色组</summary>
    public long[]? RoleIds { get; set; }

    /// <summary>岗位组</summary>
    public long[]? PostIds { get; set; }

    /// <summary>数据权限 当前角色ID</summary>
    public long? RoleId { get; set; }
}

/// <summary>
/// 用户业务对象（对应源 SysUserBo；列表筛选 + 新增/修改表单共用）。
/// userIds/excludeUserIds 为逗号分隔的用户ID串（源端契约如此）。
/// </summary>
public class SysUserBo
{
    /// <summary>用户ID（编辑必填）</summary>
    public long? UserId { get; set; }

    /// <summary>部门ID</summary>
    public long? DeptId { get; set; }

    /// <summary>直属上级用户 id（空表示无直属上级/清空）</summary>
    public long? ManagerId { get; set; }

    /// <summary>用户账号</summary>
    public string? UserName { get; set; }

    /// <summary>用户昵称</summary>
    public string? NickName { get; set; }

    /// <summary>用户类型（sys_user系统用户）</summary>
    public string? UserType { get; set; }

    /// <summary>用户邮箱</summary>
    public string? Email { get; set; }

    /// <summary>手机号码</summary>
    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（0男 1女 2未知）</summary>
    public string? Gender { get; set; }

    /// <summary>头像 OSS ID</summary>
    public long? Avatar { get; set; }

    /// <summary>密码（新增时明文，落库前 BCrypt）</summary>
    public string? Password { get; set; }

    /// <summary>账号状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>角色组</summary>
    public long[]? RoleIds { get; set; }

    /// <summary>岗位组</summary>
    public long[]? PostIds { get; set; }

    /// <summary>数据权限 当前角色ID</summary>
    public long? RoleId { get; set; }

    /// <summary>用户ID串（逗号分隔，列表筛选）</summary>
    public string? UserIds { get; set; }

    /// <summary>排除查询的用户ID串（工作流等场景）</summary>
    public string? ExcludeUserIds { get; set; }

    /// <summary>乐观锁版本号（W8：编辑提交回传，强 CAS 期望版本）</summary>
    public int? Version { get; set; }
}

/// <summary>
/// 个人中心用户信息（对应源 ProfileUserVo）：刻意不下发 status/createTime/remark 等管理字段，
/// 单独建模避免数据被脱敏或越权暴露。
/// </summary>
public class SysProfileUserVo
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>部门ID</summary>
    public long? DeptId { get; set; }

    /// <summary>用户账号</summary>
    public string? UserName { get; set; }

    /// <summary>用户昵称</summary>
    public string? NickName { get; set; }

    /// <summary>用户类型</summary>
    public string? UserType { get; set; }

    /// <summary>用户邮箱</summary>
    public string? Email { get; set; }

    /// <summary>手机号码</summary>
    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（0男 1女 2未知）</summary>
    public string? Gender { get; set; }

    /// <summary>头像 OSS ID</summary>
    public long? Avatar { get; set; }

    /// <summary>头像地址（翻译回填）</summary>
    [Translation(TranslationType.OssIdToUrl, Mapper = nameof(Avatar))]
    public string? AvatarUrl { get; set; }

    /// <summary>最后登录IP</summary>
    public string? LoginIp { get; set; }

    /// <summary>最后登录时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? LoginDate { get; set; }

    /// <summary>部门名（翻译回填）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }
}

/// <summary>个人中心返回（对应源 ProfileVo：user + roleGroup + postGroup）</summary>
public class SysProfileVo
{
    /// <summary>用户信息</summary>
    public SysProfileUserVo? User { get; set; }

    /// <summary>所属角色组（角色名逗号拼接）</summary>
    public string? RoleGroup { get; set; }

    /// <summary>所属岗位组（岗位名逗号拼接）</summary>
    public string? PostGroup { get; set; }
}

/// <summary>
/// 用户导出模型（对应源 SysUserExportVo）：部门名/负责人名在读模型中联表回填，
/// 性别/账号状态按字典转标签输出。
/// </summary>
public class SysUserExportVo
{
    /// <summary>用户序号</summary>
    [ExcelColumn("用户序号", Order = 1)]
    public long UserId { get; set; }

    /// <summary>用户账号</summary>
    [ExcelColumn("用户账号", Order = 2)]
    public string? UserName { get; set; }

    /// <summary>部门名称</summary>
    [ExcelColumn("部门名称", Order = 3)]
    public string? DeptName { get; set; }

    /// <summary>用户昵称</summary>
    [ExcelColumn("用户昵称", Order = 4)]
    public string? NickName { get; set; }

    /// <summary>用户邮箱</summary>
    [ExcelColumn("用户邮箱", Order = 5)]
    public string? Email { get; set; }

    /// <summary>手机号码</summary>
    [ExcelColumn("手机号码", Order = 6)]
    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（字典 sys_user_gender）</summary>
    [ExcelColumn("用户性别", Order = 7, DictType = "sys_user_gender")]
    public string? Gender { get; set; }

    /// <summary>账号状态（字典 sys_normal_disable）</summary>
    [ExcelColumn("账号状态", Order = 8, DictType = "sys_normal_disable")]
    public string? Status { get; set; }

    /// <summary>最后登录IP</summary>
    [ExcelColumn("最后登录IP", Order = 9)]
    public string? LoginIp { get; set; }

    /// <summary>最后登录时间</summary>
    [ExcelColumn("最后登录时间", Order = 10)]
    public DateTime? LoginDate { get; set; }

    /// <summary>部门负责人</summary>
    [ExcelColumn("部门负责人", Order = 11)]
    public string? LeaderName { get; set; }
}

/// <summary>
/// 用户导入模型（对应源 SysUserImportVo）：部门按名称录入（源 DeptExcelConverter），
/// 性别/账号状态按字典标签录入，导入时反查为值。
/// </summary>
public class SysUserImportVo
{
    /// <summary>部门名称</summary>
    [ExcelColumn("部门名称", Order = 1)]
    public string? DeptName { get; set; }

    /// <summary>用户账号</summary>
    [ExcelColumn("用户账号", Order = 2, Required = true)]
    public string? UserName { get; set; }

    /// <summary>用户昵称</summary>
    [ExcelColumn("用户昵称", Order = 3, Required = true)]
    public string? NickName { get; set; }

    /// <summary>用户邮箱</summary>
    [ExcelColumn("用户邮箱", Order = 4)]
    public string? Email { get; set; }

    /// <summary>手机号码</summary>
    [ExcelColumn("手机号码", Order = 5)]
    public string? PhoneNumber { get; set; }

    /// <summary>用户性别（字典标签，如 男/女/未知）</summary>
    [ExcelColumn("用户性别", Order = 6)]
    public string? Gender { get; set; }

    /// <summary>账号状态（字典标签，如 正常/停用）</summary>
    [ExcelColumn("账号状态", Order = 7)]
    public string? Status { get; set; }
}

/// <summary>个人改密入参（对应源 SysUserPasswordBo：oldPassword/newPassword 均必填）</summary>
public class SysUserPasswordBo
{
    /// <summary>旧密码</summary>
    public string? OldPassword { get; set; }

    /// <summary>新密码</summary>
    public string? NewPassword { get; set; }
}

/// <summary>
/// 用户详情返回（对应源 SysUserInfoVo：user + roleIds + roles + postIds + posts）。
/// 用于 /system/user/{userId} 与 /system/user/authRole/{userId}。
/// </summary>
public class SysUserInfoVo
{
    /// <summary>用户信息</summary>
    public SysUserVo? User { get; set; }

    /// <summary>角色ID列表</summary>
    public List<long>? RoleIds { get; set; }

    /// <summary>角色列表（flag 标记是否已拥有）</summary>
    public List<SysRoleVo>? Roles { get; set; }

    /// <summary>岗位ID列表</summary>
    public List<long>? PostIds { get; set; }

    /// <summary>岗位列表</summary>
    public List<SysPostVo>? Posts { get; set; }
}
