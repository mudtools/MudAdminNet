using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>流程实例分页范围（对应源 pageByRunning / pageByFinish / pageByCurrent）</summary>
public enum FlowInstanceScope
{
    /// <summary>运行中（draft/waiting/back/cancel）</summary>
    Running,

    /// <summary>已结束（finish/invalid/termination）</summary>
    Finished,

    /// <summary>当前登录人发起的</summary>
    Current
}

/// <summary>流程实例分页（对应源 GET /workflow/instance/pageBy*）</summary>
public sealed record GetFlowInstancePageQuery(PageQuery Page, FlowInstanceBo Filter, FlowInstanceScope Scope)
    : IQuery<PageResult<FlowInstanceVo>>;

/// <summary>流程实例导出（与分页同筛选条件，不分页）</summary>
public sealed record GetFlowInstanceExportQuery(FlowInstanceBo Filter, FlowInstanceScope Scope)
    : IQuery<IReadOnlyList<FlowInstanceExportVo>>;

/// <summary>实例列表「表单」筛选选项（已绑定到定义级的在线表单去重）</summary>
public sealed record GetFlowInstanceFormOptionsQuery : IQuery<IReadOnlyList<FlowFormOptionVo>>;

/// <summary>
/// 按业务 id 查实例详情（对应源 GET /workflow/instance/getInfo/{businessId}）：
/// 单据尚未发起时返回 null（源端同语义），由前端决定是否展示"未发起"。
/// </summary>
public sealed record GetFlowInstanceByBusinessIdQuery(string BusinessId) : IQuery<FlowInstanceVo?>;

/// <summary>流程办理轨迹（对应源 GET /workflow/instance/flowHisTaskList[/{businessId}]）</summary>
public sealed record GetFlowHisTaskTimelineQuery(long? InstanceId, string? BusinessId)
    : IQuery<FlowHisTaskTimelineVo>;

/// <summary>流程变量（对应源 GET /workflow/instance/instanceVariable/{instanceId}）</summary>
public sealed record GetInstanceVariableQuery(long InstanceId) : IQuery<InstanceVariableVo>;

/// <summary>复活候选节点（已结束实例所在定义的中间节点）</summary>
public sealed record GetReviveTargetNodesQuery(long InstanceId) : IQuery<IReadOnlyList<WorkflowNodeVo>>;

/// <summary>实例版本迁移选项（当前待办节点 + 同流程编码的已发布版本及其审批节点）</summary>
public sealed record GetFlowMigrateInfoQuery(long InstanceId) : IQuery<FlowMigrateInfoVo>;
