using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Controllers;

/// <summary>
/// 流程实例控制器（对应源 FlwInstanceController 的查询端点；写侧随办理引擎切片补齐）。
/// 契约：显式返回 R&lt;T&gt;；权限码与源 @SaCheckPermission 一致。
/// </summary>
[ApiController]
[OperLog("流程实例")]
[Route("workflow/instance")]
[Authorize]
public sealed class FlowInstanceController(IMediator mediator) : ControllerBase
{
    /// <summary>运行中的流程实例（GET /workflow/instance/pageByRunning）</summary>
    [HttpGet("pageByRunning")]
    [RequirePermission("workflow:instance:list")]
    public async Task<R<PageResult<FlowInstanceVo>>> PageByRunning([FromQuery] FlowInstanceBo instance,
        [FromQuery] PageQuery page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstancePageQuery(page, instance, FlowInstanceScope.Running), ct));

    /// <summary>已结束的流程实例（GET /workflow/instance/pageByFinish）</summary>
    [HttpGet("pageByFinish")]
    [RequirePermission("workflow:instance:list")]
    public async Task<R<PageResult<FlowInstanceVo>>> PageByFinish([FromQuery] FlowInstanceBo instance,
        [FromQuery] PageQuery page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstancePageQuery(page, instance, FlowInstanceScope.Finished), ct));

    /// <summary>我发起的流程实例（GET /workflow/instance/pageByCurrent）</summary>
    [HttpGet("pageByCurrent")]
    [RequirePermission("workflow:instance:currentList")]
    public async Task<R<PageResult<FlowInstanceVo>>> PageByCurrent([FromQuery] FlowInstanceBo instance,
        [FromQuery] PageQuery page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstancePageQuery(page, instance, FlowInstanceScope.Current), ct));

    /// <summary>按业务 id 获取实例详情（GET /workflow/instance/getInfo/{businessId}）</summary>
    [HttpGet("getInfo/{businessId}")]
    [RequirePermission("workflow:instance:query")]
    public async Task<R<FlowInstanceVo>> GetInfo([FromRoute] string businessId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstanceByBusinessIdQuery(businessId), ct));

    /// <summary>按业务 id 获取办理轨迹（GET /workflow/instance/flowHisTaskList/{businessId}）</summary>
    [HttpGet("flowHisTaskList/{businessId}")]
    [RequirePermission("workflow:instance:query")]
    public async Task<R<FlowHisTaskTimelineVo>> HisTaskListByBusinessId([FromRoute] string businessId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowHisTaskTimelineQuery(null, businessId), ct));

    /// <summary>按实例 id 获取办理轨迹（GET /workflow/instance/flowHisTaskList?instanceId=&amp;businessId=）</summary>
    [HttpGet("flowHisTaskList")]
    [RequirePermission("workflow:instance:query")]
    public async Task<R<FlowHisTaskTimelineVo>> HisTaskList([FromQuery] long? instanceId,
        [FromQuery] string? businessId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowHisTaskTimelineQuery(instanceId, businessId), ct));

    /// <summary>流程变量（GET /workflow/instance/instanceVariable/{instanceId}）</summary>
    [HttpGet("instanceVariable/{instanceId:long}")]
    [RequirePermission("workflow:instance:variableQuery")]
    public async Task<R<InstanceVariableVo>> InstanceVariable(long instanceId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetInstanceVariableQuery(instanceId), ct));

    /// <summary>撤销流程（POST /workflow/instance/cancelProcessApply；仅发起人或管理员）</summary>
    [HttpPost("cancelProcessApply")]
    [RepeatSubmit]
    public async Task<R<bool>> CancelProcessApply([FromBody] FlowCancelBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CancelFlowCommand(body), ct));

    /// <summary>作废流程（POST /workflow/instance/invalid）</summary>
    [HttpPost("invalid")]
    [RepeatSubmit]
    public async Task<R<bool>> Invalid([FromBody] FlowInvalidBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new InvalidFlowCommand(body), ct));

    /// <summary>挂起/激活实例（PUT /workflow/instance/active/{instanceId}?active=）</summary>
    [HttpPut("active/{instanceId:long}")]
    [RepeatSubmit]
    public async Task<R<bool>> Active(long instanceId, [FromQuery] bool active, CancellationToken ct)
        => R.Ok(await mediator.Send(new ActivateFlowCommand(instanceId, active), ct));

    /// <summary>更新流程变量（PUT /workflow/instance/updateVariable）</summary>
    [HttpPut("updateVariable")]
    [RepeatSubmit]
    public async Task<R<bool>> UpdateVariable([FromBody] FlowVariableBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateFlowVariableCommand(body), ct));
}
