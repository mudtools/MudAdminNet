using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 委托代理控制器（/workflow/delegate）：有效期内按范围把委托人收到的待办自动转给代理人。
/// 与单任务「委派」不同，本表按时间段批量生效，由引擎在任务创建时替换办理人。
/// </summary>
[ApiController]
[OperLog("委托代理")]
[Route("workflow/delegate")]
[Authorize]
public sealed class FlowDelegateController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询委托代理（GET /workflow/delegate/list）</summary>
    [OperLog("委托代理", BusinessType.Query, Action = "查询委托代理列表", Target = "委托代理")]
    [HttpGet("list")]
    [RequirePermission("workflow:delegate:list")]
    public async Task<R<PageResult<FlowDelegateVo>>> List([FromQuery] PageQuery page,
        [FromQuery] int? enabled, [FromQuery] string? scopeType, [FromQuery] long? delegatorId,
        [FromQuery] long? delegateId, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowDelegatePageQuery(page, enabled, scopeType, delegatorId,
            delegateId, keyword), ct));

    /// <summary>委托代理详情（GET /workflow/delegate/{id}）</summary>
    [OperLog("委托代理", BusinessType.Query, Action = "查询委托代理详情", Target = "委托代理",
        TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:delegate:query")]
    public async Task<R<FlowDelegateVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowDelegateQuery(id), ct));

    /// <summary>新增委托代理（POST /workflow/delegate）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:delegate:add")]
    [OperLog("委托代理", BusinessType.Insert, Action = "新增委托代理", Target = "委托代理")]
    public async Task<R<long>> Add([FromBody] FlowDelegateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddFlowDelegateCommand(body), ct));

    /// <summary>修改委托代理（PUT /workflow/delegate）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:delegate:edit")]
    [OperLog("委托代理", BusinessType.Update, Action = "修改委托代理", Target = "委托代理")]
    public async Task<R<object?>> Edit([FromBody] FlowDelegateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateFlowDelegateCommand(body), ct));

    /// <summary>批量删除委托代理（DELETE /workflow/delegate/{ids}；逻辑删除）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:delegate:remove")]
    [OperLog("委托代理", BusinessType.Delete, Action = "删除委托代理", Target = "委托代理",
        TargetRouteKey = "ids")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteFlowDelegateCommand(IdListUtils.ParseLongIds(ids)), ct));
}
