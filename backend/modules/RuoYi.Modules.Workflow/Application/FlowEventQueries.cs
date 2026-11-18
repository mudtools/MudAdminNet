using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>事件等待分页（flow_event_wait 查询）</summary>
public sealed record GetFlowEventWaitPageQuery(PageQuery Page, long? InstanceId, string? EventType, string? Status)
    : IQuery<PageResult<FlowEventWaitVo>>;
