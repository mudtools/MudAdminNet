using Microsoft.Extensions.Logging;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Listeners;

/// <summary>
/// 内置全局监听器，只保留上游 WorkflowGlobalListener 的两条引擎语义：
/// start：把节点 ext 的自定义参数（VariablesEnum，key=value 逗号分隔）合并进流程变量；
/// assignment：按变量 <c>{pass|back}:{节点编码}</c> 改派下一节点办理人，pass 变量只消费一次，
/// 申请节点未指定办理人时回落到发起人。
/// 抄送/待办通知由引擎在办理落库阶段直接执行（<c>WorkflowEngine.AddCopyRecordsAsync</c> /
/// <c>NotifyNextHandlersAsync</c>）；业务状态回写经 <see cref="MudAdmin.Api.Contracts.Workflow.IBusinessStatusSink"/>。
/// </summary>
public sealed partial class MudAdminGlobalListener(ILogger<MudAdminGlobalListener> logger) : IWorkflowGlobalListener
{
    public Task OnStartAsync(WorkflowListenerContext context, CancellationToken ct)
    {
        if (context.Node is null)
        {
            return Task.CompletedTask;
        }

        foreach (var (key, value) in WorkflowNodeEventConfig.ReadVariables(context.Node.Ext))
        {
            context.Variables[key] = value;
        }
        return Task.CompletedTask;
    }

    public Task OnAssignmentAsync(WorkflowListenerContext context, CancellationToken ct)
    {
        var taskStatus = string.Equals(context.SkipType, WorkflowSkipType.Reject, StringComparison.OrdinalIgnoreCase)
            ? "back"
            : "pass";

        foreach (var task in context.NextTasks)
        {
            var nodeLabel = task.NodeName ?? task.NodeCode;
            var key = $"{taskStatus}:{task.NodeCode}";

            // 办理/退回时页面指定办理人：变量覆盖节点配置
            if (context.Variables.TryGetValue(key, out var raw) && WorkflowAssigneeStorage.ToUserIds(raw) is { Count: > 0 } userIds)
            {
                context.Approvers[task.Id] = userIds;
                if (taskStatus == "pass")
                {
                    // 办理指定人只消费一次；驳回指定人变量需保留给后续重复驳回
                    context.Variables.Remove(key);
                }
                if (logger.IsEnabled(LogLevel.Debug))
                {
                    var userIdsText = string.Join(',', userIds);
                    Log.LogDebug1(logger, nodeLabel, key, userIdsText);
                }
                continue;
            }

            // 申请节点：把发起人加入办理人（退回申请人时应由发起人继续办理）
            if (string.Equals(task.NodeCode, context.ApplyNodeCode, StringComparison.Ordinal)
                && context.Instance?.CreateBy is { } initiator)
            {
                context.Approvers[task.Id] = [initiator];
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "节点[{Node}]办理人按变量[{Key}]改派为[{Users}]")]
        public static partial void LogDebug1(ILogger logger, string node, string key, string users);

    }
}
