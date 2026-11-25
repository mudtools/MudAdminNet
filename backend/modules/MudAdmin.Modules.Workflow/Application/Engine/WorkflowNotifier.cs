using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 运行期通知协作者：业务状态回写、待办站内信、退回结果消息与抄送。
/// 从 <c>WorkflowEngine</c> 抽出后，状态回写只有一条实现，任何推进路径都必须经本类，
/// 避免"某个分支忘了通知"这类散落在 3,600 行里的隐性缺陷。
/// </summary>
public sealed class WorkflowNotifier(
    IFlowEngineRepository runtime,
    IEnumerable<IBusinessStatusSink> statusSinks,
    IMessageService messages,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    /// <summary>实例状态写入后同步广播给业务模块（sink 异常会中断当前事务，实现方须幂等）。</summary>
    public async Task NotifyBusinessStatusAsync(FlowInstance instance, CancellationToken ct)
    {
        var change = new BusinessStatusChange(
            instance.Id,
            instance.DefinitionId,
            instance.DefinitionVersion,
            instance.BusinessId,
            instance.FlowStatus,
            instance.NodeCode,
            instance.NodeName,
            instance.ActivityStatus,
            currentUser.UserId);
        foreach (var sink in statusSinks)
        {
            await sink.OnStatusChangedAsync(change, ct);
        }
    }

    /// <summary>
    /// 退回申请人的结果消息：待办列表可见（W-01）之外再给发起人一条站内信，
    /// 通知方式沿用办理入参的 messageType（前端默认勾选站内信）。
    /// </summary>
    public async Task NotifyBackToApplyAsync(FlowInstance instance, FlowDefinition definition, FlowCompleteBo bo,
        CancellationToken ct)
    {
        if (instance.CreateBy is not { } initiator || initiator <= 0)
        {
            return;
        }
        if (bo.MessageType is not { Count: > 0 }
            || !bo.MessageType.Contains(WorkflowConstants.MessageTypeSystem))
        {
            return;
        }

        var message = string.IsNullOrWhiteSpace(bo.Notice)
            ? $"您的【{definition.FlowName}】单据已被退回，请修改后重新提交。"
            : bo.Notice;
        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow, message, null,
            WorkflowConstants.TaskWaitingPath);
        await messages.PublishMessageAsync([initiator], payload, ct);
    }

    /// <summary>
    /// 待办站内信通知（源 WorkflowTaskMessageEvent → FlwCommonService.sendMessage）：
    /// 仅处理站内信通道（messageType 含 "1"；邮件/短信属平台 P3 能力，未接入时忽略而不是误报），
    /// 接收人为本次新生成的待办办理人；内容优先取通知文本，否则用默认模板。
    /// </summary>
    internal async Task NotifyNextHandlersAsync(FlowInstance instance, FlowDefinition definition,
        NextTaskPlan plan, FlowCompleteBo bo, CancellationToken ct)
    {
        if (bo.MessageType is not { Count: > 0 }
            || !bo.MessageType.Contains(WorkflowConstants.MessageTypeSystem))
        {
            return;
        }

        // 顺签节点只催当前持办人：队列里排队的用户还没拿到待办权限
        var receivers = plan.Tasks
            .SelectMany(task =>
            {
                var ids = plan.Approvers.GetValueOrDefault(task.Id) ?? [];
                return plan.SequenceTasks.Contains(task.Id) ? ids.Take(1) : ids;
            })
            .Distinct()
            .ToArray();
        if (receivers.Length == 0)
        {
            return;
        }

        var message = string.IsNullOrWhiteSpace(bo.Notice)
            ? $"有新的【{definition.FlowName}】单据已经提交至您，请您及时处理。"
            : bo.Notice;
        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow, message, null,
            WorkflowConstants.TaskWaitingPath);
        await messages.PublishMessageAsync(receivers, payload, ct);
    }

    /// <summary>办理时追加抄送：写历史任务行（flow_his_task）与接收行（flow_cc），再发站内信。</summary>
    public async Task AddCopyRecordsAsync(FlowTask task, IReadOnlyList<FlowCopyUserBo>? copyUsers,
        CancellationToken ct)
    {
        var users = (copyUsers ?? [])
            .Select(item => item.UserId?.Trim())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct()
            .ToArray();
        if (users.Length == 0)
        {
            return;
        }

        var names = string.Join('、', copyUsers!
            .Where(item => !string.IsNullOrWhiteSpace(item.UserId))
            .Select(item => item.NickName ?? item.UserName ?? item.UserId)
            .Distinct());
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var copyHis = new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            Approver = currentUser.UserId?.ToString(CultureInfo.CurrentCulture),
            CooperateType = "none",
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Copy,
            Message = $"【抄送给】{names}",
            Collaborator = string.Join(',', users),
            CreateTime = now,
            UpdateTime = now
        };
        await runtime.AddHisTasksAsync([copyHis], ct);

        var receivers = users
            .Select(userId => long.TryParse(userId, out var parsed) ? parsed : 0L)
            .Where(userId => userId > 0)
            .Distinct()
            .ToArray();
        await runtime.AddCcsAsync(receivers
            .Select(userId => new FlowCc
            {
                InstanceId = task.InstanceId,
                HisTaskId = copyHis.Id,
                UserId = userId,
                CreateTime = now
            })
            .ToList(), ct);

        if (receivers.Length == 0)
        {
            return;
        }

        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow,
            "您收到一条新的流程抄送，请及时查看。", null, WorkflowConstants.TaskCopyPath);
        await messages.PublishMessageAsync(receivers, payload, ct);
    }
}
