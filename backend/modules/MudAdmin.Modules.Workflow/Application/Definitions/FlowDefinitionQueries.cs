using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 流程定义分页（对应源 GET /workflow/definition/list 与 /unPublishList）：
/// 已发布列表固定 is_publish=1；未发布列表固定 is_publish in (0,9)；分类筛选按祖先链展开子分类。
/// </summary>
public sealed record GetFlowDefinitionPageQuery(
    PageQuery Page,
    string? FlowCode,
    string? FlowName,
    string? Category,
    bool UnpublishedOnly,
    string? Keyword) : IQuery<PageResult<FlowDefinitionVo>>;

/// <summary>流程定义详情（对应源 GET /workflow/definition/{id}）</summary>
public sealed record GetFlowDefinitionQuery(long Id) : IQuery<FlowDefinitionVo?>;

/// <summary>同一 flowCode 的历史版本列表（前端"历史版本"下拉；源端由 warm-flow 提供）</summary>
public sealed record GetFlowDefinitionHistoryQuery(string FlowCode) : IQuery<IReadOnlyList<FlowDefinitionVo>>;

/// <summary>
/// 流程定义 JSON（对应源 GET /workflow/definition/xmlString/{id} 与 POST /exportDef/{id}）：
/// 内容为 DefJson（定义 + 节点 + skipList），导出时 isPublish 置空（源 exportJson）。
/// </summary>
public sealed record GetFlowDefinitionJsonQuery(long Id) : IQuery<string>;
