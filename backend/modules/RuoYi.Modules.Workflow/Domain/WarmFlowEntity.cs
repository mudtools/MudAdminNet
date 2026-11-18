namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// warm-flow 引擎表实体基类（flow_definition / flow_node / flow_skip / flow_instance / flow_task / flow_user）。
/// 这些表由 warm-flow 自带 SQL 定义：审计列只有 create_time/create_by/update_time/update_by（**无 create_dept**），
/// 因此不能继承 <see cref="AuditableEntity"/>；逻辑删除列 del_flag 由各查询显式过滤
/// （引擎表不参与 RuoYi 的 del_flag 全局过滤器，语义等价于 warm-flow 的 @TableLogic）。
/// </summary>
public abstract class WarmFlowEntity : EntityBase
{
    /// <summary>创建人</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新人</summary>
    public long? UpdateBy { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>删除标志（0存在 1删除，对应 warm-flow @TableLogic）</summary>
    public string? DelFlag { get; set; } = "0";
}
