using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.Tool;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Application.Tool;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;


namespace MudAdmin.Api.Controllers.Tool;

/// <summary>
/// 代码生成控制器（对应源 GenController，/tool/gen 路由 1:1）。
/// M4 分步交付：库表发现/导入/配置/预览/下载/同步/批量生成已具备，契约与源端对齐。
/// </summary>
[ApiController]
[OperLog("代码生成")]
[Route("tool/gen")]
[Authorize]
public sealed class GenController(IMediator mediator) : ControllerBase
{
    /// <summary>查询当前库可导入的表（GET /tool/gen/db/list；已导入表与系统前缀表不展示）</summary>
    [OperLog("代码生成", BusinessType.Other, Action = "查询可导入表", Target = "代码生成")]
    [HttpGet("db/list")]
    [RequirePermission("tool:gen:list")]
    public async Task<R<PageResult<GenTableDbVo>>> DbList(
        [FromQuery] string? tableName,
        [FromQuery] string? tableComment,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenDbTableListQuery(tableName, tableComment, page, keyword), ct));

    /// <summary>已导入表分页（GET /tool/gen/list；默认 update_time 倒序）</summary>
    [OperLog("代码生成", BusinessType.Other, Action = "查询已导入表", Target = "代码生成")]
    [HttpGet("list")]
    [RequirePermission("tool:gen:list")]
    public async Task<R<PageResult<GenTableVo>>> List(
        [FromQuery] string? tableName,
        [FromQuery] string? tableComment,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenTablePageQuery(page, tableName, tableComment,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    /// <summary>表与字段详情（GET /tool/gen/{tableId}；返回 {info, rows} 包装）</summary>
    [OperLog("代码生成", BusinessType.Other, Action = "查询表详情", Target = "代码生成", TargetRouteKey = "tableId")]
    [HttpGet("{tableId:long}")]
    [RepeatSubmit]
    [RequirePermission("tool:gen:query")]
    public async Task<R<GenTableInfoVo?>> GetInfo(long tableId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenTableQuery(tableId), ct));

    /// <summary>字段列表（GET /tool/gen/column/{tableId}；按 sort 升序）</summary>
    [OperLog("代码生成", BusinessType.Other, Action = "查询字段列表", Target = "代码生成", TargetRouteKey = "tableId")]
    [HttpGet("column/{tableId:long}")]
    [RequirePermission("tool:gen:list")]
    public async Task<R<PageResult<GenTableColumnVo>>> ColumnList(long tableId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenTableColumnListQuery(tableId), ct));

    /// <summary>导入数据库表（POST /tool/gen/importTable?tables=a,b；dataName 缺省为主数据源 master）</summary>
    [HttpPost("importTable")]
    [RepeatSubmit]
    [OperLog("代码生成", BusinessType.Import, Action = "导入表")]
    [RequirePermission("tool:gen:import")]
    public async Task<R<string>> ImportTable([FromQuery] string tables, [FromQuery] string? dataName,
        CancellationToken ct)
    {
        var names = tables.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return R.Ok(await mediator.Send(new ImportGenTableCommand(names, dataName), ct));
    }

    /// <summary>修改生成配置（PUT /tool/gen；表配置 + 列配置整体替换）</summary>
    [HttpPut]
    [RepeatSubmit]
    [OperLog("代码生成", BusinessType.Update, Action = "修改生成配置")]
    [RequirePermission("tool:gen:edit")]
    public async Task<R<object?>> Edit([FromBody] GenTableVo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateGenTableCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除生成表（DELETE /tool/gen/{tableIds}，逗号分隔）</summary>
    [HttpDelete("{tableIds}")]
    [OperLog("代码生成", BusinessType.Delete, Action = "删除生成记录", Target = "代码生成", TargetRouteKey = "tableIds")]
    [RequirePermission("tool:gen:remove")]
    public async Task<R<object?>> Remove([FromRoute] string tableIds, CancellationToken ct)
    {
        var ids = IdListUtils.ParseLongIds(tableIds);
        await mediator.Send(new DeleteGenTableCommand(ids), ct);
        return R.Ok();
    }

    /// <summary>同步表结构（GET /tool/gen/synchDb/{tableId}；保留人工列配置）</summary>
    [HttpGet("synchDb/{tableId:long}")]
    [OperLog("代码生成", BusinessType.Update, Action = "同步表结构")]
    [RequirePermission("tool:gen:edit")]
    public async Task<R<object?>> SynchDb(long tableId, CancellationToken ct)
    {
        await mediator.Send(new SyncGenTableCommand(tableId), ct);
        return R.Ok();
    }

    /// <summary>生成预览（GET /tool/gen/preview/{tableId}；返回「产物路径 → 渲染内容」）</summary>
    [OperLog("代码生成", BusinessType.Other, Action = "预览生成代码", Target = "代码生成", TargetRouteKey = "tableId", IsSaveResponseData = false)]
    [HttpGet("preview/{tableId:long}")]
    [RequirePermission("tool:gen:preview")]
    public async Task<R<IReadOnlyDictionary<string, string>>> Preview(long tableId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenPreviewQuery(tableId), ct));

    /// <summary>下载生成代码（GET /tool/gen/download/{tableId}；zip 压缩包）</summary>
    [HttpGet("download/{tableId:long}")]
    [OperLog("代码生成", BusinessType.GenCode, Action = "下载生成代码", IsSaveResponseData = false)]
    [RequirePermission("tool:gen:code")]
    public async Task<FileContentResult> Download(long tableId, CancellationToken ct)
    {
        var result = await mediator.Send(new GetGenDownloadQuery(tableId), ct);
        return new FileContentResult(result.Content, "application/zip") { FileDownloadName = result.FileName };
    }

    /// <summary>批量下载生成代码（GET /tool/gen/batchGenCode?tableIdStr=1,2；合并为一个 zip）</summary>
    [HttpGet("batchGenCode")]
    [OperLog("代码生成", BusinessType.GenCode, Action = "批量生成代码", IsSaveResponseData = false)]
    [RequirePermission("tool:gen:code")]
    public async Task<FileContentResult> BatchGenCode([FromQuery] string? tableIdStr, CancellationToken ct)
    {
        var ids = (tableIdStr ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        var result = await mediator.Send(new GetGenBatchDownloadQuery(ids), ct);
        return new FileContentResult(result.Content, "application/zip") { FileDownloadName = result.FileName };
    }

    /// <summary>当前可用数据源名称（GET /tool/gen/getDataNames；单数据源固定 master）</summary>
    [OperLog("代码生成", BusinessType.Other, Action = "查询数据源名称", Target = "代码生成")]
    [HttpGet("getDataNames")]
    [RequirePermission("tool:gen:list")]
    public async Task<R<IReadOnlyList<string>>> GetDataNames(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenDataNamesQuery(), ct));
}