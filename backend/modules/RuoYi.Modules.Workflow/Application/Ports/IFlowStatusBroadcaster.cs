namespace RuoYi.Modules.Workflow.Application.Ports;

/// <summary>
/// 业务流程状态广播端口（对应源 ProcessEvent 的进程内派发）：
/// 把「某业务单据的流程状态发生变化」广播给全部 <see cref="IFlowProcessListener"/>。
/// 单独抽成端口的原因：跨栈回调入口（HTTP）与流程引擎共用同一派发语义，
/// 同时让"模块未装配"的核心组合无法解析该入口（模块边界由 DI 图表达）。
/// </summary>
public interface IFlowStatusBroadcaster
{
    /// <summary>广播状态变化（status 取 WorkflowStatus 常量）</summary>
    Task BroadcastAsync(string businessId, string status, CancellationToken ct = default);
}
