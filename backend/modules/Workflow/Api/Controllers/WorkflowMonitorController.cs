using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>流程监控控制器（/workflow/monitor）：只读概览，指标由实例/待办/事件等待数据实时聚合</summary>
[ApiController]
[OperLog("流程监控")]
[Route("workflow/monitor")]
[Authorize]
public sealed class WorkflowMonitorController(IMediator mediator) : ControllerBase
{
    /// <summary>监控概览（GET /workflow/monitor/overview；近 30 天实例 + 当前积压 + 每日趋势）</summary>
    [OperLog("流程监控", BusinessType.Query, Action = "查询监控概览", Target = "流程监控")]
    [HttpGet("overview")]
    [RequirePermission("workflow:monitor:overview")]
    public async Task<R<WorkflowMonitorOverviewVo>> Overview([FromQuery] int? trendDays, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetWorkflowMonitorOverviewQuery(trendDays ?? 14), ct));
}
