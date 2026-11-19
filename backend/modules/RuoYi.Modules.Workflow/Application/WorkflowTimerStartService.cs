using Microsoft.Extensions.Logging;

using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 定时启动等待行的定义侧维护（对应源 warm-flow 发布/下架时对 flow_event_wait 的 TIMER_START 行维护）：
/// 发布 → 按开始节点事件配置重建等待行；下架/挂起/删除 → 取消尚未触发的等待行。
/// 只在定义「已发布且激活」时存在等待行，避免挂起定义仍被定时器拉起实例。
/// </summary>
public sealed class WorkflowTimerStartService(IFlowEngineRepository engine, ILogger<WorkflowTimerStartService> logger)
{
    /// <summary>重建定义的定时启动等待行（先取消旧行，再按开始节点配置生成新行）</summary>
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

            if (config.EventType == WorkflowEventType.MESSAGE_START)
            {
                // 消息启动由外部按事件名投递，本端只为定时启动建等待行
                logger.LogInformation("流程[{FlowName}]开始节点配置了消息启动事件[{EventName}]，本端暂不建等待行",
                    definition.FlowName, node.EventName);
                continue;
            }

            await engine.AddEventWaitAsync(config.ToStartWait(definition.Id, node.NodeCode, DateTime.Now), ct);
        }
    }

    /// <summary>取消定义的定时启动等待行（下架/挂起/删除）</summary>
    public Task CancelAsync(long definitionId, CancellationToken ct)
        => engine.CancelStartWaitsAsync(definitionId, ct);
}
