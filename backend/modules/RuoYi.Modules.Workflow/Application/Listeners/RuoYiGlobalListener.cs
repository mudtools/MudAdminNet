using System.Collections;

using Microsoft.Extensions.Logging;

using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Application.Listeners;

/// <summary>
/// 内置全局监听器（移植源 RuoYi <c>WorkflowGlobalListener</c> 中与引擎强相关的两条语义）：
/// <list type="number">
/// <item>start：把当前节点 ext 里的自定义参数（VariablesEnum，key=value 逗号分隔）合并进流程变量；</item>
/// <item>assignment：按变量 <c>{pass|back}:{节点编码}</c> 改派下一节点办理人；pass 场景变量只消费一次，
/// 申请节点若未指定办理人则回落到发起人。</item>
/// </list>
/// 抄送与消息通知（源端 finish 发布的 WorkflowCopyEvent / WorkflowTaskMessageEvent）本端尚未接入流程引擎，
/// 由 <see cref="IFlowProcessListener"/> 承担业务状态回调。
/// </summary>
public sealed class RuoYiGlobalListener(ILogger<RuoYiGlobalListener> logger) : IWorkflowGlobalListener
{
    private const char SEPARATOR = ',';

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
        var taskStatus = string.Equals(context.SkipType, WorkflowSkipType.REJECT, StringComparison.OrdinalIgnoreCase)
            ? "back"
            : "pass";

        foreach (var task in context.NextTasks)
        {
            var nodeLabel = task.NodeName ?? task.NodeCode;
            var key = $"{taskStatus}:{task.NodeCode}";

            // 办理/退回时页面指定办理人：变量覆盖节点配置
            if (context.Variables.TryGetValue(key, out var raw) && TryParseUserIds(raw) is { Count: > 0 } userIds)
            {
                context.Approvers[task.Id] = userIds;
                if (taskStatus == "pass")
                {
                    // 办理指定人只消费一次；驳回指定人变量需保留给后续重复驳回
                    context.Variables.Remove(key);
                }
                logger.LogDebug("节点[{Node}]办理人按变量[{Key}]改派为[{Users}]", nodeLabel, key, string.Join(",", userIds));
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

    /// <summary>变量值转用户 id（兼容 "1,2"、[1,2] 与单个数字）</summary>
    private static List<long> TryParseUserIds(object? value)
    {
        var result = new List<long>();
        switch (value)
        {
            case null:
                return result;
            case long number:
                result.Add(number);
                return result;
            case int number:
                result.Add(number);
                return result;
            case IEnumerable enumerable when enumerable is not string:
                foreach (var item in enumerable)
                {
                    if (long.TryParse(item?.ToString(), out var parsed))
                    {
                        result.Add(parsed);
                    }
                }
                return result;
            default:
                foreach (var text in value.ToString()!
                             .Split(SEPARATOR, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (long.TryParse(text, out var parsed))
                    {
                        result.Add(parsed);
                    }
                }
                return result;
        }
    }
}
