using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

// 读侧（方案 B）：查询实现位于模块 ReadModels（FreeSql ISelect → DTO 直出），应用层只保留 Query 定义。

/// <summary>流程分类列表（源端不分页，返回扁平列表）</summary>
public sealed record GetFlowCategoryListQuery(long? CategoryId, long? ParentId, string? CategoryName, string? Keyword)
    : IQuery<IReadOnlyList<FlowCategoryVo>>;

/// <summary>流程分类详情（含 parentName 回填）</summary>
public sealed record GetFlowCategoryQuery(long CategoryId) : IQuery<FlowCategoryVo?>;

/// <summary>流程分类树（父节点不在结果集的节点作为根）</summary>
public sealed record GetFlowCategoryTreeQuery(long? CategoryId, long? ParentId, string? CategoryName)
    : IQuery<IReadOnlyList<FlowCategoryTreeVo>>;

/// <summary>流程分类导出（复用列表筛选条件）</summary>
public sealed record GetFlowCategoryExportQuery(long? CategoryId, long? ParentId, string? CategoryName, string? Keyword)
    : IQuery<IReadOnlyList<FlowCategoryVo>>;
