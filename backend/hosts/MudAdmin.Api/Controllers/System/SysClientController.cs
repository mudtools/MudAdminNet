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
/// 客户端管理控制器（对应源 SysClientController，/system/client 路由 1:1 复刻）。
/// 规则串（授权类型/访问路径/IP 白名单）归一化在 Domain.SysClient；key 唯一校验在应用层。
/// </summary>
[ApiController]
[OperLog("客户端管理")]
[Route("system/client")]
[Authorize]
public sealed class SysClientController(IMediator mediator, IExcelExporter excelExporter, IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询客户端列表（GET /system/client/list）</summary>
    [OperLog("客户端管理", BusinessType.Other, Action = "查询客户端列表", Target = "客户端")]
    [HttpGet("list")]
    [RequirePermission("system:client:list")]
    public async Task<R<PageResult<SysClientVo>>> List([FromQuery] SysClientBo client, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysClientPageQuery(page, client.ClientId, client.ClientKey,
            client.DeviceType, client.Status, keyword), ct));

    /// <summary>导出客户端（POST /system/client/export；筛选条件走 query）</summary>
    [HttpPost("export")]
    [RequirePermission("system:client:export")]
    [OperLog("客户端管理", BusinessType.Export, Action = "导出客户端", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] SysClientBo client, [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysClientExportQuery(client.ClientId, client.ClientKey,
            client.DeviceType, client.Status, keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "客户端管理", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("客户端管理"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>客户端详情（GET /system/client/{id}）</summary>
    [OperLog("客户端管理", BusinessType.Other, Action = "查询客户端详情", Target = "客户端", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("system:client:query")]
    public async Task<R<SysClientVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysClientQuery(id), ct));

    /// <summary>新增客户端（POST /system/client）</summary>
    [HttpPost]
    [RequirePermission("system:client:add")]
    [OperLog("客户端管理", BusinessType.Insert, Action = "新增客户端", Target = "客户端")]
    public async Task<R<object?>> Add([FromBody] SysClientBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysClientCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改客户端（PUT /system/client）</summary>
    [HttpPut]
    [RequirePermission("system:client:edit")]
    [OperLog("客户端管理", BusinessType.Update, Action = "修改客户端", Target = "客户端")]
    public async Task<R<object?>> Edit([FromBody] SysClientBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysClientCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改客户端状态（PUT /system/client/changeStatus）</summary>
    [HttpPut("changeStatus")]
    [RequirePermission("system:client:edit")]
    [OperLog("客户端管理", BusinessType.Update, Action = "客户端状态变更", Target = "客户端")]
    public async Task<R<object?>> ChangeStatus([FromBody] SysClientBo body, CancellationToken ct)
    {
        await mediator.Send(new ChangeSysClientStatusCommand(body), ct);
        return R.Ok();
    }

    /// <summary>批量删除客户端（DELETE /system/client/{ids}，逗号分隔）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("system:client:remove")]
    [OperLog("客户端管理", BusinessType.Delete, Action = "删除客户端", Target = "客户端", TargetRouteKey = "ids")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        var parsed = IdListUtils.ParseLongIds(ids);
        await mediator.Send(new DeleteSysClientCommand(parsed), ct);
        return R.Ok();
    }
}
