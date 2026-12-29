using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 任务超时策略：提醒、超时转办、转办失败兜底、挂起。源 warm-flow 的定时任务处理器 + 审批人兜底。
/// <para>
/// 从 <c>WorkflowEngine</c> 抽出，只负责"超时到点该做什么"，返回是否需要调用方按"自动通过"继续推进；
/// 推进本身（关闭待办 → 下一节点 → 状态回写）仍由引擎编排，避免本类反向依赖推进核心。
/// </para>
/// <para><c>partial</c> 由嵌套 <c>Log</c> 的 <c>[LoggerMessage]</c> 源生成强制补分部声明（与本模块其它含日志的类型一致）。</para>
/// </summary>
public sealed partial class WorkflowTimeoutPolicy(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowAssigneeService assignees,
    WorkflowTaskWriter taskWriter,
    IMessageService messages,
    TimeProvider timeProvider,
    ILogger<WorkflowTimeoutPolicy> logger)
{
    /// <summary>提前提醒：向任务当前持办人发站内信（失败不影响流转，提醒行照常消耗）。</summary>
    public async Task RemindAsync(FlowTask task, FlowNode node, FlowInstance instance, CancellationToken ct)
    {
        var userIds = await taskWriter.GetTodoUserIdsAsync(task.Id, ct);
        if (userIds.Length == 0)
        {
            return;
        }

        var text = $"任务超时提醒：流程【{instance.BusinessId}】节点【{node.NodeName}】待办已接近处理时限，请尽快办理";
        await messages.PublishMessageAsync(userIds,
            PushPayload.Of(PushType.Message, PushSource.Workflow, text, null, WorkflowConstants.TaskWaitingPath), ct);
        Log.LogTimeoutRemind(logger, instance.Id, node.NodeCode, userIds.Length);
    }

    /// <summary>
    /// 最终行处理：按节点 timeoutAction 执行（transferTo 系统转办、失败走审批人兜底 / suspend 挂起实例）。
    /// </summary>
    /// <returns><c>true</c> 表示无需改派或挂起，调用方应按"超时自动通过"关闭待办并推进下一节点。</returns>
    public async Task<bool> ApplyAsync(FlowTask task, FlowInstance instance, FlowNode node, CancellationToken ct)
    {
        var plan = WorkflowNodeTimeout.ParsePlan(node);
        switch (plan?.Action ?? WorkflowTimeoutAction.AutoPass)
        {
            case WorkflowTimeoutAction.TransferTo:
                if (await TransferAsync(task, instance, node, plan!.TransferFlag!, ct))
                {
                    return false;
                }
                // 转办找人失败：按节点审批人兜底处理（静态人员改派 / 候选池留空 / 挂起实例）
                await ApplyFallbackAsync(task, instance, node, ct);
                return false;
            case WorkflowTimeoutAction.Suspend:
                await SuspendAsync(instance, task, node, $"任务超时挂起[{node.NodeName}]", ct);
                return false;
            default:
                return true;
        }
    }

    /// <summary>超时转办：按 transferTo 标识解析办理人并系统改派；找人失败返回 false（由调用方走兜底）。</summary>
    private async Task<bool> TransferAsync(FlowTask task, FlowInstance instance, FlowNode node, string flag,
        CancellationToken ct)
    {
        var variables = WorkflowVariables.ToMap(instance.Variable);
        var initiatorId = WorkflowVariables.ToUserId(variables.GetValueOrDefault(WorkflowConstants.Initiator))
                          ?? instance.CreateBy ?? 0;
        IReadOnlyList<long> users;
        try
        {
            users = await assignees.ResolveAsync(flag, initiatorId, variables, ct);
        }
        catch (DomainException ex)
        {
            Log.LogTimeoutTransferFailed(logger, task.Id, flag, ex.Message);
            return false;
        }

        if (users.Count == 0)
        {
            return false;
        }

        await SystemTransferAsync(task, instance, users, $"任务超时自动转办[{node.NodeName}]", ct);
        await messages.PublishMessageAsync(users,
            PushPayload.Of(PushType.Message, PushSource.Workflow,
                $"任务已超时转办给您：流程【{instance.BusinessId}】节点【{node.NodeName}】", null,
                WorkflowConstants.TaskWaitingPath), ct);
        if (logger.IsEnabled(LogLevel.Information))
        {
            var usersText = string.Join(',', users);
            Log.LogTimeoutTransfer(logger, task.Id, usersText);
        }
        return true;
    }

    /// <summary>
    /// 超时转办失败后的兜底（与审批人兜底同一套节点配置）：
    /// 静态人员 → 改派给指定人；候选池 → 清空办理人转为可认领；挂起 → 直接挂起实例；不兜底 → 保持原待办。
    /// </summary>
    private async Task ApplyFallbackAsync(FlowTask task, FlowInstance instance, FlowNode node, CancellationToken ct)
    {
        var fallback = WorkflowApproverFallback.Parse(node);
        switch (fallback.Mode)
        {
            case WorkflowFallbackMode.Static:
                var variables = WorkflowVariables.ToMap(instance.Variable);
                var initiatorId = WorkflowVariables.ToUserId(variables.GetValueOrDefault(WorkflowConstants.Initiator))
                                  ?? instance.CreateBy ?? 0;
                try
                {
                    var users = await assignees.ResolveAsync(fallback.Flag, initiatorId, variables, ct);
                    await SystemTransferAsync(task, instance, users, $"任务超时转办兜底[{node.NodeName}]", ct);
                    Log.LogTimeoutFallback(logger, task.Id, "static");
                    return;
                }
                catch (DomainException ex)
                {
                    Log.LogTimeoutTransferFailed(logger, task.Id, fallback.Flag ?? string.Empty, ex.Message);
                    return;
                }
            case WorkflowFallbackMode.Candidate:
                // 清空办理人转为候选池：流程监控「全部待办」显示认领按钮
                await runtime.DeleteTaskUsersAsync([task.Id], ct);
                task.ClaimedBy = null;
                task.PendingHandlers = null;
                task.ApproverSnapshot = null;
                await runtime.UpdateTaskAsync(task, ct);
                Log.LogTimeoutFallback(logger, task.Id, "candidate");
                return;
            case WorkflowFallbackMode.Suspend:
                await SuspendAsync(instance, task, node, "任务超时转办失败，按兜底配置挂起", ct);
                Log.LogTimeoutFallback(logger, task.Id, "suspend");
                return;
            default:
                Log.LogTimeoutFallback(logger, task.Id, "none");
                return;
        }
    }

    /// <summary>超时挂起：实例置挂起并通知发起人与持办人（后续定时/消息事件自动顺延）。</summary>
    private async Task SuspendAsync(FlowInstance instance, FlowTask task, FlowNode node, string reason,
        CancellationToken ct)
    {
        instance.SetActivityStatus(WorkflowActivityStatus.Suspended);
        await runtime.UpdateInstanceAsync(instance, ct);

        var userIds = await taskWriter.GetTodoUserIdsAsync(task.Id, ct);
        if (instance.CreateBy is { } creator && !userIds.Contains(creator))
        {
            userIds = [.. userIds, creator];
        }
        if (userIds.Length > 0)
        {
            await messages.PublishMessageAsync(userIds,
                PushPayload.Of(PushType.Message, PushSource.Workflow,
                    $"流程【{instance.BusinessId}】节点【{node.NodeName}】{reason}，请管理员处理后激活", null,
                    WorkflowConstants.TaskWaitingPath), ct);
        }
        Log.LogTimeoutSuspend(logger, instance.Id, node.NodeCode);
    }

    /// <summary>系统改派（超时转办无登录用户）：重建审批人权限并写转办留痕。</summary>
    private async Task SystemTransferAsync(FlowTask task, FlowInstance instance, IReadOnlyList<long> userIds,
        string reason, CancellationToken ct)
    {
        var node = (await definitions.GetNodesAsync(task.DefinitionId, ct))
            .FirstOrDefault(item => item.NodeCode == task.NodeCode);
        var sequence = WorkflowCooperate.IsSequence(node?.NodeRatio);
        task.ClaimedBy = null;
        task.ApproverSnapshot = WorkflowTaskSequence.Serialize(userIds);
        task.PendingHandlers = sequence && userIds.Count > 1
            ? WorkflowTaskSequence.Serialize(userIds.Skip(1))
            : null;
        await runtime.UpdateTaskAsync(task, ct);
        await runtime.DeleteTaskUsersAsync([task.Id], ct);
        await runtime.AddTaskUsersAsync((sequence && userIds.Count > 1
            ? userIds.Take(1)
            : userIds).Select(id => WorkflowTaskWriter.NewUser(task.Id, id)).ToList(), ct);
        await runtime.AddHisTasksAsync([new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            TargetNodeCode = task.NodeCode,
            TargetNodeName = task.NodeName,
            Approver = "system",
            CooperateType = "transfer",
            Collaborator = string.Join(',', userIds),
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Approval,
            FormBinding = task.FormBinding,
            ApproverSnapshot = task.ApproverSnapshot,
            Message = reason,
            Variable = instance.Variable,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }], ct);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "任务超时提醒：instanceId={InstanceId} nodeCode={NodeCode} 已提醒 {Count} 人")]
        public static partial void LogTimeoutRemind(ILogger logger, long instanceId, string nodeCode, int count);

        [LoggerMessage(Level = LogLevel.Information, Message = "任务超时转办：taskId={TaskId} 转给 {Users}")]
        public static partial void LogTimeoutTransfer(ILogger logger, long taskId, string users);

        [LoggerMessage(Level = LogLevel.Warning, Message = "任务超时转办找人失败：taskId={TaskId} flag={Flag} 原因={Reason}")]
        public static partial void LogTimeoutTransferFailed(ILogger logger, long taskId, string flag, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "任务超时兜底处理：taskId={TaskId} mode={Mode}")]
        public static partial void LogTimeoutFallback(ILogger logger, long taskId, string mode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "任务超时挂起实例：instanceId={InstanceId} nodeCode={NodeCode}")]
        public static partial void LogTimeoutSuspend(ILogger logger, long instanceId, string nodeCode);
    }
}
