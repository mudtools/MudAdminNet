using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Configuration;

/// <summary>超时到点的处理策略（节点 ext 的 <c>timeoutAction</c>）</summary>
public enum WorkflowTimeoutAction
{
    /// <summary>系统以 AUTO_PASS 自动通过并继续流转（默认）</summary>
    AutoPass,

    /// <summary>转办给解析出的办理人（<c>transferTo:&lt;办理人标识&gt;</c>），失败走审批人兜底</summary>
    TransferTo,

    /// <summary>挂起实例等待人工干预</summary>
    Suspend
}

/// <summary>节点超时配置解析结果（超时时长 + 到点策略 + 提前提醒时长）</summary>
public sealed record WorkflowTimeoutPlan(
    TimeSpan Timeout,
    WorkflowTimeoutAction Action,
    string? TransferFlag,
    IReadOnlyList<TimeSpan> Reminders);

/// <summary>
/// 节点超时自动审批配置（节点 ext 的 <c>timeout</c> = ISO-8601 时长，如 PT12H / P1D）。
/// 源端该能力由应用侧 create 监听器 + 外部调度实现；本端统一落为 <see cref="WorkflowEventType.TimerTask"/>
/// 等待行，由定时扫描（JobWorker 的 workflowEventTimer）到点处理：
/// <list type="bullet">
/// <item><c>remind</c>：逗号分隔的提前提醒时长（如 PT4H,PT8H，须小于 timeout），到点向办理人发提醒后消耗本行；</item>
/// <item><c>timeoutAction</c>：autoPass（默认）/ transferTo:&lt;办理人标识&gt; / suspend；转办解析失败按节点审批人兜底处理。</item>
/// </list>
/// </summary>
public static class WorkflowNodeTimeout
{
    /// <summary>节点 ext 中的超时配置键</summary>
    public const string ExtCode = "timeout";

    /// <summary>节点 ext 中的到点策略键</summary>
    public const string ActionExtCode = "timeoutAction";

    /// <summary>节点 ext 中的提前提醒键（逗号分隔的 ISO-8601 时长）</summary>
    public const string RemindExtCode = "remind";

