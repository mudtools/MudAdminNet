using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Api.Filters;
using RuoYi.Api.Contracts.Documents;
using RuoYi.Api.Contracts.Documents.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Log;
using RuoYi.SharedKernel.Utils;
using RuoYi.SharedKernel.Web;

using RuoYi.Api.Helpers;

namespace RuoYi.Api.Controllers.Monitor;

/// <summary>
/// 操作日志控制器（对应源 SysOperlogController，/monitor/operlog 路由 1:1 复刻）。
/// </summary>
[ApiController]
[OperLog("操作日志")]
[Route("monitor/operlog")]
[Authorize]
public sealed class SysOperlogController(IMediator mediator, IExcelExporter excelExporter, IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询操作日志（GET /monitor/operlog/list）</summary>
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
            operLog.Action, operLog.TraceId), ct));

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
            operLog.Action, operLog.TraceId), ct);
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
        await mediator.Send(new DeleteSysOperLogCommand(ParseIds(operIds)), ct);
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

    private static long[] ParseIds(string ids)
        => ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
}
