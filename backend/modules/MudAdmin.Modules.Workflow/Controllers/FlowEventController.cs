using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;

using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程事件控制器（flow_event_wait）：定时事件由外部调度（Quartz/JobWorker）调用 scan 触发，
/// 消息事件由业务系统投递 message 唤醒实例上的捕获/边界等待，或按事件名匹配消息启动订阅新建实例；
/// 两者最终都走引擎 <c>FireEventAsync</c> / <c>TryStartFromWaitAsync</c> 继续流转。
/// </summary>
[ApiController]
[OperLog("流程事件")]
[Route("workflow/event")]
[Authorize]
public sealed class FlowEventController(IMediator mediator) : ControllerBase
{
    /// <summary>
    /// 分页查询事件等待记录（GET /workflow/event/wait/list，按实例维度过滤）。
    /// 与运维页 GET /workflow/eventWait/list 同源数据，统一使用事件等待权限码，
    /// 避免"有实例查看权限即可读事件等待"的权限错位。
    /// </summary>
    [OperLog("流程事件", BusinessType.Other, Action = "查询等待事件", Target = "流程事件")]
    [HttpGet("wait/list")]
    [RequirePermission("workflow:eventWait:list")]
    public async Task<R<PageResult<FlowEventWaitVo>>> List([FromQuery] long? instanceId,
        [FromQuery] string? eventType, [FromQuery] string? status, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowEventWaitPageQuery(page, instanceId, eventType, status, keyword), ct));

    /// <summary>
    /// 投递消息事件（POST /workflow/event/message/{eventName}；返回触发的实例/等待条数）。
    /// 指定实例（或已存在的业务 id）时唤醒实例上的消息捕获/边界事件；
    /// 否则按事件名匹配消息启动订阅并新建实例。
    /// </summary>
    [HttpPost("message/{eventName}")]
    [RepeatSubmit]
    [RequirePermission("workflow:event:message")]
    [OperLog("流程事件", BusinessType.Other, Action = "发送事件消息", Target = "流程事件", TargetRouteKey = "eventName")]
    public async Task<R<int>> Message([FromRoute] string eventName, [FromBody] FlowEventMessageBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new DeliverEventMessageCommand(eventName, body), ct));

    /// <summary>扫描到期定时事件（POST /workflow/event/timer/scan；由调度器周期调用）</summary>
    [HttpPost("timer/scan")]
    [RequirePermission("workflow:event:scan")]
    [OperLog("流程事件", BusinessType.Other, Action = "扫描定时事件", Target = "流程事件")]
    public async Task<R<int>> ScanTimers([FromQuery] int? limit, CancellationToken ct)
        => R.Ok(await mediator.Send(new ScanEventTimersCommand(limit ?? 50), ct));
}
