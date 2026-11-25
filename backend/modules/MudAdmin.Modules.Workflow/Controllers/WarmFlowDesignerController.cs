using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程设计器后端（对应源 warm-flow-plugin-ui 的 WarmFlowController，路由 /warm-flow/** 1:1）。
/// 设计器是 iframe 页面，按 <c>/warm-flow-ui/config</c> 下发的 token 头名携带凭证访问本控制器；
/// 响应沿用源的 code/msg/data 形状（与宿主 R&lt;T&gt; 同构）。
/// </summary>
[ApiController]
[Route("warm-flow")]
[Authorize]
public sealed class WarmFlowDesignerController(IMediator mediator) : ControllerBase
{
    /// <summary>保存流程定义（POST /warm-flow/save-json；onlyNodeSkip 走请求头，源端契约一致）</summary>
    [HttpPost("save-json")]
    [RequirePermission("workflow:definition:edit")]
    [OperLog("流程设计器", BusinessType.Other, Action = "保存流程定义", Target = "流程定义")]
    public async Task<R<object?>> SaveJson([FromBody] DefJson body,
        [FromHeader(Name = "onlyNodeSkip")] bool onlyNodeSkip, CancellationToken ct)
    {
        await mediator.Send(new SaveWarmFlowDefinitionCommand(body, onlyNodeSkip), ct);
        return R.Ok();
    }

    /// <summary>读取流程定义（GET /warm-flow/query-def；无 id 时返回新建草稿）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询流程定义草稿", Target = "流程定义")]
    [RequirePermission("workflow:definition:query")]
    [HttpGet("query-def")]
    public async Task<R<DefJson>> QueryDef(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWarmFlowDesignQuery(null), ct));

    /// <summary>读取流程定义（GET /warm-flow/query-def/{id}）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询流程定义", Target = "流程定义", TargetRouteKey = "id")]
    [RequirePermission("workflow:definition:query")]
    [HttpGet("query-def/{id:long}")]
    public async Task<R<DefJson>> QueryDefById(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWarmFlowDesignQuery(id), ct));

    /// <summary>流程图（GET /warm-flow/query-flow-chart/{instanceId}；按实例固定的定义版本渲染）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询流程图", Target = "流程实例", TargetRouteKey = "id")]
    [RequirePermission("workflow:instance:query")]
    [HttpGet("query-flow-chart/{id:long}")]
    public async Task<R<DefJson>> QueryFlowChart(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWarmFlowChartQuery(id), ct));

    /// <summary>办理人页签（GET /warm-flow/handler-type）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询办理人页签", Target = "流程设计器")]
    [HttpGet("handler-type")]
    public async Task<R<IReadOnlyList<string>>> HandlerType(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerTypeQuery(), ct));

    /// <summary>办理人列表（GET /warm-flow/handler-result）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询办理人列表", Target = "流程设计器")]
    [HttpGet("handler-result")]
    public async Task<R<HandlerSelectVo>> HandlerResult([FromQuery] HandlerQueryBo query, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerResultQuery(query), ct));

    /// <summary>办理人名称回显（GET /warm-flow/handler-feedback?storageIds=...）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询办理人名称", Target = "流程设计器")]
    [HttpGet("handler-feedback")]
    public async Task<R<IReadOnlyList<HandlerFeedBackVo>>> HandlerFeedback([FromQuery] string[]? storageIds,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerFeedbackQuery(storageIds ?? []), ct));

    /// <summary>表达式下拉（GET /warm-flow/handler-dict）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询表达式下拉", Target = "流程设计器")]
    [HttpGet("handler-dict")]
    public async Task<R<IReadOnlyList<DictVo>>> HandlerDict(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerDictQuery(), ct));

    /// <summary>节点扩展属性（GET /warm-flow/node-ext）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询节点扩展", Target = "流程设计器")]
    [HttpGet("node-ext")]
    public async Task<R<IReadOnlyList<NodeExtVo>>> NodeExt(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetNodeExtQuery(), ct));

    /// <summary>监听器下拉（GET /warm-flow/listener-list）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询监听器下拉", Target = "流程设计器")]
    [HttpGet("listener-list")]
    public async Task<R<IReadOnlyList<ListenerVo>>> ListenerList(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetListenerListQuery(), ct));

    /// <summary>
    /// 待办任务表单与数据（GET /warm-flow/execute/load/{taskId}）。
    /// 表单库的 CRUD/发布/字段接口在 /workflow/form，此处只保留审批运行时入口。
    /// </summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询待办表单", Target = "流程任务", TargetRouteKey = "taskId")]
    [HttpGet("execute/load/{taskId:long}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<FlowExecuteVo>> ExecuteLoad(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTaskFormQuery(taskId), ct));

    /// <summary>已办任务表单与数据（GET /warm-flow/execute/hisLoad/{hisTaskId}）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询已办表单", Target = "流程任务", TargetRouteKey = "hisTaskId")]
    [HttpGet("execute/hisLoad/{hisTaskId:long}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<FlowExecuteVo>> ExecuteHisLoad(long hisTaskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHisTaskFormQuery(hisTaskId), ct));

    /// <summary>实例只读表单与数据（GET /warm-flow/execute/instance/{instanceId}；含参与人归属校验）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询实例表单", Target = "流程实例", TargetRouteKey = "instanceId")]
    [HttpGet("execute/instance/{instanceId:long}")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<FlowExecuteVo>> ExecuteInstance(long instanceId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetInstanceFormQuery(instanceId), ct));

    /// <summary>通用表单办理（POST /warm-flow/execute/handle?taskId=&amp;skipType=&amp;message=&amp;nodeCode=）</summary>
    [HttpPost("execute/handle")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    public async Task<R<object?>> ExecuteHandle([FromQuery] long taskId, [FromQuery] string? skipType,
        [FromQuery] string? message, [FromQuery] string? nodeCode,
        [FromBody] FlowExecuteHandleBo? body, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new ExecuteFlowFormCommand(taskId, skipType, message, nodeCode, body ?? new FlowExecuteHandleBo()), ct));
}

/// <summary>
/// 设计器页面配置（对应源 WarmFlowUiController：/warm-flow-ui/config）。
/// 前端 iframe 据此得知需透传的 token 头名。
/// </summary>
[ApiController]
[Route("warm-flow-ui")]
[Authorize]
public sealed class WarmFlowUiConfigController(IMediator mediator) : ControllerBase
{
    /// <summary>设计器配置（GET /warm-flow-ui/config）</summary>
    [OperLog("流程设计器", BusinessType.Other, Action = "查询设计器配置", Target = "流程设计器")]
    [HttpGet("config")]
    public async Task<R<WarmFlowConfigVo>> Config(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWarmFlowConfigQuery(), ct));
}
