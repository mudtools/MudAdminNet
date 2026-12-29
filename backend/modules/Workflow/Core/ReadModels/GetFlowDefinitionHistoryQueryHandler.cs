using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>同一 flowCode 的历史版本 Handler（前端"历史版本"下拉，创建时间倒序）</summary>
public sealed class GetFlowDefinitionHistoryQueryHandler(IFreeSql fsql,
    ILogger<GetFlowDefinitionHistoryQueryHandler> logger)
    : IQueryHandler<GetFlowDefinitionHistoryQuery, IReadOnlyList<FlowDefinitionVo>>
{
    public async ValueTask<IReadOnlyList<FlowDefinitionVo>> Handle(GetFlowDefinitionHistoryQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await FlowDefinitionProjection.Alive(fsql)
            .Where(a => a.FlowCode == query.FlowCode)
            .OrderByDescending(a => a.CreateTime)
            .ToListAsync(cancellationToken);
        var bindings = await FlowDefinitionProjection.LoadDefaultBindingsAsync(fsql,
            rows.Select(row => row.Id).ToList(), logger, cancellationToken);
        return rows.Select(row => FlowDefinitionProjection.Map(row, bindings.GetValueOrDefault(row.Id))).ToList();
    }
}
