using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 催办（对应源 FlwTaskServiceImpl.urgeTask → MessageService 发送站内消息）：
/// 取任务当前办理人（审批人/转办人/受托人），经契约端口 <see cref="IMessageService"/> 发布消息
/// （落库 sys_message + 跨节点推送），前端跳转待办页。
/// </summary>
public sealed class WorkflowUrgeService(IFlowEngineRepository repository, IMessageService messageService)
{
    /// <summary>催办；返回实际接收人数</summary>
    public async Task<int> UrgeAsync(IReadOnlyCollection<long> taskIds, string? message, CancellationToken ct)
    {
        var ids = taskIds as long[] ?? [.. taskIds];
        if (ids.Length == 0)
        {
            return 0;
        }

        var users = await repository.GetUsersAsync(ids, ct);
        var userIds = users
            .Where(user => user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer
                or WorkflowUserType.Depute)
            .Select(user => long.TryParse(user.ProcessedBy, out var id) ? id : 0L)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        if (userIds.Length == 0)
        {
            return 0;
        }

        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow,
            string.IsNullOrWhiteSpace(message) ? "单据审批提醒" : message, null,
            WorkflowConstants.TaskWaitingPath);
        await messageService.PublishMessageAsync(userIds, payload, ct);
        return userIds.Length;
    }
}
