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

    // TODO(gen-config)：PUT /tool/gen（改生成配置含列）、DELETE /tool/gen/{tableIds}、GET /tool/gen/synchDb/{tableName}。
    // TODO(gen-preview)：GET /tool/gen/preview/{tableId} → 模板渲染（后续 4.3：Scriban 模板层）。
    // TODO(gen-download)：GET /tool/gen/download/{tableName} → zip 打包（System.IO.Compression）。

    private static DateTime? ParseDate(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? null
            : DateUtils.Parse(text) ?? DateUtils.Parse(text, DateUtils.DATE_PATTERN);
}
