using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.Application.Monitor;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Monitor;

/// <summary>
/// 调度执行日志控制器（/monitor/jobLog；Quartz 自建执行历史，源端由 SnailJob Server 承担）。
/// </summary>
[ApiController]
[OperLog("调度日志")]
[Route("monitor/jobLog")]
[Authorize]
public sealed class JobLogController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询调度执行日志（GET /monitor/jobLog/list）</summary>
    [OperLog("调度日志", BusinessType.Query, Action = "查询执行日志", Target = "调度日志")]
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
            jobLog.ExecutorName, jobLog.Status, jobLog.LogType,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    /// <summary>导出调度执行日志（POST /monitor/jobLog/export；筛选条件走 query）</summary>
    [HttpPost("export")]
    [RequirePermission("monitor:jobLog:export")]
    [OperLog("调度日志", BusinessType.Export, Action = "导出调度日志", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export(
        [FromQuery] SysJobLogBo jobLog,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysJobLogExportQuery(jobLog.JobName, jobLog.JobGroup,
            jobLog.ExecutorName, jobLog.Status, jobLog.LogType,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "调度日志", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("调度日志"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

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
        var ids = IdListUtils.ParseLongIds(jobLogIds);
        await mediator.Send(new DeleteSysJobLogCommand(ids), ct);
        return R.Ok();
    }
}