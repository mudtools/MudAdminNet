using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Pdf;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 通知公告控制器（对应源 SysNoticeController，/system/notice 路由 1:1 复刻）。
/// 公告广播（源端 push 在线用户）随推送通道落地后补入 Application 层，不影响落库契约。
/// </summary>
[ApiController]
[OperLog("通知公告")]
[Route("system/notice")]
[Authorize]
public sealed class SysNoticeController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IPdfExporter pdfExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询公告列表（GET /system/notice/list）</summary>
    [OperLog("通知公告", BusinessType.Other, Action = "查询公告列表", Target = "公告")]
    [HttpGet("list")]
    [RequirePermission("system:notice:list")]
    public async Task<R<PageResult<SysNoticeVo>>> List([FromQuery] SysNoticeBo notice, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysNoticePageQuery(page, notice.NoticeTitle, notice.NoticeType,
            notice.Status, null, keyword), ct));

    /// <summary>导出公告（POST /system/notice/export）</summary>
    [HttpPost("export")]
    [RequirePermission("system:notice:export")]
    [OperLog("通知公告", BusinessType.Export, Action = "导出公告", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] SysNoticeBo notice, [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysNoticeExportQuery(notice.NoticeTitle, notice.NoticeType,
            notice.Status, null, keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "通知公告", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("通知公告"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>导出公告 PDF（POST /system/notice/exportPdf；筛选与 Excel 一致）</summary>
    [HttpPost("exportPdf")]
    [RequirePermission("system:notice:export")]
    [OperLog("通知公告", BusinessType.Export, Action = "导出公告PDF", IsSaveResponseData = false)]
    public async Task<FileContentResult> ExportPdf([FromQuery] SysNoticeBo notice, [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysNoticeExportQuery(notice.NoticeTitle, notice.NoticeType,
            notice.Status, null, keyword), ct);
        var content = await pdfExporter.ExportAsync(rows, "通知公告", ct);
        var file = new PdfFile(content, exportNaming.Timestamped("通知公告"));
        return File(file.Content, PdfFile.ContentType, file.FileName);
    }

    /// <summary>公告详情（GET /system/notice/{noticeId}）</summary>
    [OperLog("通知公告", BusinessType.Other, Action = "查询公告详情", Target = "公告", TargetRouteKey = "noticeId")]
    [HttpGet("{noticeId:long}")]
    [RequirePermission("system:notice:query")]
    public async Task<R<SysNoticeVo?>> GetInfo(long noticeId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysNoticeQuery(noticeId), ct));

    /// <summary>新增公告（POST /system/notice）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("system:notice:add")]
    [OperLog("通知公告", BusinessType.Insert, Action = "新增公告", Target = "通知公告")]
    public async Task<R<object?>> Add([FromBody] SysNoticeBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysNoticeCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改公告（PUT /system/notice）</summary>
    [HttpPut]
    [RequirePermission("system:notice:edit")]
    [OperLog("通知公告", BusinessType.Update, Action = "修改公告", Target = "通知公告")]
    public async Task<R<object?>> Edit([FromBody] SysNoticeBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysNoticeCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除公告（DELETE /system/notice/{noticeIds}，逗号分隔）</summary>
    [HttpDelete("{noticeIds}")]
    [RequirePermission("system:notice:remove")]
    [OperLog("通知公告", BusinessType.Delete, Action = "删除公告", Target = "通知公告", TargetRouteKey = "noticeIds")]
    public async Task<R<object?>> Remove([FromRoute] string noticeIds, CancellationToken ct)
    {
        var ids = IdListUtils.ParseLongIds(noticeIds);
        await mediator.Send(new DeleteSysNoticeCommand(ids), ct);
        return R.Ok();
    }
}
