using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>启用中的连接器选项 Handler（设计器自动化动作引用）</summary>
public sealed class GetFlowConnectorOptionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowConnectorOptionsQuery, IReadOnlyList<FlowConnectorOptionVo>>
{
    public async ValueTask<IReadOnlyList<FlowConnectorOptionVo>> Handle(GetFlowConnectorOptionsQuery query,
        CancellationToken cancellationToken)
        => await fsql.Select<FlowConnector>()
            .Where(a => a.Enabled == 1)
            .OrderBy(a => a.Name)
            .ToListAsync(a => new FlowConnectorOptionVo
            {
                Code = a.Code,
                Name = a.Name,
                Method = a.Method,
                BaseUrl = a.BaseUrl
            }, cancellationToken);
}
