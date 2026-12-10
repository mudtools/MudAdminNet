using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// AI 技能包（Claude Skills 兼容）：ZIP 导入、启停、删除与查询。
/// 上传走共享 OSS 存储（对象前缀 ai-skill），技能包正文为版本冻结快照，运行期按引用版本读取。
/// </summary>
[ApiController]
[OperLog("AI 技能包")]
[Route("ai/skill-package")]
[Authorize]
public sealed class AiSkillPackageController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询（GET /ai/skill-package/list）</summary>
    [HttpGet("list")]
    [OperLog("AI 技能包", BusinessType.Query, Action = "查询技能包列表", Target = "技能包")]
    [RequirePermission("ai:skill:list")]
    public async Task<R<IReadOnlyList<AiSkillPackageVo>>> List([FromQuery] string? name,
        [FromQuery] string? status,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiSkillPackageListQuery(name, status,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime)), ct));

    /// <summary>详情（GET /ai/skill-package/{id}）；同时返回已冻结的技能正文（用于注入）。</summary>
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

    /// <summary>
    /// 上传技能包 ZIP（POST /ai/skill-package/upload，multipart 字段名 file）。
    /// 校验通过后正文进入 OSS（前缀 ai-skill），随后创建 v1 记录；同名冲突时提示覆盖更新入口。
    /// </summary>
    [HttpPost("upload")]
    [OperLog("AI 技能包", BusinessType.Insert, Action = "上传技能包", Target = "技能包")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<AiSkillUploadResult>> Upload([FromForm] IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("技能包文件不能为空");
        }
        using var memory = new MemoryStream();
        await file.CopyToAsync(memory, ct);
        return R.Ok(await mediator.Send(
            new UploadAiSkillPackageCommand(file.FileName, file.ContentType, memory.ToArray()), ct));
    }

    /// <summary>启停（PUT /ai/skill-package/status）</summary>
    [HttpPut("status")]
    [OperLog("AI 技能包", BusinessType.Update, Action = "启停技能包", Target = "技能包", ExcludeParamNames = "ids")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<object?>> SetStatus([FromBody] AiSkillPackageStatusBo body, CancellationToken ct)
    {
        if (body.Ids.Length == 0)
        {
            throw new ServiceException("技能包 ID 不能为空");
        }
        await mediator.Send(new SetAiSkillPackageStatusCommand(body.Ids, body.Status), ct);
        return R.Ok();
    }

    /// <summary>删除（DELETE /ai/skill-package/{ids}，逗号分隔；被智能体引用的技能包禁止删除）</summary>
    [HttpDelete("{ids}")]
    [OperLog("AI 技能包", BusinessType.Delete, Action = "删除技能包", Target = "技能包", TargetRouteKey = "ids")]
    [RequirePermission("ai:skill:manage")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        if (idArray.Length == 0)
        {
            throw new ServiceException("技能包 ID 不能为空");
        }
        await mediator.Send(new DeleteAiSkillPackageCommand(idArray), ct);
        return R.Ok();
    }
}
