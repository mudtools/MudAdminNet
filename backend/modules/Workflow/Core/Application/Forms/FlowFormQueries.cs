using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Forms;

// 表单库读侧：列表/详情/字段元数据/已发布下拉/可发起流程；运行时表单读取仍在 /workflow/designer/execute/*。

/// <summary>表单库分页（GET /workflow/form/list）</summary>
public sealed record GetFlowFormPageQuery(PageQuery Page, FlowFormQueryBo Query)
    : IQuery<PageResult<FlowFormVo>>;

/// <summary>表单详情（GET /workflow/form/{id}）</summary>
public sealed record GetFlowFormQuery(long Id) : IQuery<FlowFormVo?>;

/// <summary>表单字段元数据（GET /workflow/form/{id}/fields；可指定精确版本）</summary>
public sealed record GetFlowFormFieldsQuery(long Id, long? VersionId = null)
    : IQuery<IReadOnlyList<WorkflowFieldDescriptor>>;

/// <summary>精确表单版本内容（GET /workflow/form/{id}/version/{versionId}）</summary>
public sealed record GetFlowFormVersionDesignQuery(long FormId, long VersionId)
    : IQuery<WorkflowFormDesignVo>;

/// <summary>表单引用清单（GET /workflow/form/{id}/references；失效/删除前展示与后端同口径）</summary>
public sealed record GetFlowFormReferencesQuery(long Id) : IQuery<FlowFormReferencesVo>;

/// <summary>表单版本历史（GET /workflow/form/{id}/versions；同编码全部版本，按更新时间倒序）</summary>
public sealed record GetFlowFormVersionHistoryQuery(long Id) : IQuery<IReadOnlyList<FlowFormVersionVo>>;

/// <summary>已发布表单（GET /workflow/form/published；设计器/选择场景）</summary>
public sealed record GetPublishedFlowFormQuery : IQuery<IReadOnlyList<FlowFormVo>>;

/// <summary>可发起的在线表单流程（GET /workflow/form/startable）</summary>
public sealed record GetStartableFormDefinitionsQuery : IQuery<IReadOnlyList<StartableDefinitionVo>>;

/// <summary>按已发布定义读取发起表单（GET /workflow/form/startable/{definitionId}；内容为流程绑定的精确版本，并返回发起上下文）</summary>
public sealed record GetStartableDefinitionFormQuery(long DefinitionId) : IQuery<FlowFormVo>;

/// <summary>发起前流程预览（GET /workflow/form/startable/{definitionId}/preview；只读脱敏 DefJson）</summary>
public sealed record GetStartableFlowPreviewQuery(long DefinitionId) : IQuery<DefJson>;

/// <summary>表单分类树（GET /workflow/form/category/tree；表单库左侧树/设计器/发起页分组）</summary>
public sealed record GetFlowFormCategoryTreeQuery : IQuery<IReadOnlyList<FlowCategoryTreeVo>>;

/// <summary>已登记的远程数据源（GET /workflow/form/options；设计器下拉只显示 sourceKey）</summary>
public sealed record GetRemoteFormOptionSourcesQuery : IQuery<IReadOnlyList<RemoteOptionSourceInfo>>;

/// <summary>读取远程数据源选项（GET /workflow/form/options/{sourceKey}；只按登记键出网）</summary>
public sealed record GetRemoteFormOptionsQuery(string SourceKey,
    IReadOnlyDictionary<string, string>? Parameters) : IQuery<IReadOnlyList<RemoteOptionItem>>;
