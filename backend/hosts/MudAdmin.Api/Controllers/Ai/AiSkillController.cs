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
/// AI 技能管理：ZIP 导入、在线编辑、回滚、启停、删除、版本历史与引用影响面。
/// ZIP 走共享 OSS（对象前缀 ai-skill）；版本快照不可变，运行期按绑定版本 ID 精确读取。
/// </summary>
[ApiController]
[OperLog("AI 技能")]
[Route("ai/skill")]
[Authorize]
public sealed class AiSkillController(IMediator mediator) : ControllerBase
{
    /// <summary>真分页技能列表（行 = 技能资产 + 最新版本摘要）。</summary>
    [HttpGet("list")]
    [OperLog("AI 技能", BusinessType.Query, Action = "查询技能列表", Target = "技能")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<PageResult<AiSkillVo>>> List([FromQuery] PageQuery page,
        [FromQuery] string? name,
        [FromQuery] string? status,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillListQuery(page, name, status,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime)), ct));

    /// <summary>技能详情（GET /ai/skill/{skillId}）。</summary>
    [HttpGet("{skillId:long}")]
    [OperLog("AI 技能", BusinessType.Query, Action = "查询技能详情", Target = "技能", TargetRouteKey = "skillId")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<AiSkillVo>> GetInfo(long skillId, CancellationToken ct)
    {
        var vo = await mediator.Send(new GetAiSkillQuery(skillId), ct);
        return vo is null ? throw new ServiceException("技能不存在") : R.Ok(vo);
    }

    /// <summary>版本历史（GET /ai/skill/{skillId}/versions）。</summary>
    [HttpGet("{skillId:long}/versions")]
    [OperLog("AI 技能", BusinessType.Query, Action = "查询技能版本历史", Target = "技能", TargetRouteKey = "skillId")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<IReadOnlyList<AiSkillVersionVo>>> Versions(long skillId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillVersionsQuery(skillId), ct));

    /// <summary>版本详情（GET /ai/skill/versions/{versionId}）。</summary>
    [HttpGet("versions/{versionId:long}")]
    [OperLog("AI 技能", BusinessType.Query, Action = "查询技能版本详情", Target = "技能版本", TargetRouteKey = "versionId")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<AiSkillVersionDetailVo>> VersionDetail(long versionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillVersionDetailQuery(versionId), ct));

    /// <summary>上传技能 ZIP（multipart 字段 file + 可选 changeNote）。</summary>
    [HttpPost("upload")]
    [OperLog("AI 技能", BusinessType.Insert, Action = "上传技能", Target = "技能")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<AiSkillUploadResult>> Upload([FromForm] IFormFile file,
        [FromForm] string? changeNote, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("技能 ZIP 文件不能为空");
        }
        using var memory = new MemoryStream();
        await file.CopyToAsync(memory, ct);
        return R.Ok(await mediator.Send(
            new UploadAiSkillCommand(file.FileName, file.ContentType, memory.ToArray(), changeNote), ct));
    }

    /// <summary>在线编辑 SKILL.md（POST /ai/skill/{skillId}/versions）：生成新版本。</summary>
    [HttpPost("{skillId:long}/versions")]
    [OperLog("AI 技能", BusinessType.Insert, Action = "编辑技能生成新版本", Target = "技能版本", TargetRouteKey = "skillId")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<AiSkillVersionDetailVo>> CreateVersion(long skillId,
        [FromBody] AiSkillEditBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateAiSkillVersionCommand(skillId, body.BaseVersionId, body.Description,
            body.Content, body.Remark, body.Metadata), ct));

    /// <summary>回滚技能（POST /ai/skill/{skillId}/rollback）：把历史版本复制为新版本。</summary>
    [HttpPost("{skillId:long}/rollback")]
    [OperLog("AI 技能", BusinessType.Insert, Action = "回滚技能", Target = "技能版本", TargetRouteKey = "skillId")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<AiSkillVersionDetailVo>> Rollback(long skillId,
        [FromBody] AiSkillRollbackBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new RollbackAiSkillCommand(skillId, body.BaseVersionId, body.TargetVersionId,
            body.Remark), ct));

    /// <summary>启停技能资产（PUT /ai/skill/status）。</summary>
    [HttpPut("status")]
    [OperLog("AI 技能", BusinessType.Update, Action = "启停技能", Target = "技能", ExcludeParamNames = "ids")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<object?>> SetStatus([FromBody] AiSkillStatusBo body, CancellationToken ct)
    {
        if (body.Ids is null || body.Ids.Length == 0)
        {
            throw new ServiceException("技能 ID 不能为空");
        }
        await mediator.Send(new SetAiSkillStatusCommand(body.Ids, body.Status), ct);
        return R.Ok();
    }

    /// <summary>批量删除技能（DELETE /ai/skill/{ids}，逗号分隔；活动引用保护）。</summary>
    [HttpDelete("{ids}")]
    [OperLog("AI 技能", BusinessType.Delete, Action = "删除技能", Target = "技能", TargetRouteKey = "ids")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        if (idArray.Length == 0)
        {
            throw new ServiceException("技能 ID 不能为空");
        }
        await mediator.Send(new DeleteAiSkillCommand(idArray), ct);
        return R.Ok();
    }

    /// <summary>批量删除历史版本（DELETE /ai/skill/versions/{ids}；最新版本与活动引用禁止删除）。</summary>
    [HttpDelete("versions/{ids}")]
    [OperLog("AI 技能", BusinessType.Delete, Action = "删除技能历史版本", Target = "技能版本", TargetRouteKey = "ids")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<object?>> RemoveVersions([FromRoute] string ids, CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        if (idArray.Length == 0)
        {
            throw new ServiceException("技能版本 ID 不能为空");
        }
        await mediator.Send(new DeleteAiSkillVersionCommand(idArray), ct);
        return R.Ok();
    }

    /// <summary>版本 ZIP 下载地址（GET /ai/skill/versions/{versionId}/download）。</summary>
    [HttpGet("versions/{versionId:long}/download")]
    [OperLog("AI 技能", BusinessType.Query, Action = "下载技能版本源文件", Target = "技能版本", TargetRouteKey = "versionId", IsSaveResponseData = false)]
    [RequirePermission("ai:skill:list")]
    public async Task<R<string>> Download(long versionId, [FromQuery] int? expireSeconds, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillDownloadUrlQuery(versionId, expireSeconds), ct));

    /// <summary>单个文本资源内容预览（GET /ai/skill/versions/{versionId}/resources?path=...）。</summary>
    [HttpGet("versions/{versionId:long}/resources")]
    [OperLog("AI 技能", BusinessType.Query, Action = "预览技能资源", Target = "技能版本", TargetRouteKey = "versionId")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<AiSkillResourceContentVo>> ResourceContent(long versionId, [FromQuery] string? path,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ServiceException("资源路径不能为空");
        }
        return R.Ok(await mediator.Send(new GetAiSkillResourceContentQuery(versionId, path), ct));
    }

    /// <summary>技能效果指标（GET /ai/skill/{skillId}/metrics；区间半开 [beginTime, endTime)）。</summary>
    [HttpGet("{skillId:long}/metrics")]
    [OperLog("AI 技能", BusinessType.Query, Action = "查询技能指标", Target = "技能", TargetRouteKey = "skillId")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<AiSkillMetricsVo>> Metrics(long skillId,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillMetricsQuery(skillId,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime)), ct));

    /// <summary>技能全部版本引用影响面（GET /ai/skill/{skillId}/references）。</summary>
    [HttpGet("{skillId:long}/references")]
    [OperLog("AI 技能", BusinessType.Query, Action = "查询技能引用", Target = "技能", TargetRouteKey = "skillId")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<IReadOnlyList<AiSkillReferenceVo>>> References(long skillId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillReferencesQuery(skillId), ct));

    /// <summary>按版本 ID 批量解析已绑定技能/最新版本/启停/删除状态。</summary>
    [HttpPost("bind-info")]
    [OperLog("AI 技能", BusinessType.Query, Action = "解析技能绑定信息", Target = "技能")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<IReadOnlyList<AiSkillBindInfoVo>>> BindInfo([FromBody] AiSkillBindInfoBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillBindInfoQuery(body.VersionIds ?? []), ct));
}
