using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.AI;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 按业务单号精确匹配当前用户待办（候选）：
/// 复用待办分页的可见性口径（实例数据范围 + 本人办理人 + 运行态），只投影候选摘要。
/// </summary>
public sealed class GetWorkflowPendingTaskCandidatesQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetWorkflowPendingTaskCandidatesQuery, IReadOnlyList<WorkflowTaskCandidateDto>>
{
    public async ValueTask<IReadOnlyList<WorkflowTaskCandidateDto>> Handle(
        GetWorkflowPendingTaskCandidatesQuery query, CancellationToken cancellationToken)
    {
        var visibleInstanceIds = await WorkflowParticipantGuard.ScopeIdsAsync(fsql, currentUser, dataScope,
            "workflow:task:list", cancellationToken);
        var myTaskIds = await GetFlowTaskWaitPageQueryHandler.LoadMyTaskIdsAsync(fsql, currentUser.UserId,
            cancellationToken);
        if (myTaskIds.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<FlowTask, FlowDefinition, FlowInstance>()
            .LeftJoin((task, definition, instance) => definition.Id == task.DefinitionId)
            .LeftJoin((task, definition, instance) => instance.Id == task.InstanceId)
            .Where((task, definition, instance) =>
                (task.DelFlag == null || task.DelFlag != "1")
                && task.NodeType == WorkflowNodeType.Between
                && visibleInstanceIds.Contains(instance.Id)
                && myTaskIds.Contains(task.Id)
                && WorkflowStatus.Running.Contains(instance.FlowStatus)
                && instance.BusinessId == query.BusinessId)
            .OrderByDescending((task, definition, instance) => task.CreateTime)
            .ToListAsync((task, definition, instance) => new
            {
                task.Id,
                definition.FlowName,
                task.NodeName,
                instance.BusinessTitle
            }, cancellationToken);

        return rows
            .Select(row => new WorkflowTaskCandidateDto(row.Id, row.FlowName, row.NodeName, row.BusinessTitle))
            .ToList();
    }
}
