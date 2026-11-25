using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Completion;

/// <summary>
/// 办理链第 1 步：加载任务/实例/定义/节点/跳转，校验挂起态与办理人权限。
/// 对应源 LiteFlow 办理链的「任务校验 + 上下文装配」组件。
/// </summary>
public sealed class CompletionLoadStep(
    IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions,
    ICurrentUser currentUser) : IWorkflowCompletionStep
{
    public int Order => 100;

    public async Task ExecuteAsync(WorkflowCompletionContext context, CancellationToken ct)
    {
        if (context.Request.TaskId is not { } taskId)
        {
            throw new DomainException("任务id不能为空");
        }

        context.Task = await runtime.GetTaskAsync(taskId, ct)
                       ?? throw new DomainException("任务不存在或已办理!");
        context.Instance = await runtime.GetInstanceAsync(context.Task.InstanceId, ct)
                           ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        context.Definition = await definitions.GetAsync(context.Instance.DefinitionId, ct)
                             ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        context.Nodes = await definitions.GetNodesAsync(context.Definition.Id, ct);
        context.Skips = await definitions.GetSkipsAsync(context.Definition.Id, ct);

        if (!WorkflowInstanceState.CanRun(context.Instance.FlowStatus))
        {
            throw new DomainException(WorkflowMessages.InstanceFinished);
        }
        if (context.Instance.ActivityStatus == WorkflowActivityStatus.Suspended)
        {
            throw new DomainException("流程已挂起，暂不能办理!");
        }

        var userId = currentUser.UserId ?? throw new NotLoginException();
        var users = await runtime.GetTaskUsersAsync([taskId], ct);
        if (!users.Any(user => user.UserId == userId))
        {
            // 非办理人是权限拒绝（403），与 WorkflowTaskMutationService/存取守卫同口径
            throw new NotPermissionException("当前用户不是该任务的办理人!");
        }

        context.UserId = userId;
        context.Reject = string.Equals(context.Request.SkipType, WorkflowSkipType.Reject,
            StringComparison.OrdinalIgnoreCase);
        context.SkipType = context.Reject ? WorkflowSkipType.Reject : WorkflowSkipType.Pass;
    }
}
