using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>触发器执行记录分页 Handler（按创建时间倒序；触发器删除后记录保留可查）</summary>
public sealed class GetFlowTriggerRecordPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowTriggerRecordPageQuery, PageResult<FlowTriggerRecordVo>>
{
    public async ValueTask<PageResult<FlowTriggerRecordVo>> Handle(GetFlowTriggerRecordPageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowTriggerRecord>()
            .Where(a => a.TriggerId == query.TriggerId)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowTriggerRecord>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowTriggerRecordVo
            {
                Id = a.Id,
                TriggerId = a.TriggerId,
                SourceType = a.SourceType,
                DedupeKey = a.DedupeKey,
                Status = a.Status,
                InstanceId = a.InstanceId,
                Error = a.Error,
                RetryCount = a.RetryCount,
                NextRetryAt = a.NextRetryAt,
                Payload = a.Payload,
                CreateTime = a.CreateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}
