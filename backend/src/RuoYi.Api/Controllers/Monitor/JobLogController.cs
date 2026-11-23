using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Api.Contracts.Dtos.Monitor;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Api.Filters;
using RuoYi.Api.Helpers;
using RuoYi.Application.Monitor;
using RuoYi.SharedKernel.Domain;

using RuoYi.SharedKernel.Log;

using RuoYi.SharedKernel.Web;

namespace RuoYi.Api.Controllers.Monitor;

/// <summary>
/// 调度执行日志控制器（/monitor/jobLog；Quartz 自建执行历史，源端由 SnailJob Server 承担）。
/// </summary>
[ApiController]
[OperLog("调度日志")]
[Route("monitor/jobLog")]
[Authorize]
public sealed class JobLogController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询调度执行日志（GET /monitor/jobLog/list）</summary>
    [HttpGet("list")]
    [RequirePermission("monitor:jobLog:list")]
    public async Task<R<PageResult<SysJobLogVo>>> List(
        [FromQuery] SysJobLogBo jobLog,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysJobLogPageQuery(page, jobLog.JobName, jobLog.JobGroup,
            jobLog.ExecutorName, jobLog.Status,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    /// <summary>清空调度执行日志（DELETE /monitor/jobLog/clean）</summary>
    [HttpDelete("clean")]
    [RequirePermission("monitor:jobLog:remove")]
    [OperLog("调度日志", BusinessType.Clean, Action = "清空调度日志", Target = "调度日志")]
    public async Task<R<object?>> Clean(CancellationToken ct)
    {
        await mediator.Send(new CleanSysJobLogCommand(), ct);
        return R.Ok();
    }

    /// <summary>批量删除调度执行日志（DELETE /monitor/jobLog/{jobLogIds}，逗号分隔）</summary>
    [HttpDelete("{jobLogIds}")]
    [RequirePermission("monitor:jobLog:remove")]
    [OperLog("调度日志", BusinessType.Delete, Action = "删除调度日志", Target = "调度日志", TargetRouteKey = "jobLogIds")]
    public async Task<R<object?>> Remove([FromRoute] string jobLogIds, CancellationToken ct)
    {
        var ids = jobLogIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        await mediator.Send(new DeleteSysJobLogCommand(ids), ct);
        return R.Ok();
    }
}