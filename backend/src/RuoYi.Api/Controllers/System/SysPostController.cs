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
/// 岗位控制器（对应源 SysPostController，/system/post 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;；权限码与源 @SaCheckPermission 一致；
/// 唯一性/已分配用户等规则在 Application/Domain 层，控制器只做绑定与转发。
/// </summary>
[ApiController]
[OperLog("岗位管理")]
[Route("system/post")]
[Authorize]
public sealed class SysPostController(IMediator mediator, IExcelExporter excelExporter) : ControllerBase
{
    /// <summary>分页查询岗位列表（GET /system/post/list）</summary>
    [HttpGet("list")]
    [RequirePermission("system:post:list")]
    public async Task<R<PageResult<SysPostVo>>> List(
        [FromQuery] SysPostBo post,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysPostPageQuery(page, post.PostCode, post.PostCategory, post.PostName,
            post.Status, post.DeptId, post.BelongDeptId, ParseDate(beginTime), ParseDate(endTime)), ct));

    /// <summary>导出岗位（POST /system/post/export；筛选条件走 query，数据权限照常生效）</summary>
    [HttpPost("export")]
    [RequirePermission("system:post:export")]
    public async Task<FileContentResult> Export([FromQuery] SysPostBo post,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysPostExportQuery(post.PostCode, post.PostCategory,
            post.PostName, post.Status, post.DeptId, post.BelongDeptId,
            ParseDate(beginTime), ParseDate(endTime)), ct);
        var content = await excelExporter.ExportAsync(rows, "岗位数据", ct);
        return Excel.ExcelFileResults.Xlsx(content, Excel.ExcelFileResults.TimestampedName("岗位数据"));
    }
    // （docs §5.5）落地后随 Excel 工作包补全，避免半成品返回错误契约。

    /// <summary>根据岗位编号获取详细信息（GET /system/post/{postId}）</summary>
    [HttpGet("{postId:long}")]
    [RequirePermission("system:post:query")]
    public async Task<R<SysPostVo?>> GetInfo(long postId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysPostQuery(postId), ct));

    /// <summary>新增岗位（POST /system/post；名称/编码唯一校验）</summary>
    [HttpPost]
    [RequirePermission("system:post:add")]
    public async Task<R<object?>> Add([FromBody] SysPostBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysPostCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改岗位（PUT /system/post；唯一校验 + 已分配用户禁止停用）</summary>
    [HttpPut]
    [RequirePermission("system:post:edit")]
    public async Task<R<object?>> Edit([FromBody] SysPostBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysPostCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除岗位（DELETE /system/post/{postIds}，逗号分隔；已分配岗位禁止删除）</summary>
    [HttpDelete("{postIds}")]
    [RequirePermission("system:post:remove")]
    public async Task<R<object?>> Remove([FromRoute] string postIds, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysPostCommand(ParseIds(postIds)), ct);
        return R.Ok();
    }

    /// <summary>
    /// 岗位选择框列表（GET /system/post/optionselect）：
    /// deptId 优先（含数据权限）；否则按 postIds 查询；均未指定返回空列表（源端语义）。
    /// </summary>
    [HttpGet("optionselect")]
    [RequirePermission("system:post:query")]
    public async Task<R<IReadOnlyList<SysPostVo>>> Optionselect(
        [FromQuery] long[]? postIds,
        [FromQuery] long? deptId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysPostOptionsQuery(postIds, deptId), ct));

    /// <summary>岗位筛选用的部门树（GET /system/post/deptTree；节点含 extra.disabled）</summary>
    [HttpGet("deptTree")]
    [RequirePermission("system:post:list")]
    public async Task<R<IReadOnlyList<SysDeptTreeVo>>> DeptTree([FromQuery] SysDeptBo dept, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptTreeQuery(dept.DeptId, dept.ParentId, dept.DeptName,
            dept.DeptCategory, dept.Status, dept.BelongDeptId), ct));

    /// <summary>逗号分隔 id 串解析（源 @PathVariable Long[] 的等价绑定）</summary>
    private static long[] ParseIds(string ids)
        => ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();

    /// <summary>解析前端 params[beginTime]/params[endTime]（先完整日期时间，再纯日期）</summary>
    private static DateTime? ParseDate(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : DateUtils.Parse(text) ?? DateUtils.Parse(text, DateUtils.DATE_PATTERN);
}
