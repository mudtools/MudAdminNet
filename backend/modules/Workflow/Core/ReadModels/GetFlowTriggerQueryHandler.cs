using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>流程触发器详情 Handler（密钥不回显）</summary>
public sealed class GetFlowTriggerQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowTriggerQuery, FlowTriggerVo?>
{
    public async ValueTask<FlowTriggerVo?> Handle(GetFlowTriggerQuery query, CancellationToken cancellationToken)
    {
        var vo = await fsql.Select<FlowTrigger>()
            .Where(a => a.Id == query.Id)
            .FirstAsync(a => new FlowTriggerVo
            {
                Id = a.Id,
                Code = a.Code,
                Name = a.Name,
                SourceType = a.SourceType,
                EventKey = a.EventKey,
                Filter = a.Filter,
                DefinitionId = a.DefinitionId,
                VersionPolicy = a.VersionPolicy,
                DefinitionVersion = a.DefinitionVersion,
                InputMapping = a.InputMapping,
                DedupeKey = a.DedupeKey,
                HasWebhookSecret = a.WebhookSecret != null && a.WebhookSecret != "",
                TimerCron = a.TimerCron,
                TimerTimezone = a.TimerTimezone,
                NextFireAt = a.NextFireAt,
                Enabled = a.Enabled,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);
        if (vo is not null)
        {
            await GetFlowTriggerPageQueryHandler.FillFlowNamesAsync(fsql, [vo], cancellationToken);
        }
        return vo;
    }
}
