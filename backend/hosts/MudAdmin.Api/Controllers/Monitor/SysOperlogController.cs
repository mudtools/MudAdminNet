using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.Application.Monitor;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;


namespace MudAdmin.Api.Controllers.Monitor;

/// <summary>
/// 操作日志控制器（/monitor/operlog 路由 1:1 复刻）。
/// </summary>
[ApiController]
[OperLog("操作日志")]
[Route("monitor/operlog")]
[Authorize]
public sealed class SysOperlogController(IMediator mediator, IExcelExporter excelExporter, IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询操作日志（GET /monitor/operlog/list）</summary>
    [OperLog("操作日志", BusinessType.Query, Action = "查询操作日志", Target = "操作日志")]
    [HttpGet("list")]
    [RequirePermission("monitor:operlog:list")]
    public async Task<R<PageResult<SysOperLogVo>>> List(
        [FromQuery] SysOperLogBo operLog,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOperLogPageQuery(page, operLog.Title, operLog.BusinessType,
            operLog.BusinessTypes, operLog.OperName, operLog.OperIp, operLog.Status,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword,
            operLog.Action, operLog.TraceId, operLog.ClientKey, operLog.DeviceType), ct));

    /// <summary>导出操作日志（POST /monitor/operlog/export）</summary>
    [HttpPost("export")]
    [OperLog("操作日志", BusinessType.Export, Action = "导出日志", IsSaveResponseData = false)]
    [RequirePermission("monitor:operlog:export")]
    public async Task<FileContentResult> Export([FromQuery] SysOperLogBo operLog,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysOperLogExportQuery(operLog.Title, operLog.BusinessType,
            operLog.BusinessTypes, operLog.OperName, operLog.OperIp, operLog.Status,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword,
            operLog.Action, operLog.TraceId, operLog.ClientKey, operLog.DeviceType), ct);
        var content = await excelExporter.ExportAsync(rows, "操作日志", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("操作日志"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>批量删除操作日志（DELETE /monitor/operlog/{operIds}，逗号分隔）</summary>
    [HttpDelete("{operIds}")]
    [OperLog("操作日志", BusinessType.Delete, Action = "删除日志", Target = "操作日志", TargetRouteKey = "operIds")]
    [RequirePermission("monitor:operlog:remove")]
    public async Task<R<object?>> Remove([FromRoute] string operIds, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysOperLogCommand(IdListUtils.ParseLongIds(operIds)), ct);
        return R.Ok();
    }

    /// <summary>清空操作日志（DELETE /monitor/operlog/clean；源端 @Lock4j 幂等清理）</summary>
    [HttpDelete("clean")]
    [OperLog("操作日志", BusinessType.Clean, Action = "清空日志", Target = "操作日志")]
    [RequirePermission("monitor:operlog:remove")]
    public async Task<R<object?>> Clean(CancellationToken ct)
    {
        await mediator.Send(new CleanSysOperLogCommand(), ct);
        return R.Ok();
    }

}
