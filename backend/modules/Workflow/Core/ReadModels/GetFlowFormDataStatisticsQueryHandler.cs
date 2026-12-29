using FreeSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 单据统计 Handler：总数 + 七个流程状态的可见单据数；
/// 每个状态以实例 EXISTS 子查询计数，避免把投影全量拉回内存。
/// </summary>
public sealed class GetFlowFormDataStatisticsQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetFlowFormDataStatisticsQuery, FlowFormDataStatisticsVo>
{
    private static readonly string[] AllStatuses =
    [
        WorkflowStatus.Draft,
        WorkflowStatus.Waiting,
        WorkflowStatus.Back,
        WorkflowStatus.Cancel,
        WorkflowStatus.Finish,
        WorkflowStatus.Invalid,
        WorkflowStatus.Termination
    ];

    public async ValueTask<FlowFormDataStatisticsVo> Handle(GetFlowFormDataStatisticsQuery query,
        CancellationToken cancellationToken)
    {
        // ISelect 的 Where 会累加条件：每个状态用独立查询，避免前一个状态条件残留
        async Task<ISelect<FlowFormData>> ScopedSelectAsync()
        {
            var scoped = fsql.Select<FlowFormData>();
            if (query.FormId is { } formId)
            {
                scoped = scoped.Where(a => a.FormId == formId);
            }
            return await WorkflowParticipantGuard.ScopeFormDataAsync(fsql, scoped, currentUser, dataScope,
                "workflow:form:data:list", cancellationToken);
        }

        var result = new FlowFormDataStatisticsVo
        {
            Total = await (await ScopedSelectAsync()).CountAsync(cancellationToken)
        };
        foreach (var status in AllStatuses)
        {
            var select = await ScopedSelectAsync();
            result.Statuses.Add(new FlowFormDataStatusCountVo
            {
                Status = status,
                Count = await select.Where(a => fsql.Select<FlowInstance>()
                    .Where(instance => instance.Id == a.InstanceId
                                       && instance.FlowStatus == status
                                       && (instance.DelFlag == null || instance.DelFlag != "1"))
                    .Any()).CountAsync(cancellationToken)
            });
        }
        return result;
    }
}