    /// <summary>解析节点超时时长；未配置或配置非法返回 null（不阻断流转）</summary>
    public static TimeSpan? TryParse(FlowNode node)
    {
        var ext = WorkflowNodeEventConfig.ReadExt(node.Ext);
        if (!ext.TryGetValue(ExtCode, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            var timeout = WorkflowEventTriggers.ParseDuration(raw);
            return timeout > TimeSpan.Zero ? timeout : null;
        }
        catch (DomainException)
        {
            // 配置错误不阻断人工办理：超时能力按未启用处理（错误值仍保留在 ext 原文中便于排查）
            return null;
        }
    }

    /// <summary>保存期校验超时处理策略；未知动作与空转办目标不得静默降级为自动通过。</summary>
    public static void EnsureValid(FlowNode node)
    {
        var rawAction = WorkflowNodeEventConfig.ReadExt(node.Ext).GetValueOrDefault(ActionExtCode)?.Trim();
        if (string.IsNullOrWhiteSpace(rawAction)
            || string.Equals(rawAction, "autoPass", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawAction, "suspend", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        if (rawAction.StartsWith("transferTo:", StringComparison.OrdinalIgnoreCase)
            && rawAction["transferTo:".Length..].Trim().Length > 0)
        {
            return;
        }
        throw new DomainException($"节点「{node.NodeName ?? node.NodeCode}」的超时处理策略非法，转办必须指定办理人");
    }

    public static void EnsureNodesValid(IReadOnlyList<FlowNode> nodes)
    {
        foreach (var node in nodes)
        {
            EnsureValid(node);
        }
    }

    /// <summary>解析完整超时计划；未配置 timeout 返回 null（提醒/策略离开 timeout 无意义）</summary>
    public static WorkflowTimeoutPlan? ParsePlan(FlowNode node)
    {
        if (TryParse(node) is not { } timeout)
        {
            return null;
        }

        EnsureValid(node);
        var ext = WorkflowNodeEventConfig.ReadExt(node.Ext);
        var action = WorkflowTimeoutAction.AutoPass;
        string? transferFlag = null;
        var rawAction = ext.GetValueOrDefault(ActionExtCode)?.Trim();
        if (!string.IsNullOrWhiteSpace(rawAction))
        {
            if (rawAction.StartsWith("transferTo:", StringComparison.OrdinalIgnoreCase))
            {
                action = WorkflowTimeoutAction.TransferTo;
                transferFlag = rawAction["transferTo:".Length..].Trim();
            }
            else if (string.Equals(rawAction, "suspend", StringComparison.OrdinalIgnoreCase))
            {
                action = WorkflowTimeoutAction.Suspend;
            }
        }

        var reminders = new List<TimeSpan>();
        var rawRemind = ext.GetValueOrDefault(RemindExtCode);
        if (!string.IsNullOrWhiteSpace(rawRemind))
        {
            foreach (var token in rawRemind.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries
                                                              | StringSplitOptions.TrimEntries))
            {
                try
                {
                    var remind = WorkflowEventTriggers.ParseDuration(token);
                    if (remind > TimeSpan.Zero && remind < timeout && !reminders.Contains(remind))
                    {
                        reminders.Add(remind);
                    }
                }
                catch (DomainException)
                {
                    // 单个提醒配置非法不影响最终超时
                }
            }
            reminders.Sort();
        }

        return new WorkflowTimeoutPlan(timeout, action, transferFlag, reminders);
    }

    /// <summary>按节点配置生成全部等待行（提前提醒在前 + 最终超时行）；未配置返回空列表</summary>
    public static IReadOnlyList<FlowEventWait> CreateWaits(FlowNode node, long definitionId, long instanceId,
        long taskId, DateTime baseline)
    {
        if (ParsePlan(node) is not { } plan)
        {
            return [];
        }

        var waits = plan.Reminders
            .Select(remind => NewWait(node, definitionId, instanceId, taskId, baseline, baseline + remind,
                WorkflowEventTriggerType.Remind, remind.ToString("c")))
            .ToList();
        var raw = WorkflowNodeEventConfig.ReadExt(node.Ext).GetValueOrDefault(ExtCode);
        waits.Add(NewWait(node, definitionId, instanceId, taskId, baseline, baseline + plan.Timeout,
            WorkflowEventTriggerType.After, raw));
        return waits;
    }

    /// <summary>按节点配置生成最终超时等待行；未配置返回 null（baseline 为待办创建时间）</summary>
    public static FlowEventWait? CreateWait(FlowNode node, long definitionId, long instanceId, long taskId,
        DateTime baseline)
    {
        if (TryParse(node) is not { } timeout)
        {
            return null;
        }

        var raw = WorkflowNodeEventConfig.ReadExt(node.Ext).GetValueOrDefault(ExtCode);
        return NewWait(node, definitionId, instanceId, taskId, baseline, baseline + timeout,
            WorkflowEventTriggerType.After, raw);
    }

    private static FlowEventWait NewWait(FlowNode node, long definitionId, long instanceId, long taskId,
        DateTime baseline, DateTime nextTriggerAt, string triggerType, string? triggerInterval) => new()
    {
        DefinitionId = definitionId,
        InstanceId = instanceId,
        NodeCode = node.NodeCode,
        EventType = WorkflowEventType.TimerTask,
        AttachedTaskId = taskId,
        TriggerType = triggerType,
        TriggerInterval = triggerInterval,
        NextTriggerAt = nextTriggerAt,
        RepeatCount = 0,
        Status = WorkflowEventWaitStatus.Waiting,
        CreateTime = baseline
    };
}
