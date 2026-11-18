using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Api.Filters;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Api.Controllers.Monitor;

/// <summary>
/// 登录日志控制器（对应源 SysLoginInfoController，/monitor/loginInfo 路由 1:1 复刻）。
/// </summary>
[ApiController]
[OperLog("登录日志")]
[Route("monitor/loginInfo")]
[Authorize]
public sealed class SysLoginInfoController(IMediator mediator, IExcelExporter excelExporter) : ControllerBase
{
    /// <summary>分页查询登录日志（GET /monitor/loginInfo/list）</summary>
    [HttpGet("list")]
    [RequirePermission("monitor:logininfo:list")]
    public async Task<R<PageResult<SysLoginInfoVo>>> List(
        [FromQuery] SysLoginInfoBo loginInfo,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysLoginInfoPageQuery(page, loginInfo.UserName, loginInfo.ClientKey,
            loginInfo.DeviceType, loginInfo.Ipaddr, loginInfo.Status, ParseDate(beginTime), ParseDate(endTime)), ct));

    /// <summary>导出登录日志（POST /monitor/loginInfo/export）</summary>
    [HttpPost("export")]
    [RequirePermission("monitor:logininfo:export")]
    public async Task<FileContentResult> Export([FromQuery] SysLoginInfoBo loginInfo,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysLoginInfoExportQuery(loginInfo.UserName, loginInfo.ClientKey,
            loginInfo.DeviceType, loginInfo.Ipaddr, loginInfo.Status, ParseDate(beginTime),
            ParseDate(endTime)), ct);
        var content = await excelExporter.ExportAsync(rows, "登录日志", ct);
        return Excel.ExcelFileResults.Xlsx(content, Excel.ExcelFileResults.TimestampedName("登录日志"));
    }

    /// <summary>批量删除登录日志（DELETE /monitor/loginInfo/{infoIds}，逗号分隔）</summary>
    [HttpDelete("{infoIds}")]
    [RequirePermission("monitor:logininfo:remove")]
    public async Task<R<object?>> Remove([FromRoute] string infoIds, CancellationToken ct)
    {
        var ids = infoIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        await mediator.Send(new DeleteSysLoginInfoCommand(ids), ct);
        return R.Ok();
    }

    /// <summary>清空登录日志（DELETE /monitor/loginInfo/clean）</summary>
    [HttpDelete("clean")]
    [RequirePermission("monitor:logininfo:remove")]
    public async Task<R<object?>> Clean(CancellationToken ct)
    {
        await mediator.Send(new CleanSysLoginInfoCommand(), ct);
        return R.Ok();
    }

    /// <summary>清除指定账号的登录失败锁定（GET /monitor/loginInfo/unlock/{userName}）</summary>
    [HttpGet("unlock/{userName}")]
    [RequirePermission("monitor:logininfo:unlock")]
    public async Task<R<object?>> Unlock([FromRoute] string userName, CancellationToken ct)
    {
        await mediator.Send(new UnlockLoginAccountCommand(userName), ct);
        return R.Ok();
    }

    private static DateTime? ParseDate(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : DateUtils.Parse(text) ?? DateUtils.Parse(text, DateUtils.DATE_PATTERN);
}
