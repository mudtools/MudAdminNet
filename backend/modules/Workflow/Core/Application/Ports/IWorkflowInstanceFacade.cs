using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 表单子域启动/办理流程的唯一入口，实现由运行期引擎提供（<c>WorkflowModule</c> 注册别名）。
/// 表单用例只依赖本端口，不再注入 <c>WorkflowEngine</c> 具体类型：
/// 引擎公共签名调整不会波及表单用例，表单用例可用替身端口独立单测。
/// 端口面按实际用量固定为两个方法，不随引擎扩张。
/// </summary>
public interface IWorkflowInstanceFacade
{
    /// <summary>在线表单发起：实例启动前置数据已在 <see cref="WorkflowFormStartPreparation"/> 中归一化。</summary>
    Task<long> StartPreparedAsync(FlowStartBo bo, WorkflowFormStartPreparation preparation, CancellationToken ct);

    /// <summary>办理任务（通过/退回/任意跳转由 <see cref="FlowCompleteBo"/> 表达）。</summary>
    Task<bool> CompleteAsync(FlowCompleteBo bo, CancellationToken ct);
}
