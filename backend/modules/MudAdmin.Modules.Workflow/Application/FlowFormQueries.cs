using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 表单库读侧：列表/详情/字段元数据/已发布下拉/可发起流程；运行时表单读取仍在 /warm-flow/execute/*。

/// <summary>表单库分页（GET /workflow/form/list）</summary>
public sealed record GetFlowFormPageQuery(PageQuery Page, FlowFormQueryBo Query)
    : IQuery<PageResult<FlowFormVo>>;

/// <summary>表单详情（GET /workflow/form/{id}）</summary>
public sealed record GetFlowFormQuery(long Id) : IQuery<FlowFormVo?>;

/// <summary>表单字段元数据（GET /workflow/form/{id}/fields；设计器字段权限下拉来源）</summary>
public sealed record GetFlowFormFieldsQuery(long Id) : IQuery<IReadOnlyList<FlowFormFieldVo>>;

/// <summary>表单引用清单（GET /workflow/form/{id}/references；失效/删除前展示与后端同口径）</summary>
public sealed record GetFlowFormReferencesQuery(long Id) : IQuery<FlowFormReferencesVo>;

/// <summary>表单版本历史（GET /workflow/form/{id}/versions；同编码全部版本，按更新时间倒序）</summary>
public sealed record GetFlowFormVersionHistoryQuery(long Id) : IQuery<IReadOnlyList<FlowFormVersionVo>>;

/// <summary>版本升级影响面预览（POST /workflow/form/{id}/upgrade/preview）</summary>
public sealed record GetFlowFormUpgradePreviewQuery(long Id) : IQuery<FlowFormUpgradePreviewVo>;

/// <summary>已发布表单（GET /workflow/form/published；设计器/选择场景）</summary>
public sealed record GetPublishedFlowFormQuery : IQuery<IReadOnlyList<FlowFormVo>>;

/// <summary>可发起的在线表单流程（GET /workflow/form/startable）</summary>
public sealed record GetStartableFormDefinitionsQuery : IQuery<IReadOnlyList<StartableDefinitionVo>>;

/// <summary>表单分类树（GET /workflow/form/category/tree；表单库左侧树/设计器/发起页分组）</summary>
public sealed record GetFlowFormCategoryTreeQuery : IQuery<IReadOnlyList<FlowCategoryTreeVo>>;
