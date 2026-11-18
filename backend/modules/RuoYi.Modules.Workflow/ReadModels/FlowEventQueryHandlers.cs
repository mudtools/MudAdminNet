using RuoYi.Api.Contracts.Querying;
using RuoYi.Infrastructure.ReadModels;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.ReadModels;

/// <summary>事件等待分页 Handler（flow_event_wait：实例/事件类型/状态过滤，按 id 倒序）</summary>
public sealed class GetFlowEventWaitPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowEventWaitPageQuery, PageResult<FlowEventWaitVo>>
{
    public async ValueTask<PageResult<FlowEventWaitVo>> Handle(GetFlowEventWaitPageQuery query, CancellationToken ct)
    {
        var select = fsql.Select<FlowEventWait>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .WhereIf(query.InstanceId.HasValue, a => a.InstanceId == query.InstanceId!.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(query.EventType), a => a.EventType == query.EventType)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(ct);

        select = select.OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowEventWait>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowEventWaitVo
            {
                Id = a.Id,
                DefinitionId = a.DefinitionId,
                InstanceId = a.InstanceId,
                NodeCode = a.NodeCode,
                EventType = a.EventType,
                EventName = a.EventName,
                AttachedTaskId = a.AttachedTaskId,
                TriggerType = a.TriggerType,
                TriggerInterval = a.TriggerInterval,
                NextTriggerAt = a.NextTriggerAt,
                RepeatCount = a.RepeatCount,
                MaxRepeatCount = a.MaxRepeatCount,
                Status = a.Status,
                Payload = a.Payload,
                LastError = a.LastError,
                CreateTime = a.CreateTime
            }, ct);

        return PageResult<FlowEventWaitVo>.Build(rows, total);
    }
}
