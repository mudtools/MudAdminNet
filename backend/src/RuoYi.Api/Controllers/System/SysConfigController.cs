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

namespace RuoYi.Api.Controllers.System;

/// <summary>
/// 参数配置控制器（对应源 SysConfigController，/system/config 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;（code/msg/data）；权限码与源 @SaCheckPermission 一致；
/// 校验/唯一性/内置参数保护在 Application/Domain 层，控制器只做绑定与转发。
/// </summary>
[ApiController]
[OperLog("参数管理")]
[Route("system/config")]
[Authorize]
public sealed class SysConfigController(IMediator mediator, IExcelExporter excelExporter) : ControllerBase
{
    /// <summary>分页查询参数配置列表（GET /system/config/list）</summary>
    [HttpGet("list")]
    [RequirePermission("system:config:list")]
    public async Task<R<PageResult<SysConfigVo>>> List(
        [FromQuery] string? configName,
        [FromQuery] string? configType,
        [FromQuery] string? configKey,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysConfigPageQuery(page, configName, configType, configKey,
            ParseDate(beginTime), ParseDate(endTime)), ct));

    /// <summary>导出参数配置（POST /system/config/export）</summary>
    [HttpPost("export")]
    [RequirePermission("system:config:export")]
    public async Task<FileContentResult> Export(
        [FromQuery] string? configName,
        [FromQuery] string? configType,
        [FromQuery] string? configKey,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysConfigExportQuery(configName, configType, configKey,
            ParseDate(beginTime), ParseDate(endTime)), ct);
        var content = await excelExporter.ExportAsync(rows, "参数数据", ct);
        return Excel.ExcelFileResults.Xlsx(content, Excel.ExcelFileResults.TimestampedName("参数数据"));
    }
    // （docs §5.5 / WP1.5）落地后随 Excel 工作包补全，避免半成品返回错误契约。

    /// <summary>根据参数编号获取详细信息（GET /system/config/{configId}）</summary>
    [HttpGet("{configId:long}")]
    [RequirePermission("system:config:query")]
    public async Task<R<SysConfigVo?>> GetInfo(long configId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysConfigQuery(configId), ct));

    /// <summary>根据参数键名查询参数值（GET /system/config/configKey/{configKey}；源端无权限注解）</summary>
    [HttpGet("configKey/{configKey}")]
    public async Task<R<string?>> GetConfigKey(string configKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetConfigByKeyQuery(configKey), ct));

    /// <summary>新增参数配置（POST /system/config；唯一键 + 校验 + 缓存回填）</summary>
    [HttpPost]
    [RequirePermission("system:config:add")]
    public async Task<R<object?>> Add([FromBody] SysConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysConfigCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改参数配置（PUT /system/config；唯一键 + 校验 + 缓存一致性）</summary>
    [HttpPut]
    [RequirePermission("system:config:edit")]
    public async Task<R<object?>> Edit([FromBody] SysConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysConfigCommand(body), ct);
        return R.Ok();
    }

    /// <summary>根据参数键名修改参数配置（PUT /system/config/updateByKey；源端无 @Validated，允许局部字段）</summary>
    [HttpPut("updateByKey")]
    [RequirePermission("system:config:edit")]
    public async Task<R<object?>> UpdateByKey([FromBody] SysConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateConfigByKeyCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除参数配置（DELETE /system/config/{configIds}，逗号分隔；内置参数禁止删除）</summary>
    [HttpDelete("{configIds}")]
    [RequirePermission("system:config:remove")]
    public async Task<R<object?>> Remove([FromRoute] string configIds, CancellationToken ct)
    {
        var ids = configIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        await mediator.Send(new DeleteSysConfigCommand(ids), ct);
        return R.Ok();
    }

    /// <summary>刷新参数缓存（DELETE /system/config/refreshCache）</summary>
    [HttpDelete("refreshCache")]
    [RequirePermission("system:config:remove")]
    public async Task<R<object?>> RefreshCache(CancellationToken ct)
    {
        await mediator.Send(new RefreshConfigCacheCommand(), ct);
        return R.Ok();
    }

    /// <summary>解析前端 params[beginTime]/params[endTime]（先完整日期时间，再纯日期）</summary>
    private static DateTime? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        return DateUtils.Parse(text) ?? DateUtils.Parse(text, DateUtils.DATE_PATTERN);
    }
}