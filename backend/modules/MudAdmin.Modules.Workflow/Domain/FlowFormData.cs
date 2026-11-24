namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 表单单据投影（flow_form_data）：只服务"按表单跨实例查询/导出"，不是状态真源。
/// 状态由 <see cref="FlowInstance.FlowStatus"/> join 派生；字段变更复用
/// <c>flow_his_task.variable</c> 快照；单号在发起时按 <c>{form_code}-{雪花}</c> 生成。
/// <see cref="FormVersionId"/> 在发起时固化：历史单据始终按该版本渲染，后续表单升级不影响。
/// 表由 FreeSql CodeFirst 按显式映射自动同步创建。
/// </summary>
public class FlowFormData : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>表单表头id（flow_form.id）</summary>
    public long FormId { get; set; }

    /// <summary>发起时固化的表单版本（flow_form_version.id，历史单据按此版本渲染）</summary>
    public long FormVersionId { get; set; }

    /// <summary>流程定义id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程实例id（唯一，一个实例至多一张单据）</summary>
    public long InstanceId { get; set; }

    /// <summary>业务id（发起时生成的 {form_code}-{雪花} 单号，复制自 flow_instance.business_id）</summary>
    public string BusinessId { get; set; } = string.Empty;

    /// <summary>业务标题</summary>
    public string? BusinessTitle { get; set; }

    /// <summary>当前全量表单数据 JSON（与实例变量 formData 同事务一致）</summary>
    public string? Data { get; set; }
}
