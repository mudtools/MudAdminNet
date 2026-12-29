using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 定时任务（事件等待记录）控制器
/// 默认只查定时类事件；支持定时启动任务手动补发与已死等待记录复活，补发不推进等待记录，
/// 定时任务的下次触发时间不受影响。
/// </summary>
[ApiController]
[OperLog("流程定时任务")]
[Route("workflow/eventWait")]
[Authorize]
public sealed class FlowEventWaitController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询等待记录（GET /workflow/eventWait/list）</summary>
    [OperLog("流程定时任务", BusinessType.Query, Action = "查询等待记录", Target = "定时任务")]
    [HttpGet("list")]
    [RequirePermission("workflow:eventWait:list")]
    public async Task<R<PageResult<FlowEventWaitVo>>> List([FromQuery] FlowEventWaitBo filter,
        [FromQuery] PageQuery page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowEventWaitListQuery(page, filter), ct));

    /// <summary>按同一组筛选条件统计各状态数量（GET /workflow/eventWait/summary）</summary>
    [OperLog("流程定时任务", BusinessType.Query, Action = "统计等待记录", Target = "定时任务")]
    [HttpGet("summary")]
    [RequirePermission("workflow:eventWait:list")]
    public async Task<R<IReadOnlyDictionary<string, long>>> Summary([FromQuery] FlowEventWaitBo filter,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowEventWaitSummaryQuery(filter), ct));

    /// <summary>等待记录详情（GET /workflow/eventWait/{id}）</summary>
    [OperLog("流程定时任务", BusinessType.Query, Action = "查询等待记录详情", Target = "定时任务", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:eventWait:query")]
    public async Task<R<FlowEventWaitVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowEventWaitDetailQuery(id), ct));

    /// <summary>手动补发定时启动任务（POST /workflow/eventWait/trigger；返回新建实例 id）</summary>
    [HttpPost("trigger")]
    [RepeatSubmit]
    [RequirePermission("workflow:eventWait:trigger")]
    [OperLog("流程定时任务", BusinessType.Update, Action = "触发定时任务", Target = "流程定时任务")]
    public async Task<R<long>> Trigger([FromBody] FlowTimerTriggerBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new TriggerTimerStartCommand(body), ct));

    /// <summary>复活已死等待记录（POST /workflow/eventWait/{id}/revive；响应体与源端一致无 data）</summary>
    [HttpPost("{id:long}/revive")]
    [RepeatSubmit]
    [RequirePermission("workflow:eventWait:trigger")]
    [OperLog("流程定时任务", BusinessType.Update, Action = "复活定时任务", Target = "流程定时任务", TargetRouteKey = "id")]
    public async Task<R<object?>> Revive(long id, CancellationToken ct)
    {
        await mediator.Send(new ReviveEventWaitCommand(id), ct);
        return R.Ok();
    }
}
