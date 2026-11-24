namespace MudAdmin.Api.Contracts.Workflow;

/// <summary>
/// 流程实例状态变化载荷：引擎在实例状态写入后同步广播，
/// 业务模块按 <see cref="BusinessId"/> 识别归属单据并回写自身状态。
/// </summary>
/// <param name="InstanceId">流程实例id</param>
/// <param name="DefinitionId">流程定义id（发起时已固定版本）</param>
/// <param name="DefinitionVersion">定义版本快照</param>
/// <param name="BusinessId">业务单号</param>
/// <param name="FlowStatus">流程状态（取 WorkflowStatus 常量：waiting/back/cancel/finish/invalid/termination 等）</param>
/// <param name="NodeCode">当前节点编码</param>
/// <param name="NodeName">当前节点名称</param>
/// <param name="ActivityStatus">实例激活状态（0挂起 1激活）</param>
/// <param name="OperatorId">触发本次变化的操作人；系统定时/事件触发时为空</param>
public sealed record BusinessStatusChange(
    long InstanceId,
    long DefinitionId,
    string? DefinitionVersion,
    string BusinessId,
    string FlowStatus,
    string NodeCode,
    string? NodeName,
    int ActivityStatus,
    long? OperatorId);

/// <summary>
/// 业务状态回写端口：由业务模块实现并注册，引擎在状态变化的同一事务内同步调用；
/// 非本模块业务（<see cref="BusinessStatusChange.BusinessId"/> 不匹配）应直接返回。
/// </summary>
public interface IBusinessStatusSink
{
    /// <summary>回写业务单据状态；异常会中止流程事务，实现需保证幂等</summary>
    Task OnStatusChangedAsync(BusinessStatusChange change, CancellationToken ct = default);
}
