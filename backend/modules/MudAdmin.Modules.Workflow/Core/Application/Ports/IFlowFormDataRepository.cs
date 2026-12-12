using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 表单单据投影仓储（flow_form_data）：只服务"按表单跨实例查询/导出"。
/// 状态由 flow_instance.flow_status join 派生、历史复用 flow_his_task.variable，
/// 因此本端口没有任何状态或留痕写入。
/// </summary>
public interface IFlowFormDataRepository
{
    /// <summary>按流程实例加载单据（逻辑删除排除）</summary>
    Task<FlowFormData?> GetByInstanceAsync(long instanceId, CancellationToken ct = default);

    /// <summary>按实例 upsert：存在则只更新数据列，否则整行插入（主键由持久化层雪花回填）</summary>
    Task UpsertAsync(FlowFormData data, CancellationToken ct = default);
}
