using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

// 表单库读侧：列表/详情/字段元数据/已发布下拉/可发起流程；运行时表单读取仍在 /warm-flow/execute/*。

/// <summary>表单库分页（GET /workflow/form/list）</summary>
public sealed record GetFlowFormPageQuery(PageQuery Page, FlowFormQueryBo Query)
    : IQuery<PageResult<FlowFormVo>>;

/// <summary>表单详情（GET /workflow/form/{id}）</summary>
public sealed record GetFlowFormQuery(long Id) : IQuery<FlowFormVo?>;

/// <summary>表单字段元数据（GET /workflow/form/{id}/fields；设计器字段权限下拉来源）</summary>
public sealed record GetFlowFormFieldsQuery(long Id) : IQuery<IReadOnlyList<FlowFormFieldVo>>;

/// <summary>已发布表单（GET /workflow/form/published；设计器/选择场景）</summary>
public sealed record GetPublishedFlowFormQuery : IQuery<IReadOnlyList<FlowFormVo>>;

/// <summary>可发起的在线表单流程（GET /workflow/form/startable）</summary>
public sealed record GetStartableFormDefinitionsQuery : IQuery<IReadOnlyList<StartableDefinitionVo>>;
