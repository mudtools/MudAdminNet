namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程状态回调（对应源 ProcessEvent 监听）：实例状态变化时通知业务方回写单据状态。
/// 引擎按 businessId 广播给全部实现；模块内实现（如请假单）负责按业务 id 更新业务表。
/// </summary>
public interface IFlowProcessListener
{
    /// <summary>流程状态变化（status 取 WorkflowStatus 常量）</summary>
    Task OnStatusChangedAsync(string businessId, string status, CancellationToken ct = default);
}
