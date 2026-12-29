using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 启动事件等待行的定义侧维护
/// TIMER_START / MESSAGE_START 行的维护：
/// 发布 → 按开始节点事件配置重建等待行；下架/挂起/删除 → 取消尚未触发的等待行。
/// 只在定义「已发布且激活」时存在等待行，避免挂起定义仍被定时器/消息拉起实例。
/// 定时启动行带 next_trigger_at（到点扫描），消息启动行只有 event_name（按事件名投递，订阅常驻）。
/// </summary>
public sealed partial class WorkflowTimerStartService(IFlowEngineRepository engine, TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions, ILogger<WorkflowTimerStartService> logger)
{
    /// <summary>重建定义的启动事件等待行（先取消旧行，再按开始节点配置生成新行）</summary>
    public async Task SyncAsync(FlowDefinition definition, IReadOnlyList<FlowNode> nodes, CancellationToken ct)
    {
        await engine.CancelStartWaitsAsync(definition.Id, ct);
        if (definition.IsPublish != WorkflowPublishStatus.Published
            || definition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            return;
        }

        foreach (var node in nodes.Where(node => node.NodeType == WorkflowNodeType.Start))
        {
            if (WorkflowNodeEventConfig.Parse(node) is not { } config || !config.IsStartEvent)
            {
                continue;
            }

            var wait = config.ToStartWait(definition.Id, node.NodeCode, timeProvider.GetUtcNow().UtcDateTime,
                displayOptions.Value.Resolve());
            await engine.AddEventWaitAsync(wait, ct);

            if (logger.IsEnabled(LogLevel.Information))
            {
                var nextTriggerAt = wait.NextTriggerAt?
                    .ToString(DateUtils.DateTimePattern, CultureInfo.InvariantCulture) ?? "-";
                Log.LogInformation1(logger, definition.FlowName, wait.EventType, wait.EventName ?? "-", nextTriggerAt);
            }
        }
    }

    /// <summary>取消定义的启动事件等待行（下架/挂起/删除）</summary>
    public Task CancelAsync(long definitionId, CancellationToken ct)
        => engine.CancelStartWaitsAsync(definitionId, ct);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程[{FlowName}]开始节点登记启动事件：类型={EventType} 事件名={EventName} 下次触发={NextTriggerAt}")]
        public static partial void LogInformation1(ILogger logger, string flowName, string eventType, string eventName, string nextTriggerAt);

    }
}