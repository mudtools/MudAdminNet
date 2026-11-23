using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 读侧（方案 B）：查询实现位于模块 ReadModels（FreeSql ISelect → DTO 直出），应用层只保留 Query 定义。

/// <summary>流程分类列表（对应源 GET /workflow/category/list；源端不分页，返回扁平列表）</summary>
public sealed record GetFlowCategoryListQuery(long? CategoryId, long? ParentId, string? CategoryName, string? Keyword)
    : IQuery<IReadOnlyList<FlowCategoryVo>>;

/// <summary>流程分类详情（对应源 GET /workflow/category/{categoryId}；含 parentName 回填）</summary>
public sealed record GetFlowCategoryQuery(long CategoryId) : IQuery<FlowCategoryVo?>;

/// <summary>流程分类树（对应源 GET /workflow/category/categoryTree；父节点不在结果集的节点作为根）</summary>
public sealed record GetFlowCategoryTreeQuery(long? CategoryId, long? ParentId, string? CategoryName)
    : IQuery<IReadOnlyList<FlowCategoryTreeVo>>;

/// <summary>流程分类导出（对应源 POST /workflow/category/export；复用列表筛选条件）</summary>
public sealed record GetFlowCategoryExportQuery(long? CategoryId, long? ParentId, string? CategoryName, string? Keyword)
    : IQuery<IReadOnlyList<FlowCategoryVo>>;
