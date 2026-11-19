using RuoYi.Modules.Workflow.Application.Ports;

namespace RuoYi.Modules.Workflow.Persistence;

/// <summary>
/// 状态广播实现：顺序调用全部 <see cref="IFlowProcessListener"/>（业务回写）。
/// 单个监听器抛异常即中断，交由外层事务回滚（与源 ProcessEvent 同步监听语义一致）。
/// </summary>
public sealed class FlowStatusBroadcaster(IEnumerable<IFlowProcessListener> listeners)
    : IFlowStatusBroadcaster
{
    public async Task BroadcastAsync(string businessId, string status, CancellationToken ct = default)
    {
        foreach (var listener in listeners)
        {
            await listener.OnStatusChangedAsync(businessId, status, ct);
        }
    }
}
