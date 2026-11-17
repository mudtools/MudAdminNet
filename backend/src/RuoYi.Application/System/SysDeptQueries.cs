using RuoYi.Api.Contracts.Dtos.System;

namespace RuoYi.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysDeptQueryHandlers.cs —— 允许 FreeSql ISelect→DTO 直出。

/// <summary>
/// 查询部门列表（对应源 GET /system/dept/list；源端不分页，返回扁平列表，
/// 排序 ancestors/parentId/orderNum/deptId 升序，数据权限按 dept_id 过滤）。
/// </summary>
public sealed record GetSysDeptListQuery(
    long? DeptId,
    long? ParentId,
    string? DeptName,
    string? DeptCategory,
    string? Status,
    long? BelongDeptId,
    DateTime? BeginTime,
    DateTime? EndTime) : IQuery<IReadOnlyList<SysDeptVo>>;

/// <summary>查询部门列表（排除指定节点及其后代，对应源 GET /system/dept/list/exclude/{deptId}）</summary>
public sealed record GetSysDeptExcludeChildQuery(long DeptId) : IQuery<IReadOnlyList<SysDeptVo>>;

/// <summary>部门详情（对应源 GET /system/dept/{deptId}；含 parentName 回填）</summary>
public sealed record GetSysDeptQuery(long DeptId) : IQuery<SysDeptVo?>;

/// <summary>部门下拉选择（对应源 GET /system/dept/optionselect：仅正常状态，按祖级/排序升序）</summary>
public sealed record GetSysDeptOptionsQuery(long[]? DeptIds) : IQuery<IReadOnlyList<SysDeptVo>>;

/// <summary>
/// 部门下拉树（对应源 GET /system/post|user|role/deptTree → selectDeptTreeList）：
/// 先按条件查列表，再按 parentId 构建多根树，节点字段 id/parentId/label/weight/children，停用节点 extra.disabled=true。
/// </summary>
public sealed record GetSysDeptTreeQuery(
    long? DeptId,
    long? ParentId,
    string? DeptName,
    string? DeptCategory,
    string? Status,
    long? BelongDeptId) : IQuery<IReadOnlyList<SysDeptTreeVo>>;
