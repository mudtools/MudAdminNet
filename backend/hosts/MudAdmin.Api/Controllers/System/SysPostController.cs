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
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;


using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 岗位控制器（对应源 SysPostController，/system/post 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;；权限码与源 @SaCheckPermission 一致；
/// 唯一性/已分配用户等规则在 Application/Domain 层，控制器只做绑定与转发。
/// </summary>
[ApiController]
[OperLog("岗位管理")]
[Route("system/post")]
[Authorize]
public sealed class SysPostController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IPdfExporter pdfExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询岗位列表（GET /system/post/list）</summary>
    [OperLog("岗位管理", BusinessType.Query, Action = "查询岗位列表", Target = "岗位")]
    [HttpGet("list")]
    [RequirePermission("system:post:list")]
    public async Task<R<PageResult<SysPostVo>>> List(
        [FromQuery] SysPostBo post,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysPostPageQuery(page, post.PostCode, post.PostCategory, post.PostName,
            post.Status, post.DeptId, post.BelongDeptId, QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    /// <summary>导出岗位（POST /system/post/export；筛选条件走 query，数据权限照常生效）</summary>
    [HttpPost("export")]
    [RequirePermission("system:post:export")]
    [OperLog("岗位管理", BusinessType.Export, Action = "导出岗位", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] SysPostBo post,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysPostExportQuery(post.PostCode, post.PostCategory,
            post.PostName, post.Status, post.DeptId, post.BelongDeptId,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "岗位数据", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("岗位数据"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>导出岗位 PDF（POST /system/post/exportPdf；筛选与数据权限与 Excel 一致）</summary>
    [HttpPost("exportPdf")]
    [RequirePermission("system:post:export")]
    [OperLog("岗位管理", BusinessType.Export, Action = "导出岗位PDF", IsSaveResponseData = false)]
    public async Task<FileContentResult> ExportPdf([FromQuery] SysPostBo post,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysPostExportQuery(post.PostCode, post.PostCategory,
            post.PostName, post.Status, post.DeptId, post.BelongDeptId,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct);
        var content = await pdfExporter.ExportAsync(rows, "岗位数据", ct);
        var file = new PdfFile(content, exportNaming.Timestamped("岗位数据"));
        return File(file.Content, PdfFile.ContentType, file.FileName);
    }

    /// <summary>根据岗位编号获取详细信息（GET /system/post/{postId}）</summary>
    [OperLog("岗位管理", BusinessType.Query, Action = "查询岗位详情", Target = "岗位", TargetRouteKey = "postId")]
    [HttpGet("{postId:long}")]
    [RequirePermission("system:post:query")]
    public async Task<R<SysPostVo?>> GetInfo(long postId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysPostQuery(postId), ct));

    /// <summary>新增岗位（POST /system/post；名称/编码唯一校验）</summary>
    [HttpPost]
    [RequirePermission("system:post:add")]
    [OperLog("岗位管理", BusinessType.Insert, Action = "新增岗位", Target = "岗位")]
    public async Task<R<object?>> Add([FromBody] SysPostBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysPostCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改岗位（PUT /system/post；唯一校验 + 已分配用户禁止停用）</summary>
    [HttpPut]
    [RequirePermission("system:post:edit")]
    [OperLog("岗位管理", BusinessType.Update, Action = "修改岗位", Target = "岗位")]
    public async Task<R<object?>> Edit([FromBody] SysPostBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysPostCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除岗位（DELETE /system/post/{postIds}，逗号分隔；已分配岗位禁止删除）</summary>
    [HttpDelete("{postIds}")]
    [RequirePermission("system:post:remove")]
    [OperLog("岗位管理", BusinessType.Delete, Action = "删除岗位", Target = "岗位", TargetRouteKey = "postIds")]
    public async Task<R<object?>> Remove([FromRoute] string postIds, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysPostCommand(IdListUtils.ParseLongIds(postIds)), ct);
        return R.Ok();
    }

    /// <summary>
    /// 岗位选择框列表（GET /system/post/optionselect）：
    /// deptId 优先（含数据权限）；否则按 postIds 查询；均未指定返回空列表（源端语义）。
    /// </summary>
    [OperLog("岗位管理", BusinessType.Query, Action = "查询岗位选项", Target = "岗位")]
    [HttpGet("optionselect")]
    [RequirePermission("system:post:query")]
    public async Task<R<IReadOnlyList<SysPostVo>>> Optionselect(
        [FromQuery] long[]? postIds,
        [FromQuery] long? deptId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysPostOptionsQuery(postIds, deptId), ct));

    /// <summary>岗位筛选用的部门树（GET /system/post/deptTree；节点含 extra.disabled）</summary>
    [OperLog("岗位管理", BusinessType.Query, Action = "查询岗位部门树", Target = "岗位")]
    [HttpGet("deptTree")]
    [RequirePermission("system:post:list")]
    public async Task<R<IReadOnlyList<SysDeptTreeVo>>> DeptTree([FromQuery] SysDeptBo dept, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptTreeQuery(dept.DeptId, dept.ParentId, dept.DeptName,
            dept.DeptCategory, dept.Status, dept.BelongDeptId), ct));

}
