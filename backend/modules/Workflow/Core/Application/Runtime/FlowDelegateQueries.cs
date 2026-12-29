using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>委托代理分页（keyword 匹配备注；enabled/scopeType/delegatorId/delegateId 精确）</summary>
public sealed record GetFlowDelegatePageQuery(
    PageQuery Page,
    int? Enabled,
    string? ScopeType,
    long? DelegatorId,
    long? DelegateId,
    string? Keyword) : IQuery<PageResult<FlowDelegateVo>>;

/// <summary>委托代理详情</summary>
public sealed record GetFlowDelegateQuery(long Id) : IQuery<FlowDelegateVo?>;
