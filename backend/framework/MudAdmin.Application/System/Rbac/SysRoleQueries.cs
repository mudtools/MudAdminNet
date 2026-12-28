using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysRoleQueryHandlers.cs。

/// <summary>
/// 分页查询角色列表
/// roleId 等值、roleName/roleKey 模糊、status 等值、创建时间区间；默认 role_sort、create_time 升序；
/// 数据权限 create_dept + create_by。
/// </summary>
public sealed record GetSysRolePageQuery(
    PageQuery Page,
    long? RoleId,
    string? RoleName,
    string? RoleKey,
    string? Status,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<PageResult<SysRoleVo>>;

/// <summary>角色详情（含数据范围校验）</summary>
public sealed record GetSysRoleQuery(long RoleId) : IQuery<SysRoleVo?>;

/// <summary>
/// 角色下拉选择
/// 仅正常状态、roleIds 可选；源端复用带数据权限的 selectRoleList。
/// </summary>
public sealed record GetSysRoleOptionsQuery(long[]? RoleIds) : IQuery<IReadOnlyList<SysRoleVo>>;

/// <summary>
/// 角色部门树
/// checkedKeys = 角色自定义数据权限部门（deptCheckStrictly 时剔除中间父节点），depts = 部门下拉树。
/// </summary>
public sealed record GetSysRoleDeptTreeQuery(long RoleId) : IQuery<SysRoleDeptTreeVo>;

/// <summary>角色导出（GET 筛选条件同列表）</summary>
public sealed record GetSysRoleExportQuery(long? RoleId, string? RoleName, string? RoleKey, string? Status,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<IReadOnlyList<SysRoleVo>>;
