namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 抄送记录（flow_cc）：一次抄送对每位接收人一条，承载已读状态。
/// 抄送轨迹仍写 <c>flow_his_task(flow_status=copy)</c>，本表只做接收人与已读收敛
/// （替代源 <c>flow_task_user(type=4)</c>），「我的抄送」列表与参与人校验都以本表为准。
/// </summary>
public class FlowCc : LogicalDeleteEntity
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>流程实例id</summary>
    public long InstanceId { get; set; }

    /// <summary>抄送轨迹 id（flow_his_task.id，flow_status=copy）</summary>
    public long HisTaskId { get; set; }

    /// <summary>接收人（用户 id）</summary>
    public long UserId { get; set; }

    /// <summary>已读状态（见 <see cref="WorkflowCcReadStatus"/>）</summary>
    public string ReadStatus { get; set; } = WorkflowCcReadStatus.Unread;

    /// <summary>已读时间（未读为空）</summary>
    public DateTime? ReadAt { get; set; }
}

/// <summary>抄送已读状态</summary>
public static class WorkflowCcReadStatus
{
    /// <summary>未读</summary>
    public const string Unread = "UNREAD";

    /// <summary>已读</summary>
    public const string Read = "READ";
}
