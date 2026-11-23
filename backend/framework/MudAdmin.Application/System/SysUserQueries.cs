using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysUserQueryHandlers.cs。

/// <summary>
/// 分页查询用户列表（对应源 GET /system/user/list）：
/// userId 等值、userIds 集合、userName/nickName/phoneNumber 模糊、status 等值、deptId 部门树、创建时间区间、
/// excludeUserIds 排除；默认 user_id 升序；数据权限 dept_id + create_by。
/// </summary>
public sealed record GetSysUserPageQuery(
    PageQuery Page,
    long? UserId,
    string? UserIds,
    string? UserName,
    string? NickName,
    string? Status,
    string? PhoneNumber,
    string? ExcludeUserIds,
    long? DeptId,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<PageResult<SysUserVo>>;

/// <summary>
/// 用户详情（对应源 GET /system/user/{userId}）：用户 + 角色ID + 正常角色列表 + 岗位（按用户部门）+ 岗位ID。
/// 含数据范围校验。
/// </summary>
public sealed record GetSysUserQuery(long UserId) : IQuery<SysUserInfoVo>;

/// <summary>用户下拉选择（对应源 GET /system/user/optionselect：仅正常状态）</summary>
public sealed record GetSysUserOptionsQuery(long[]? UserIds, long? DeptId) : IQuery<IReadOnlyList<SysUserVo>>;

/// <summary>按部门查询用户（对应源 GET /system/user/list/dept/{deptId}）</summary>
public sealed record GetSysUserListByDeptQuery(long DeptId) : IQuery<IReadOnlyList<SysUserVo>>;

/// <summary>用户授权角色回显（对应源 GET /system/user/authRole/{userId}：user + 带 flag 的角色列表）</summary>
public sealed record GetSysUserAuthRoleQuery(long UserId) : IQuery<SysUserInfoVo>;

/// <summary>角色已分配用户列表（对应源 GET /system/role/authUser/allocatedList）</summary>
public sealed record GetSysUserAllocatedPageQuery(
    PageQuery Page,
    string? UserName,
    string? Status,
    string? PhoneNumber,
    long? RoleId,
    string? Keyword) : IQuery<PageResult<SysUserVo>>;

/// <summary>角色未分配用户列表（对应源 GET /system/role/authUser/unallocatedList）</summary>
public sealed record GetSysUserUnallocatedPageQuery(
    PageQuery Page,
    string? UserName,
    string? Status,
    string? PhoneNumber,
    long? RoleId,
    string? Keyword) : IQuery<PageResult<SysUserVo>>;

/// <summary>个人中心信息（对应源 GET /system/user/profile：user + roleGroup + postGroup）</summary>
public sealed record GetSysUserProfileQuery : IQuery<SysProfileVo>;

/// <summary>用户列表筛选条件（分页与导出共用，字段与源 SysUserBo 查询条件一致）</summary>
public sealed record SysUserFilter(
    long? UserId,
    string? UserIds,
    string? UserName,
    string? NickName,
    string? Status,
    string? PhoneNumber,
    string? ExcludeUserIds,
    long? DeptId,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword);

/// <summary>用户导出（对应源 selectUserExportList：忽略分页，联表补部门名与部门负责人）</summary>
public sealed record GetSysUserExportQuery(SysUserFilter Filter) : IQuery<IReadOnlyList<SysUserExportVo>>;
