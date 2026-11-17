using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos.Tool;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Api.Filters;
using RuoYi.Application.Tool;
using RuoYi.SharedKernel.Domain;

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

    // TODO(gen-import)：POST /tool/gen/importTable?tables= → 落 gen_table/gen_table_column（需先建聚合与映射）。
    // TODO(gen-preview)：GET /tool/gen/preview/{tableId} → 模板渲染（velocity → 自研模板层）。
    // TODO(gen-download)：GET /tool/gen/download/{tableName} → zip 打包（System.IO.Compression）。
    // TODO(gen-list)：GET /tool/gen/list、{tableId}、PUT、DELETE、synchDb。
}
