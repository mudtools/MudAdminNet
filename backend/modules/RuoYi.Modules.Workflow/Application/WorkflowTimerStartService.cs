using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 启动事件等待行的定义侧维护（对应源 warm-flow 发布/下架时对 flow_event_wait 中
/// TIMER_START / MESSAGE_START 行的维护）：
/// 发布 → 按开始节点事件配置重建等待行；下架/挂起/删除 → 取消尚未触发的等待行。
/// 只在定义「已发布且激活」时存在等待行，避免挂起定义仍被定时器/消息拉起实例。
/// 定时启动行带 next_trigger_at（到点扫描），消息启动行只有 event_name（按事件名投递，订阅常驻）。
/// </summary>
public sealed class WorkflowTimerStartService(IFlowEngineRepository engine, TimeProvider timeProvider,
    IOptions<SchedulingOptions> schedulingOptions, ILogger<WorkflowTimerStartService> logger)
{
    /// <summary>重建定义的启动事件等待行（先取消旧行，再按开始节点配置生成新行）</summary>
    public async Task SyncAsync(FlowDefinition definition, IReadOnlyList<FlowNode> nodes, CancellationToken ct)
    {
        await engine.CancelStartWaitsAsync(definition.Id, ct);
        if (definition.IsPublish != WorkflowPublishStatus.PUBLISHED
            || definition.ActivityStatus != WorkflowActivityStatus.ACTIVE)
        {
            return;
        }

        foreach (var node in nodes.Where(node => node.NodeType == WorkflowNodeType.START))
        {
            if (WorkflowNodeEventConfig.Parse(node) is not { } config || !config.IsStartEvent)
            {
                continue;
            }

            var wait = config.ToStartWait(definition.Id, node.NodeCode, timeProvider.GetUtcNow().UtcDateTime,
                schedulingOptions.Value.ResolveTimeZone());
            await engine.AddEventWaitAsync(wait, ct);

            logger.LogInformation(
                "流程[{FlowName}]开始节点登记启动事件：类型={EventType} 事件名={EventName} 下次触发={NextTriggerAt}",
                definition.FlowName, wait.EventType, wait.EventName ?? "-", wait.NextTriggerAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-");
        }
    }

    /// <summary>取消定义的启动事件等待行（下架/挂起/删除）</summary>
    public Task CancelAsync(long definitionId, CancellationToken ct)
        => engine.CancelStartWaitsAsync(definitionId, ct);
}