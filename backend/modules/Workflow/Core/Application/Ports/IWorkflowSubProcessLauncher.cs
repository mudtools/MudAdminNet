using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 子流程端口：任务创建与干预操作只"声明要对子流程做什么"，真正的启动/终止（建实例、级联结束、递归推进）
/// 仍由运行期引擎完成。
/// <para>
/// 存在的意义：任务创建 → 子流程启动 → 实例发起 → 任务创建是天然环，
/// 若让任务创建协作者直接引用 <c>WorkflowEngine</c>，就会退回到"跨子域依赖具体引擎"的老问题；
/// 因此用本端口把环断开，由宿主在装配期以“按需解析”的方式注入实现。
/// </para>
/// </summary>
public interface IWorkflowSubProcessLauncher
{
    /// <summary>为子流程节点创建子实例并等待其完成（父令牌置 WAITING_SUB）。</summary>
    Task LaunchAsync(FlowInstance parent, FlowNode node, WorkflowSubProcessConfig config, FlowToken token,
        IReadOnlyDictionary<string, object?>? variables, CancellationToken ct);

    /// <summary>级联终止父实例下所有在途子实例（父流程终止/撤销/作废/退回/跳转时调用）。</summary>
    Task TerminateChildrenAsync(long parentInstanceId, string reason, CancellationToken ct);

    /// <summary>子流程正常结束：恢复父流程的 WAITING_SUB 令牌并从子流程节点继续推进。</summary>
    Task ResumeParentAsync(FlowInstance child, CancellationToken ct);
}
