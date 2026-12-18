using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;

using System.Globalization;

using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 字典数据控制器（/system/dict/data 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;（code/msg/data）；权限码与源 @SaCheckPermission 一致；
/// 校验/唯一性在 Application/Domain 层，控制器只做绑定与转发。
/// </summary>
[ApiController]
[OperLog("字典数据")]
[Route("system/dict/data")]
[Authorize]
public sealed class SysDictDataController(IMediator mediator, IExcelExporter excelExporter, IExportNaming exportNaming,
    IDictChangeNotifier dictChangeNotifier) : ControllerBase
{
    /// <summary>批量查询单次允许的最大字典类型数，防止超长 IN 查询与 URL</summary>
    private const int MaxBatchDictTypes = 50;

    /// <summary>分页查询字典数据列表（GET /system/dict/data/list）</summary>
    [OperLog("字典数据", BusinessType.Query, Action = "查询字典数据列表", Target = "字典数据")]
    [HttpGet("list")]
    [RequirePermission("system:dict:list")]
    public async Task<R<PageResult<SysDictDataVo>>> List(
        [FromQuery] int? dictSort,
        [FromQuery] string? dictLabel,
        [FromQuery] string? dictType,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDictDataPageQuery(page, dictSort, dictLabel, dictType, keyword), ct));

    /// <summary>导出字典数据（POST /system/dict/data/export）</summary>
    [HttpPost("export")]
    [RequirePermission("system:dict:export")]
    [OperLog("字典数据", BusinessType.Export, Action = "导出字典数据", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] int? dictSort, [FromQuery] string? dictLabel,
        [FromQuery] string? dictType, [FromQuery] string? keyword, CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysDictDataExportQuery(dictSort, dictLabel, dictType, keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "字典数据", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("字典数据"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>根据字典编码获取字典数据详细信息（GET /system/dict/data/{dictCode}）</summary>
    [OperLog("字典数据", BusinessType.Query, Action = "查询字典数据详情", Target = "字典数据", TargetRouteKey = "dictCode")]
    [HttpGet("{dictCode:long}")]
    [RequirePermission("system:dict:query")]
    public async Task<R<SysDictDataVo?>> GetInfo(long dictCode, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDictDataQuery(dictCode), ct));

    /// <summary>
    /// 根据字典类型查询字典数据信息（GET /system/dict/data/type/{dictType}；源端无权限注解，
    /// 缓存优先 sys_dict:{type}，未命中查询并回填；无数据返回空列表）。
    /// </summary>
    [OperLog("字典数据", BusinessType.Query, Action = "查询字典数据", Target = "字典数据", TargetRouteKey = "dictType")]
    [HttpGet("type/{dictType}")]
    // 字典选项是登录即可读的公共下拉数据（工作流表单、业务端表单共用），缺省策略只放行 admin/pc 会把业务端拒成 403
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<IReadOnlyList<SysDictDataVo>>> DictType(string dictType, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDictDataByTypeQuery(dictType), ct));

    /// <summary>
    /// 按多个字典类型批量查询字典数据（GET /system/dict/data/types?dictTypes=a,b,c；
    /// 与单类型同权限：登录可读的公共下拉数据；按类型分组返回，无数据的类型返回空列表）。
    /// 用于页面一次拉取多个字典，减少并发请求次数。
    /// </summary>
    [OperLog("字典数据", BusinessType.Query, Action = "批量查询字典数据", Target = "字典数据")]
    [HttpGet("types")]
    // 与单类型端点保持一致：公共下拉数据，缺省策略会把业务端/APP 拒成 403
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>>> DictTypes(
        [FromQuery] string? dictTypes, CancellationToken ct)
    {
        var types = (dictTypes ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (types.Length > MaxBatchDictTypes)
        {
            return R.Fail<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>>(
                "单次最多查询 " + MaxBatchDictTypes + " 个字典类型");
        }

        return R.Ok(await mediator.Send(new GetDictDataByTypesQuery(types), ct));
    }

    /// <summary>
    /// 查询字典全局版本（GET /system/dict/data/version；与单类型同权限：登录可读的公共数据）。
    /// 在线端定期/重连时比对版本号，发现变更即失效本地内存缓存。
    /// </summary>
    [OperLog("字典数据", BusinessType.Query, Action = "查询字典版本", Target = "字典数据")]
    [HttpGet("version")]
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<string>> Version(CancellationToken ct)
        => R.Ok((await dictChangeNotifier.GetVersionAsync(ct)).ToString(CultureInfo.InvariantCulture));

    /// <summary>新增字典数据（POST /system/dict/data；唯一校验 + 按 type 回填缓存）</summary>
    [HttpPost]
    [RequirePermission("system:dict:add")]
    [OperLog("字典数据", BusinessType.Insert, Action = "新增字典数据", Target = "字典数据")]
    public async Task<R<object?>> Add([FromBody] SysDictDataBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysDictDataCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改字典数据（PUT /system/dict/data；唯一校验 + 按 type 回填缓存）</summary>
    [HttpPut]
    [RequirePermission("system:dict:edit")]
    [OperLog("字典数据", BusinessType.Update, Action = "修改字典数据", Target = "字典数据")]
    public async Task<R<object?>> Edit([FromBody] SysDictDataBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysDictDataCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除字典数据（DELETE /system/dict/data/{dictCodes}，逗号分隔；逐项失效 type 缓存）</summary>
    [HttpDelete("{dictCodes}")]
    [RequirePermission("system:dict:remove")]
    [OperLog("字典数据", BusinessType.Delete, Action = "删除字典数据", Target = "字典数据", TargetRouteKey = "dictCodes")]
    public async Task<R<object?>> Remove([FromRoute] string dictCodes, CancellationToken ct)
    {
        var ids = dictCodes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        await mediator.Send(new DeleteSysDictDataCommand(ids), ct);
        return R.Ok();
    }
}