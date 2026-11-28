using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Pdf;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 单据编号规则控制器（/system/billRule）。
/// 只提供规则维护与试算，不提供任何取号端点：取号只能由服务端写命令经 <c>IBillCodeGenerator</c> 调用。
/// </summary>
[ApiController]
[OperLog("单据规则")]
[Route("system/billRule")]
[Authorize]
public sealed class SysBillRuleController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IPdfExporter pdfExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询规则（GET /system/billRule/list）</summary>
    [OperLog("单据规则", BusinessType.Query, Action = "查询单据规则列表", Target = "单据规则")]
    [HttpGet("list")]
    [RequirePermission("system:billRule:list")]
    public async Task<R<PageResult<SysBillRuleVo>>> List(
        [FromQuery] SysBillRuleBo query,
        [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(
            new GetSysBillRulePageQuery(page, query.Keyword, query.Category, query.Status), ct));

    /// <summary>规则详情（GET /system/billRule/{id}）</summary>
    [OperLog("单据规则", BusinessType.Query, Action = "查询单据规则详情", Target = "单据规则", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("system:billRule:query")]
    public async Task<R<SysBillRuleVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysBillRuleQuery(id), ct));

    /// <summary>规则选择器（GET /system/billRule/options；仅正常状态）</summary>
    [OperLog("单据规则", BusinessType.Query, Action = "查询单据规则选项", Target = "单据规则")]
    [HttpGet("options")]
    [RequirePermission("system:billRule:query")]
    public async Task<R<IReadOnlyList<SysBillRuleOptionVo>>> Options(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysBillRuleOptionsQuery(), ct));

    /// <summary>计数器视图（GET /system/billRule/{id}/sequence；无流水段返回 null）</summary>
    [OperLog("单据规则", BusinessType.Query, Action = "查询单据流水", Target = "单据规则", TargetRouteKey = "id")]
    [HttpGet("{id:long}/sequence")]
    [RequirePermission("system:billRule:query")]
    public async Task<R<SysBillRuleSequenceVo?>> Sequence(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysBillRuleSequenceQuery(id), ct));

    /// <summary>编号试算（POST /system/billRule/preview；只读，不消耗流水）</summary>
    [OperLog("单据规则", BusinessType.Other, Action = "试算编号", Target = "单据规则")]
    [HttpPost("preview")]
    [RequirePermission("system:billRule:query")]
    public async Task<R<BillCodePreviewVo>> Preview([FromBody] BillCodePreviewBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new PreviewBillCodeCommand(body), ct));

    /// <summary>新增规则（POST /system/billRule）</summary>
    [HttpPost]
    [RequirePermission("system:billRule:add")]
    [OperLog("单据规则", BusinessType.Insert, Action = "新增单据规则", Target = "单据规则")]
    public async Task<R<object?>> Add([FromBody] SysBillRuleBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysBillRuleCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改规则（PUT /system/billRule；body 带 version 强 CAS）</summary>
    [HttpPut]
    [RequirePermission("system:billRule:edit")]
    [OperLog("单据规则", BusinessType.Update, Action = "修改单据规则", Target = "单据规则")]
    public async Task<R<object?>> Edit([FromBody] SysBillRuleBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysBillRuleCommand(body), ct);
        return R.Ok();
    }

    /// <summary>启停规则（PUT /system/billRule/changeStatus）</summary>
    [HttpPut("changeStatus")]
    [RequirePermission("system:billRule:edit")]
    [OperLog("单据规则", BusinessType.Update, Action = "启停单据规则", Target = "单据规则")]
    public async Task<R<object?>> ChangeStatus([FromQuery] long id, [FromQuery] string? status,
        [FromQuery] int? version, CancellationToken ct)
    {
        await mediator.Send(new ChangeSysBillRuleStatusCommand(id, status, version), ct);
        return R.Ok();
    }

    /// <summary>删除规则（DELETE /system/billRule/{ids}；已发号或已被已发布表单引用时拒绝）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("system:billRule:remove")]
    [OperLog("单据规则", BusinessType.Delete, Action = "删除单据规则", Target = "单据规则", TargetRouteKey = "ids")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysBillRuleCommand(IdListUtils.ParseLongIds(ids)), ct);
        return R.Ok();
    }

    /// <summary>重置流水（PUT /system/billRule/resetSequence；原因必填并落操作日志）</summary>
    [HttpPut("resetSequence")]
    [RequirePermission("system:billRule:reset")]
    [OperLog("单据规则", BusinessType.Update, Action = "重置单据流水", Target = "单据规则")]
    public async Task<R<object?>> ResetSequence([FromBody] SysBillRuleResetBo body, CancellationToken ct)
    {
        await mediator.Send(new ResetSysBillRuleSequenceCommand(body), ct);
        return R.Ok();
    }

    /// <summary>导出规则（POST /system/billRule/export；筛选与列表一致，不含导入）</summary>
    [HttpPost("export")]
    [RequirePermission("system:billRule:export")]
    [OperLog("单据规则", BusinessType.Export, Action = "导出单据规则", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] SysBillRuleBo query, CancellationToken ct)
    {
        var rows = await mediator.Send(
            new GetSysBillRuleExportQuery(query.Keyword, query.Category, query.Status), ct);
        var content = await excelExporter.ExportAsync(rows, "单据规则", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("单据规则"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>导出单据规则 PDF（POST /system/billRule/exportPdf；筛选与 Excel 一致）</summary>
    [HttpPost("exportPdf")]
    [RequirePermission("system:billRule:export")]
    [OperLog("单据规则", BusinessType.Export, Action = "导出单据规则PDF", IsSaveResponseData = false)]
    public async Task<FileContentResult> ExportPdf([FromQuery] SysBillRuleBo query, CancellationToken ct)
    {
        var rows = await mediator.Send(
            new GetSysBillRuleExportQuery(query.Keyword, query.Category, query.Status), ct);
        var content = await pdfExporter.ExportAsync(rows, "单据规则", ct);
        var file = new PdfFile(content, exportNaming.Timestamped("单据规则"));
        return File(file.Content, PdfFile.ContentType, file.FileName);
    }
}
