using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 节点超时自动审批配置（节点 ext 的 <c>timeout</c> = ISO-8601 时长，如 PT12H / P1D）。
/// 源端该能力由应用侧 create 监听器 + 外部调度实现；本端统一落为 <see cref="WorkflowEventType.TimerTask"/>
/// 等待行，由定时扫描（JobWorker 的 workflowEventTimer）到点以 AUTO_PASS + system 自动通过并继续流转。
/// </summary>
public static class WorkflowNodeTimeout
{
    /// <summary>节点 ext 中的超时配置键</summary>
    public const string ExtCode = "timeout";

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

    /// <summary>按节点配置生成任务超时等待行；未配置返回 null（baseline 为待办创建时间）</summary>
    public static FlowEventWait? CreateWait(FlowNode node, long definitionId, long instanceId, long taskId,
        DateTime baseline)
    {
        if (TryParse(node) is not { } timeout)
        {
            return null;
        }

        var raw = WorkflowNodeEventConfig.ReadExt(node.Ext).GetValueOrDefault(ExtCode);
        return new FlowEventWait
        {
            DefinitionId = definitionId,
            InstanceId = instanceId,
            NodeCode = node.NodeCode,
            EventType = WorkflowEventType.TimerTask,
            AttachedTaskId = taskId,
            TriggerType = WorkflowEventTriggerType.After,
            TriggerInterval = raw,
            NextTriggerAt = baseline + timeout,
            RepeatCount = 0,
            Status = WorkflowEventWaitStatus.Waiting,
            CreateTime = baseline
        };
    }
}
