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
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;


using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 参数配置控制器（对应源 SysConfigController，/system/config 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;（code/msg/data）；权限码与源 @SaCheckPermission 一致；
/// 校验/唯一性/内置参数保护在 Application/Domain 层，控制器只做绑定与转发。
/// </summary>
[ApiController]
[OperLog("参数管理")]
[Route("system/config")]
[Authorize]
public sealed class SysConfigController(IMediator mediator, IExcelExporter excelExporter, IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询参数配置列表（GET /system/config/list）</summary>
    [OperLog("参数管理", BusinessType.Query, Action = "查询参数列表", Target = "参数")]
    [HttpGet("list")]
    [RequirePermission("system:config:list")]
    public async Task<R<PageResult<SysConfigVo>>> List(
        [FromQuery] string? configName,
        [FromQuery] string? configType,
        [FromQuery] string? configKey,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysConfigPageQuery(page, configName, configType, configKey,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    /// <summary>导出参数配置（POST /system/config/export）</summary>
    [HttpPost("export")]
    [RequirePermission("system:config:export")]
    [OperLog("参数管理", BusinessType.Export, Action = "导出参数", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export(
        [FromQuery] string? configName,
        [FromQuery] string? configType,
        [FromQuery] string? configKey,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysConfigExportQuery(configName, configType, configKey,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "参数数据", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("参数数据"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>根据参数编号获取详细信息（GET /system/config/{configId}）</summary>
    [OperLog("参数管理", BusinessType.Query, Action = "查询参数详情", Target = "参数", TargetRouteKey = "configId")]
    [HttpGet("{configId:long}")]
    [RequirePermission("system:config:query")]
    public async Task<R<SysConfigVo?>> GetInfo(long configId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysConfigQuery(configId), ct));

    /// <summary>根据参数键名查询参数值（GET /system/config/configKey/{configKey}；源端无权限注解）</summary>
    [OperLog("参数管理", BusinessType.Query, Action = "查询参数值", Target = "参数", TargetRouteKey = "configKey")]
    // 品牌参数（sys.brand.*）是各端启动即读的公开参数：APP 启动也在读，只放行 pc 会把 APP 拒成 403
    [ClientAccess("admin,biz", "pc,app")]
    [HttpGet("configKey/{configKey}")]
    public async Task<R<string?>> GetConfigKey(string configKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetConfigByKeyQuery(configKey), ct));

    /// <summary>新增参数配置（POST /system/config；唯一键 + 校验 + 缓存回填）</summary>
    [HttpPost]
    [RequirePermission("system:config:add")]
    [OperLog("参数管理", BusinessType.Insert, Action = "新增参数", Target = "参数")]
    public async Task<R<object?>> Add([FromBody] SysConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysConfigCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改参数配置（PUT /system/config；唯一键 + 校验 + 缓存一致性）</summary>
    [HttpPut]
    [RequirePermission("system:config:edit")]
    [OperLog("参数管理", BusinessType.Update, Action = "修改参数", Target = "参数")]
    public async Task<R<object?>> Edit([FromBody] SysConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysConfigCommand(body), ct);
        return R.Ok();
    }

    /// <summary>根据参数键名修改参数配置（PUT /system/config/updateByKey；源端无 @Validated，允许局部字段）</summary>
    [HttpPut("updateByKey")]
    [RequirePermission("system:config:edit")]
    [OperLog("参数管理", BusinessType.Update, Action = "按键修改参数", Target = "参数")]
    public async Task<R<object?>> UpdateByKey([FromBody] SysConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateConfigByKeyCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除参数配置（DELETE /system/config/{configIds}，逗号分隔；内置参数禁止删除）</summary>
    [HttpDelete("{configIds}")]
    [RequirePermission("system:config:remove")]
    [OperLog("参数管理", BusinessType.Delete, Action = "删除参数", Target = "参数", TargetRouteKey = "configIds")]
    public async Task<R<object?>> Remove([FromRoute] string configIds, CancellationToken ct)
    {
        var ids = IdListUtils.ParseLongIds(configIds);
        await mediator.Send(new DeleteSysConfigCommand(ids), ct);
        return R.Ok();
    }

    /// <summary>刷新参数缓存（DELETE /system/config/refreshCache）</summary>
    [HttpDelete("refreshCache")]
    [RequirePermission("system:config:remove")]
    [OperLog("参数管理", BusinessType.Clean, Action = "刷新参数缓存")]
    public async Task<R<object?>> RefreshCache(CancellationToken ct)
    {
        await mediator.Send(new RefreshConfigCacheCommand(), ct);
        return R.Ok();
    }
}