using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>任务办理人 Handler（源 currentTaskAllUser：flow_task_user 关联 id → 用户昵称）</summary>
public sealed class GetCurrentTaskUsersQueryHandler(
    IFreeSql fsql, ISystemDirectory directory, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetCurrentTaskUsersQuery, IReadOnlyList<WorkflowTaskUserVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowTaskUserVo>> Handle(GetCurrentTaskUsersQuery query,
        CancellationToken cancellationToken)
    {
        await WorkflowParticipantGuard.LoadVisibleTaskAsync(fsql, currentUser, dataScope, query.TaskId,
            cancellationToken);
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == query.TaskId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(cancellationToken);

        var ids = users.Select(user => user.UserId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var names = await directory.GetUserNamesAsync(ids, cancellationToken);
        return ids.Select(id => new WorkflowTaskUserVo
        {
            UserId = id,
            NickName = names.GetValueOrDefault(id)
        }).ToList();
    }
}
