using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Dtos;

using RuoYi.SharedKernel.Log;

namespace RuoYi.Modules.Workflow.Controllers;

/// <summary>
/// 流程表单库控制器（/workflow/form）：表单草稿的增删改查、发布/失效、复制新版本、
/// 字段元数据、已发布下拉与在线表单发起。
/// 运行时表单读取/办理仍在 /warm-flow/execute/*（见 <see cref="WarmFlowDesignerController"/>）。
/// 静态段路由必须声明在 <c>{id:long}</c> 之前。
/// </summary>
[ApiController]
[OperLog("表单库")]
[Route("workflow/form")]
[Authorize]
public sealed class FlowFormController(IMediator mediator) : ControllerBase
{
    /// <summary>表单库分页（GET /workflow/form/list）</summary>
    [HttpGet("list")]
    [RequirePermission("workflow:form:list")]
    public async Task<R<PageResult<FlowFormVo>>> List([FromQuery] FlowFormQueryBo query, [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormPageQuery(page, query), ct));

    /// <summary>已发布表单（GET /workflow/form/published；设计器/选择场景）</summary>
    [HttpGet("published")]
    [RequirePermission("workflow:form:list")]
    public async Task<R<IReadOnlyList<FlowFormVo>>> Published(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetPublishedFlowFormQuery(), ct));

    /// <summary>可发起的在线表单流程（GET /workflow/form/startable）</summary>
    [HttpGet("startable")]
    [RequirePermission("workflow:task:edit")]
    public async Task<R<IReadOnlyList<StartableDefinitionVo>>> Startable(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetStartableFormDefinitionsQuery(), ct));

    /// <summary>在线表单发起（POST /workflow/form/start）</summary>
    [HttpPost("start")]
    [RepeatSubmit]
    [RequirePermission("workflow:task:edit")]
    [OperLog("表单库", BusinessType.Insert, Action = "表单发起流程", Target = "流程实例")]
    public async Task<R<FlowStartVo>> Start([FromBody] OnlineFormStartBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new StartOnlineFormFlowCommand(body), ct));

    /// <summary>表单详情（GET /workflow/form/{id}）</summary>
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:form:query")]
    public async Task<R<FlowFormVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormQuery(id), ct));

    /// <summary>读取表单内容（GET /workflow/form/{id}/content）</summary>
    [HttpGet("{id:long}/content")]
    [RequirePermission("workflow:form:query")]
    public async Task<R<string?>> GetContent(long id, CancellationToken ct)
    {
        var form = await mediator.Send(new GetFlowFormQuery(id), ct);
        return R.Ok(form?.FormContent);
    }

    /// <summary>保存表单内容（PUT /workflow/form/{id}/content；仅草稿）</summary>
    [HttpPut("{id:long}/content")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:edit")]
    [OperLog("表单库", BusinessType.Update, Action = "保存表单内容", Target = "表单", TargetRouteKey = "id")]
    public async Task<R<object?>> SaveContent(long id, [FromBody] FlowFormContentBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SaveFormContentCommand(new FlowFormContentBo
        {
            Id = id,
            FormContent = body.FormContent
        }), ct));

    /// <summary>表单字段元数据（GET /workflow/form/{id}/fields；字段权限下拉来源）</summary>
    [HttpGet("{id:long}/fields")]
    [RequirePermission("workflow:form:query")]
    public async Task<R<IReadOnlyList<FlowFormFieldVo>>> Fields(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormFieldsQuery(id), ct));

    /// <summary>新增表单草稿（POST /workflow/form）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:form:add")]
    [OperLog("表单库", BusinessType.Insert, Action = "新增表单", Target = "表单")]
    public async Task<R<long>> Add([FromBody] FlowFormBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddFlowFormCommand(body), ct));

    /// <summary>修改表单基础信息（PUT /workflow/form；仅草稿）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:form:edit")]
    [OperLog("表单库", BusinessType.Update, Action = "修改表单", Target = "表单")]
    public async Task<R<bool>> Edit([FromBody] FlowFormBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateFlowFormCommand(body), ct));

    /// <summary>批量删除表单草稿（DELETE /workflow/form/{ids}）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:form:remove")]
    [OperLog("表单库", BusinessType.Delete, Action = "删除表单", Target = "表单", TargetRouteKey = "ids")]
    public async Task<R<int>> Remove([FromRoute] long[] ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteFlowFormCommand(ids), ct));

    /// <summary>发布表单（PUT /workflow/form/publish/{id}）</summary>
    [HttpPut("publish/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:publish")]
    [OperLog("表单库", BusinessType.Update, Action = "发布表单", Target = "表单", TargetRouteKey = "id")]
    public async Task<R<bool>> Publish(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new PublishFlowFormCommand(id), ct));

    /// <summary>失效表单（PUT /workflow/form/invalid/{id}；被引用时拒绝）</summary>
    [HttpPut("invalid/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:publish")]
    [OperLog("表单库", BusinessType.Update, Action = "作废表单", Target = "表单", TargetRouteKey = "id")]
    public async Task<R<bool>> Invalid(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new InvalidateFlowFormCommand(id), ct));

    /// <summary>复制为新版本草稿（POST /workflow/form/copy/{id}）</summary>
    [HttpPost("copy/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:copy")]
    [OperLog("表单库", BusinessType.Insert, Action = "复制表单", Target = "表单", TargetRouteKey = "id")]
    public async Task<R<long>> Copy(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new CopyFlowFormCommand(id), ct));
}
