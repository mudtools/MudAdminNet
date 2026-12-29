using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>
/// 办理前的轻量任务守卫：只读校验待办状态、实例运行/激活态与当前办理人。
/// 必须在取号、附件读取、公式计算等业务副作用之前调用；任务预留仍由引擎负责。
/// </summary>
public sealed class WorkflowTaskAccessGuard(IFlowEngineRepository runtime, ICurrentUser currentUser)
{
    public async Task<(FlowTask Task, FlowInstance Instance, long UserId)> EnsureAsync(
        long taskId, CancellationToken ct = default)
    {
        var task = await runtime.GetTaskAsync(taskId, ct)
                   ?? throw new DomainException("任务不存在或已办理!");
        if (task.FlowStatus != WorkflowTaskStatus.Pending)
        {
            throw new DomainException("任务不存在或已办理!");
        }
        var instance = await runtime.GetInstanceAsync(task.InstanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (!WorkflowInstanceState.CanRun(instance.FlowStatus))
        {
            throw new DomainException(WorkflowMessages.InstanceFinished);
        }
        if (instance.ActivityStatus == WorkflowActivityStatus.Suspended)
        {
            throw new DomainException("流程已挂起，暂不能办理!");
        }

        var userId = currentUser.UserId ?? throw new NotLoginException();
        var users = await runtime.GetTaskUsersAsync([taskId], ct);
        if (!users.Any(user => user.UserId == userId))
        {
            // 与办理主链口径一致：非办理人是权限拒绝（403），不是系统故障（500）
            throw new NotPermissionException("当前用户不是该任务的办理人!");
        }
        return (task, instance, userId);
    }
}
