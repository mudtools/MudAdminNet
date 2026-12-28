using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysPostQueryHandlers.cs —— 允许 FreeSql ISelect→DTO 直出。

/// <summary>
/// 分页查询岗位列表
/// postCode/postCategory/postName 模糊、status 等值、deptId 单部门、belongDeptId 部门树、创建时间区间。
/// </summary>
public sealed record GetSysPostPageQuery(
    PageQuery Page,
    string? PostCode,
    string? PostCategory,
    string? PostName,
    string? Status,
    long? DeptId,
    long? BelongDeptId,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<PageResult<SysPostVo>>;

/// <summary>岗位详情</summary>
public sealed record GetSysPostQuery(long PostId) : IQuery<SysPostVo?>;

/// <summary>
/// 岗位下拉选择
/// 指定 deptId 时返回该部门全部岗位；指定 postIds 时返回这些岗位；均未指定返回空列表（源端语义）。
/// </summary>
public sealed record GetSysPostOptionsQuery(long[]? PostIds, long? DeptId)
    : IQuery<IReadOnlyList<SysPostVo>>;

/// <summary>岗位导出</summary>
public sealed record GetSysPostExportQuery(string? PostCode, string? PostCategory, string? PostName,
    string? Status, long? DeptId, long? BelongDeptId, DateTime? BeginTime, DateTime? EndTime, string? Keyword)
    : IQuery<IReadOnlyList<SysPostVo>>;
