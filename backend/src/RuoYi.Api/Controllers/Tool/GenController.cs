using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos.Tool;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Api.Filters;
using RuoYi.Application.Tool;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Utils;

namespace RuoYi.Api.Controllers.Tool;

/// <summary>
/// 代码生成控制器（对应源 GenController，/tool/gen 路由）。
/// M4 分步交付：本批先落地「库表发现」；importTable/预览/下载/同步 随模板层后续提交。
/// </summary>
[ApiController]
[OperLog("代码生成")]
[Route("tool/gen")]
[Authorize]
public sealed class GenController(IMediator mediator) : ControllerBase
{
    /// <summary>查询当前库可导入的表（GET /tool/gen/db/list）</summary>
    [HttpGet("db/list")]
    [RequirePermission("tool:gen:list")]
    public async Task<R<PageResult<GenTableDbVo>>> DbList(
        [FromQuery] string? tableName,
        [FromQuery] string? tableComment,
        [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenDbTableListQuery(tableName, tableComment, page), ct));

    /// <summary>已导入表分页（GET /tool/gen/list）</summary>
    [HttpGet("list")]
    [RequirePermission("tool:gen:list")]
    public async Task<R<PageResult<GenTableVo>>> List(
        [FromQuery] string? tableName,
        [FromQuery] string? tableComment,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenTablePageQuery(page, tableName, tableComment,
            ParseDate(beginTime), ParseDate(endTime)), ct));

    /// <summary>表详情（GET /tool/gen/{tableId}；含列定义）</summary>
    [HttpGet("{tableId:long}")]
    [RequirePermission("tool:gen:query")]
    public async Task<R<GenTableVo?>> GetInfo(long tableId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenTableQuery(tableId), ct));

    /// <summary>导入数据库表（POST /tool/gen/importTable?tables=a,b；已导入则汇总提示）</summary>
    [HttpPost("importTable")]
    [RequirePermission("tool:gen:import")]
    public async Task<R<string>> ImportTable([FromQuery] string tables, CancellationToken ct)
    {
        var names = tables.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return R.Ok(await mediator.Send(new ImportGenTableCommand(names), ct));
    }

    /// <summary>修改生成配置（PUT /tool/gen；表配置 + 列配置整体替换）</summary>
    [HttpPut]
    [RequirePermission("tool:gen:edit")]
    public async Task<R<object?>> Edit([FromBody] GenTableVo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateGenTableCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除生成表（DELETE /tool/gen/{tableIds}，逗号分隔）</summary>
    [HttpDelete("{tableIds}")]
    [RequirePermission("tool:gen:remove")]
    public async Task<R<object?>> Remove([FromRoute] string tableIds, CancellationToken ct)
    {
        var ids = tableIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        await mediator.Send(new DeleteGenTableCommand(ids), ct);
        return R.Ok();
    }

    /// <summary>同步表结构（GET /tool/gen/synchDb/{tableName}；保留人工列配置）</summary>
    [HttpGet("synchDb/{tableName}")]
    [RequirePermission("tool:gen:edit")]
    public async Task<R<object?>> SynchDb([FromRoute] string tableName, CancellationToken ct)
    {
        await mediator.Send(new SyncGenTableCommand(tableName), ct);
        return R.Ok();
    }

    /// <summary>生成预览（GET /tool/gen/preview/{tableId}；返回「产物路径 → 渲染内容」）</summary>
    [HttpGet("preview/{tableId:long}")]
    [RequirePermission("tool:gen:preview")]
    public async Task<R<IReadOnlyDictionary<string, string>>> Preview(long tableId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetGenPreviewQuery(tableId), ct));

    /// <summary>下载生成代码（GET /tool/gen/download/{tableName}；zip 压缩包）</summary>
    [HttpGet("download/{tableName}")]
    [RequirePermission("tool:gen:code")]
    public async Task<IActionResult> Download([FromRoute] string tableName, CancellationToken ct)
    {
        var result = await mediator.Send(new GetGenDownloadQuery(tableName), ct);
        return new FileContentResult(result.Content, "application/zip") { FileDownloadName = result.FileName };
    }

    // TODO(gen-templates)：补齐仓储/DTO/控制器/前端 api/store/view 模板（同一模板字典登记即可自动进入预览与下载）。

    private static DateTime? ParseDate(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? null
            : DateUtils.Parse(text) ?? DateUtils.Parse(text, DateUtils.DATE_PATTERN);
}
