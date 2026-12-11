using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// AI 技能包（Claude Skills 兼容）：ZIP 导入、启停、删除与查询。
/// 上传走共享 OSS 存储（对象前缀 ai-skill）；同名同内容幂等，不同内容升版新建版本行；
/// 正文为不可变版本快照，运行期按发布冻结的版本行 ID 读取。
/// </summary>
[ApiController]
[OperLog("AI 技能包")]
[Route("ai/skill-package")]
[Authorize]
public sealed class AiSkillPackageController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询（GET /ai/skill-package/list）：按名称聚合展示最新版本，真分页</summary>
    [HttpGet("list")]
    [OperLog("AI 技能包", BusinessType.Query, Action = "查询技能包列表", Target = "技能包")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<PageResult<AiSkillPackageVo>>> List([FromQuery] PageQuery page,
        [FromQuery] string? name,
        [FromQuery] string? status,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillPackageListQuery(page, name, status,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime)), ct));

    /// <summary>
    /// 原 ZIP 下载地址（GET /ai/skill-package/{id}/download）：presigned URL（本地存储回直链）。
    /// 前端拿到地址后自行 <c>window.open</c>，避免把令牌带进浏览器导航。
    /// </summary>
    [HttpGet("{id:long}/download")]
    [OperLog("AI 技能包", BusinessType.Query, Action = "下载技能包源文件", Target = "技能包", TargetRouteKey = "id", IsSaveResponseData = false)]
    [RequirePermission("ai:skill:list")]
    public async Task<R<string>> Download(long id, [FromQuery] int? expireSeconds, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillPackageDownloadUrlQuery(id, expireSeconds), ct));

    /// <summary>详情（GET /ai/skill-package/{id}）；返回该版本行的冻结正文与资源摘要。</summary>
    [HttpGet("{id:long}")]
    [OperLog("AI 技能包", BusinessType.Query, Action = "查询技能包详情", Target = "技能包", TargetRouteKey = "id")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<AiSkillPackageVo>> GetInfo(long id, CancellationToken ct)
    {
        var vo = await mediator.Send(new GetAiSkillPackageQuery(id), ct);
        if (vo is null)
        {
            throw new ServiceException("技能包不存在");
        }
        return R.Ok(vo);
    }

    /// <summary>版本历史（GET /ai/skill-package/versions/{id}）：以给定 ID 的技能为范围，返回其全部未删除版本</summary>
    [HttpGet("versions/{id:long}")]
    [OperLog("AI 技能包", BusinessType.Query, Action = "查询技能包版本历史", Target = "技能包", TargetRouteKey = "id")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<IReadOnlyList<AiSkillVersionVo>>> Versions(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillPackageVersionsQuery(id), ct));

    /// <summary>引用影响面（GET /ai/skill-package/references/{id}）：哪些智能体的哪些版本绑定了该技能包</summary>
    [HttpGet("references/{id:long}")]
    [OperLog("AI 技能包", BusinessType.Query, Action = "查询技能包引用", Target = "技能包", TargetRouteKey = "id")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<IReadOnlyList<AiSkillReferenceVo>>> References(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillPackageReferencesQuery(id), ct));

    /// <summary>
    /// 上传技能包 ZIP（POST /ai/skill-package/upload，multipart 字段名 file）。
    /// 同名同内容幂等返回既有版本；不同内容在同一名称下升版（version 递增）；
    /// <paramref name="changeNote"/> 作为版本备注可选。
    /// </summary>
    [HttpPost("upload")]
    [OperLog("AI 技能包", BusinessType.Insert, Action = "上传技能包", Target = "技能包")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<AiSkillUploadResult>> Upload([FromForm] IFormFile file,
        [FromForm] string? changeNote, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("技能包文件不能为空");
        }
        using var memory = new MemoryStream();
        await file.CopyToAsync(memory, ct);
        return R.Ok(await mediator.Send(
            new UploadAiSkillPackageCommand(file.FileName, file.ContentType, memory.ToArray(), changeNote), ct));
    }

    /// <summary>启停（PUT /ai/skill-package/status，body.scope=package|version，缺省整包）</summary>
    [HttpPut("status")]
    [OperLog("AI 技能包", BusinessType.Update, Action = "启停技能包", Target = "技能包", ExcludeParamNames = "ids")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<object?>> SetStatus([FromBody] AiSkillPackageStatusBo body, CancellationToken ct)
    {
        if (body.Ids.Length == 0)
        {
            throw new ServiceException("技能包 ID 不能为空");
        }
        await mediator.Send(new SetAiSkillPackageStatusCommand(body.Ids, body.Status,
            body.Scope ?? AiSkillScopes.Package), ct);
        return R.Ok();
    }

    /// <summary>删除（DELETE /ai/skill-package/{ids}，逗号分隔；query scope=package|version，缺省整包；被引用禁止删除）</summary>
    [HttpDelete("{ids}")]
    [OperLog("AI 技能包", BusinessType.Delete, Action = "删除技能包", Target = "技能包", TargetRouteKey = "ids")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<object?>> Remove([FromRoute] string ids, [FromQuery] string? scope, CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        if (idArray.Length == 0)
        {
            throw new ServiceException("技能包 ID 不能为空");
        }
        await mediator.Send(new DeleteAiSkillPackageCommand(idArray, scope ?? AiSkillScopes.Package), ct);
        return R.Ok();
    }
}
