using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 事件等待记录分页（对应源 GET /workflow/eventWait/list）：
/// 状态/事件类型多选取「或」，条件之间取「且」；事件类型留空时按 timerOnly 限定定时类事件。
/// </summary>
public sealed record GetFlowEventWaitListQuery(PageQuery Page, FlowEventWaitBo Filter)
    : IQuery<PageResult<FlowEventWaitVo>>;

/// <summary>按同一组筛选条件统计各状态等待记录数量（对应源 GET /workflow/eventWait/summary）</summary>
public sealed record GetFlowEventWaitSummaryQuery(FlowEventWaitBo Filter)
    : IQuery<IReadOnlyDictionary<string, long>>;

/// <summary>事件等待记录详情（对应源 GET /workflow/eventWait/{id}）</summary>
public sealed record GetFlowEventWaitDetailQuery(long Id) : IQuery<FlowEventWaitVo?>;

/// <summary>兼容旧端点：实例维度的等待记录分页</summary>
public sealed record GetFlowEventWaitPageQuery(PageQuery Page, long? InstanceId, string? EventType, string? Status,
    string? Keyword) : IQuery<PageResult<FlowEventWaitVo>>;
