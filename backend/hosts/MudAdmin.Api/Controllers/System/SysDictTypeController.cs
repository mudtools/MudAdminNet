using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 字典类型控制器（对应源 SysDictTypeController，/system/dict/type 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;（code/msg/data）；权限码与源 @SaCheckPermission 一致；
/// 校验/唯一性/已分配保护在 Application/Domain 层，控制器只做绑定与转发。
/// </summary>
[ApiController]
[OperLog("字典类型")]
[Route("system/dict/type")]
[Authorize]
public sealed class SysDictTypeController(IMediator mediator, IExcelExporter excelExporter, IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询字典类型列表（GET /system/dict/type/list）</summary>
    [OperLog("字典类型", BusinessType.Query, Action = "查询字典类型列表", Target = "字典类型")]
    [HttpGet("list")]
    [RequirePermission("system:dict:list")]
    public async Task<R<PageResult<SysDictTypeVo>>> List(
        [FromQuery] string? dictName,
        [FromQuery] string? dictType,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDictTypePageQuery(page, dictName, dictType, keyword), ct));

    /// <summary>导出字典类型（POST /system/dict/type/export）</summary>
    [HttpPost("export")]
    [RequirePermission("system:dict:export")]
    [OperLog("字典类型", BusinessType.Export, Action = "导出字典类型", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] string? dictName, [FromQuery] string? dictType,
        [FromQuery] string? keyword, CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysDictTypeExportQuery(dictName, dictType, keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "字典类型", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("字典类型"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>根据字典ID获取字典类型详细信息（GET /system/dict/type/{dictId}）</summary>
    [OperLog("字典类型", BusinessType.Query, Action = "查询字典类型详情", Target = "字典类型", TargetRouteKey = "dictId")]
    [HttpGet("{dictId:long}")]
    [RequirePermission("system:dict:query")]
    public async Task<R<SysDictTypeVo?>> GetInfo(long dictId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDictTypeQuery(dictId), ct));

    /// <summary>新增字典类型（POST /system/dict/type；唯一校验 + 回填空列表缓存）</summary>
    [HttpPost]
    [RequirePermission("system:dict:add")]
    [OperLog("字典类型", BusinessType.Insert, Action = "新增字典类型", Target = "字典类型")]
    public async Task<R<object?>> Add([FromBody] SysDictTypeBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysDictTypeCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改字典类型（PUT /system/dict/type；唯一校验 + 子表级联 + 缓存一致性）</summary>
    [HttpPut]
    [RequirePermission("system:dict:edit")]
    [OperLog("字典类型", BusinessType.Update, Action = "修改字典类型", Target = "字典类型")]
    public async Task<R<object?>> Edit([FromBody] SysDictTypeBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysDictTypeCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除字典类型（DELETE /system/dict/type/{dictIds}，逗号分隔；已分配类型禁止删除）</summary>
    [HttpDelete("{dictIds}")]
    [RequirePermission("system:dict:remove")]
    [OperLog("字典类型", BusinessType.Delete, Action = "删除字典类型", Target = "字典类型", TargetRouteKey = "dictIds")]
    public async Task<R<object?>> Remove([FromRoute] string dictIds, CancellationToken ct)
    {
        var ids = IdListUtils.ParseLongIds(dictIds);
        await mediator.Send(new DeleteSysDictTypeCommand(ids), ct);
        return R.Ok();
    }

    /// <summary>刷新字典缓存（DELETE /system/dict/type/refreshCache；源端携带 @Lock4j，清缓存幂等可省略锁）</summary>
    [HttpDelete("refreshCache")]
    [RequirePermission("system:dict:remove")]
    [OperLog("字典类型", BusinessType.Clean, Action = "刷新字典缓存")]
    public async Task<R<object?>> RefreshCache(CancellationToken ct)
    {
        await mediator.Send(new ResetDictCacheCommand(), ct);
        return R.Ok();
    }

    /// <summary>获取字典类型下拉选择列表（GET /system/dict/type/optionselect；源端无权限注解）</summary>
    [OperLog("字典类型", BusinessType.Query, Action = "查询字典类型选项", Target = "字典类型")]
    [HttpGet("optionselect")]
    public async Task<R<IReadOnlyList<SysDictTypeVo>>> Optionselect(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDictTypeOptionsQuery(), ct));
}