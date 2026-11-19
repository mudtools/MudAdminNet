using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Controllers;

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
    public async Task<R<object?>> SaveJson([FromBody] DefJson body,
        [FromHeader(Name = "onlyNodeSkip")] bool onlyNodeSkip, CancellationToken ct)
    {
        await mediator.Send(new SaveWarmFlowDefinitionCommand(body, onlyNodeSkip), ct);
        return R.Ok();
    }

    /// <summary>读取流程定义（GET /warm-flow/query-def；无 id 时返回新建草稿）</summary>
    [HttpGet("query-def")]
    public async Task<R<DefJson>> QueryDef(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWarmFlowDesignQuery(null), ct));

    /// <summary>读取流程定义（GET /warm-flow/query-def/{id}）</summary>
    [HttpGet("query-def/{id:long}")]
    public async Task<R<DefJson>> QueryDefById(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWarmFlowDesignQuery(id), ct));

    /// <summary>流程图（GET /warm-flow/query-flow-chart/{instanceId}；按实例 def_json 快照渲染）</summary>
    [HttpGet("query-flow-chart/{id:long}")]
    public async Task<R<DefJson>> QueryFlowChart(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWarmFlowChartQuery(id), ct));

    /// <summary>办理人页签（GET /warm-flow/handler-type）</summary>
    [HttpGet("handler-type")]
    public async Task<R<IReadOnlyList<string>>> HandlerType(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerTypeQuery(), ct));

    /// <summary>办理人列表（GET /warm-flow/handler-result）</summary>
    [HttpGet("handler-result")]
    public async Task<R<HandlerSelectVo>> HandlerResult([FromQuery] HandlerQueryBo query, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerResultQuery(query), ct));

    /// <summary>办理人名称回显（GET /warm-flow/handler-feedback?storageIds=...）</summary>
    [HttpGet("handler-feedback")]
    public async Task<R<IReadOnlyList<HandlerFeedBackVo>>> HandlerFeedback([FromQuery] string[]? storageIds,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerFeedbackQuery(storageIds ?? []), ct));

    /// <summary>表达式下拉（GET /warm-flow/handler-dict）</summary>
    [HttpGet("handler-dict")]
    public async Task<R<IReadOnlyList<DictVo>>> HandlerDict(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerDictQuery(), ct));

    /// <summary>节点扩展属性（GET /warm-flow/node-ext）</summary>
    [HttpGet("node-ext")]
    public async Task<R<IReadOnlyList<NodeExtVo>>> NodeExt(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetNodeExtQuery(), ct));

    /// <summary>监听器下拉（GET /warm-flow/listener-list）</summary>
    [HttpGet("listener-list")]
    public async Task<R<IReadOnlyList<ListenerVo>>> ListenerList(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetListenerListQuery(), ct));

    /// <summary>已发布表单（GET /warm-flow/published-form）</summary>
    [HttpGet("published-form")]
    public async Task<R<IReadOnlyList<FlowFormVo>>> PublishedForm(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetPublishedFormQuery(), ct));

    /// <summary>读取表单内容（GET /warm-flow/form-content/{id}）</summary>
    [HttpGet("form-content/{id:long}")]
    public async Task<R<string?>> FormContent(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFormContentQuery(id), ct));

    /// <summary>保存表单内容（POST /warm-flow/form-content）</summary>
    [HttpPost("form-content")]
    public async Task<R<object?>> SaveFormContent([FromBody] FlowFormContentBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SaveFormContentCommand(body), ct));

    /// <summary>待办任务表单与数据（GET /warm-flow/execute/load/{taskId}）</summary>
    [HttpGet("execute/load/{taskId:long}")]
    public async Task<R<FlowExecuteVo>> ExecuteLoad(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTaskFormQuery(taskId), ct));

    /// <summary>已办任务表单与数据（GET /warm-flow/execute/hisLoad/{hisTaskId}）</summary>
    [HttpGet("execute/hisLoad/{hisTaskId:long}")]
    public async Task<R<FlowExecuteVo>> ExecuteHisLoad(long hisTaskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHisTaskFormQuery(hisTaskId), ct));

    /// <summary>通用表单办理（POST /warm-flow/execute/handle?taskId=&amp;skipType=&amp;message=&amp;nodeCode=）</summary>
    [HttpPost("execute/handle")]
    public async Task<R<object?>> ExecuteHandle([FromQuery] long taskId, [FromQuery] string? skipType,
        [FromQuery] string? message, [FromQuery] string? nodeCode,
        [FromBody] Dictionary<string, object?>? formData, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new ExecuteFlowFormCommand(taskId, skipType, message, nodeCode, formData), ct));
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
    [HttpGet("config")]
    public async Task<R<WarmFlowConfigVo>> Config(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWarmFlowConfigQuery(), ct));
}
