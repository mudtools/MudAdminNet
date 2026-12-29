using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程设计器后端：原生页面经 /workflow/designer/** 读取定义、选择办理人并办理在线表单。
/// 响应沿用源的 code/msg/data 形状（与宿主 R&lt;T&gt; 同构）。
/// </summary>
[ApiController]
[Route("workflow/designer")]
[Authorize]
public sealed class FlowDesignerController(IMediator mediator) : ControllerBase
{
    /// <summary>组合保存流程定义与表单草稿。</summary>
    [OperLog("流程设计器", BusinessType.Update, Action = "保存流程设计", Target = "流程定义")]
    [HttpPost("save-json")]
    [RequirePermission("workflow:definition:edit")]
    public async Task<R<DesignerSaveVo>> SaveJson([FromBody] DesignerSaveBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SaveDesignerDefinitionCommand(body), ct));

    /// <summary>设计器只读预检，不创建表单草稿或改写定义。</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "校验流程设计", Target = "流程定义")]
    [HttpPost("validate")]
    [RequirePermission("workflow:definition:query")]
    public async Task<R<DesignerValidationVo>> Validate([FromBody] DesignerSaveBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new ValidateDesignerDefinitionQuery(body), ct));

    /// <summary>读取流程定义（GET /workflow/designer/query-def；无 id 时返回新建草稿）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询流程定义草稿", Target = "流程定义")]
    [RequirePermission("workflow:definition:query")]
    [HttpGet("query-def")]
    public async Task<R<DefJson>> QueryDef(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDesignerDefinitionQuery(null), ct));

    /// <summary>读取流程定义（GET /workflow/designer/query-def/{id}）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询流程定义", Target = "流程定义", TargetRouteKey = "id")]
    [RequirePermission("workflow:definition:query")]
    [HttpGet("query-def/{id:long}")]
    public async Task<R<DefJson>> QueryDefById(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDesignerDefinitionQuery(id), ct));

    /// <summary>流程图（GET /workflow/designer/query-flow-chart/{instanceId}；按实例固定的定义版本渲染）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询流程图", Target = "流程实例", TargetRouteKey = "id")]
    [RequirePermission("workflow:instance:query")]
    [HttpGet("query-flow-chart/{id:long}")]
    public async Task<R<DefJson>> QueryFlowChart(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowChartQuery(id), ct));

    /// <summary>办理人页签（GET /workflow/designer/handler-type）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询办理人页签", Target = "流程设计器")]
    [HttpGet("handler-type")]
    public async Task<R<IReadOnlyList<string>>> HandlerType(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerTypeQuery(), ct));

    /// <summary>工作流人员目录（GET /workflow/designer/user-options；最小投影 + 数据权限）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询工作流人员", Target = "流程设计器")]
    [HttpGet("user-options")]
    [ClientAccess("admin,biz", "pc,app")]
    // 发起人选择与流程办理人选择共用本目录：仅待办查询权限会导致发起中心选不到人
    [RequirePermission("workflow:task:list", "workflow:task:start", "workflow:task:edit")]
    public async Task<R<PageResult<WorkflowUserOptionVo>>> UserOptions(
        [FromQuery] string? userName, [FromQuery] string? nickName, [FromQuery] long? deptId,
        [FromQuery] int pageNum, [FromQuery] int pageSize, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWorkflowUserOptionsQuery(userName, nickName, deptId, pageNum, pageSize), ct));

    /// <summary>办理人列表（GET /workflow/designer/handler-result）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询办理人列表", Target = "流程设计器")]
    [HttpGet("handler-result")]
    // 办理任务时选择下一节点办理人由三端运行时表单共用，不是设计器专属端点
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<HandlerSelectVo>> HandlerResult([FromQuery] HandlerQueryBo query, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerResultQuery(query), ct));

    /// <summary>办理人名称回显（GET /workflow/designer/handler-feedback?storageIds=...）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询办理人名称", Target = "流程设计器")]
    [HttpGet("handler-feedback")]
    // 与 handler-result 成对使用（选择后回显名称），同样由三端办理页共用
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<IReadOnlyList<HandlerFeedBackVo>>> HandlerFeedback([FromQuery] string[]? storageIds,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerFeedbackQuery(storageIds ?? []), ct));

    /// <summary>表达式下拉（GET /workflow/designer/handler-dict）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询表达式下拉", Target = "流程设计器")]
    [HttpGet("handler-dict")]
    public async Task<R<IReadOnlyList<DictVo>>> HandlerDict(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHandlerDictQuery(), ct));

    /// <summary>节点扩展属性（GET /workflow/designer/node-ext）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询节点扩展", Target = "流程设计器")]
    [HttpGet("node-ext")]
    public async Task<R<IReadOnlyList<NodeExtVo>>> NodeExt(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetNodeExtQuery(), ct));

    /// <summary>监听器下拉（GET /workflow/designer/listener-list）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询监听器下拉", Target = "流程设计器")]
    [HttpGet("listener-list")]
    public async Task<R<IReadOnlyList<ListenerVo>>> ListenerList(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetListenerListQuery(), ct));

    /// <summary>
    /// 待办任务表单与数据（GET /workflow/designer/execute/load/{taskId}）。
    /// 表单库的 CRUD/发布/字段接口在 /workflow/form，此处只保留审批运行时入口。
    /// </summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询待办表单", Target = "流程任务", TargetRouteKey = "taskId")]
    [HttpGet("execute/load/{taskId:long}")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<FlowExecuteVo>> ExecuteLoad(long taskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTaskFormQuery(taskId), ct));

    /// <summary>已办任务表单与数据（GET /workflow/designer/execute/hisLoad/{hisTaskId}）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询已办表单", Target = "流程任务", TargetRouteKey = "hisTaskId")]
    [HttpGet("execute/hisLoad/{hisTaskId:long}")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<FlowExecuteVo>> ExecuteHisLoad(long hisTaskId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetHisTaskFormQuery(hisTaskId), ct));

    /// <summary>实例只读表单与数据（GET /workflow/designer/execute/instance/{instanceId}；含参与人归属校验）</summary>
    [OperLog("流程设计器", BusinessType.Query, Action = "查询实例表单", Target = "流程实例", TargetRouteKey = "instanceId")]
    [HttpGet("execute/instance/{instanceId:long}")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:task:list")]
    public async Task<R<FlowExecuteVo>> ExecuteInstance(long instanceId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetInstanceFormQuery(instanceId), ct));

    /// <summary>通用表单办理（POST /workflow/designer/execute/handle?taskId=&amp;skipType=&amp;message=&amp;nodeCode=）</summary>
    [OperLog("流程设计器", BusinessType.Update, Action = "办理流程任务", Target = "流程任务")]
    [HttpPost("execute/handle")]
    [ClientAccess("admin,biz", "pc,app")]
    [RepeatSubmit(UseIdempotencyKey = true)]
    [RequirePermission("workflow:task:edit")]
    public async Task<R<object?>> ExecuteHandle([FromQuery] long taskId, [FromQuery] string? skipType,
        [FromQuery] string? message, [FromQuery] string? nodeCode,
        [FromBody] FlowExecuteHandleBo? body,
        [FromHeader(Name = "X-Expected-Version")] string? expectedVersion,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new ExecuteFlowFormCommand(taskId, skipType, message, nodeCode, body ?? new FlowExecuteHandleBo(),
                FlowTaskWriteCoordinator.ParseExpectedVersion(expectedVersion),
                FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey)), ct));
}
