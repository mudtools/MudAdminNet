using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Api.Filters;
using RuoYi.Application.System;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Api.Controllers.Monitor;

/// <summary>
/// 操作日志控制器（对应源 SysOperlogController，/monitor/operlog 路由 1:1 复刻）。
/// </summary>
[ApiController]
[Route("monitor/operlog")]
[Authorize]
public sealed class SysOperlogController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询操作日志（GET /monitor/operlog/list）</summary>
    [HttpGet("list")]
    [RequirePermission("monitor:operlog:list")]
    public async Task<R<PageResult<SysOperLogVo>>> List(
        [FromQuery] SysOperLogBo operLog,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOperLogPageQuery(page, operLog.Title, operLog.BusinessType,
            operLog.BusinessTypes, operLog.OperName, operLog.OperIp, operLog.Status,
            ParseDate(beginTime), ParseDate(endTime)), ct));

    // TODO(export)：POST /monitor/operlog/export 待 NPOI 映射层（docs §5.5）。

    /// <summary>批量删除操作日志（DELETE /monitor/operlog/{operIds}，逗号分隔）</summary>
    [HttpDelete("{operIds}")]
    [RequirePermission("monitor:operlog:remove")]
    public async Task<R<object?>> Remove([FromRoute] string operIds, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysOperLogCommand(ParseIds(operIds)), ct);
        return R.Ok();
    }

    /// <summary>清空操作日志（DELETE /monitor/operlog/clean；源端 @Lock4j 幂等清理）</summary>
    [HttpDelete("clean")]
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

    private static DateTime? ParseDate(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : DateUtils.Parse(text) ?? DateUtils.Parse(text, DateUtils.DATE_PATTERN);
}
