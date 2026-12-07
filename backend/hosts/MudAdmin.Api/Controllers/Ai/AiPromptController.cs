using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

[ApiController]
[OperLog("AI 提示词")]
[Route("ai/prompt")]
[Authorize]
public sealed class AiPromptController(IMediator mediator) : ControllerBase
{
    [HttpGet("list")]
    [OperLog("AI 提示词", BusinessType.Query, Action = "查询提示词列表", Target = "AI 提示词")]
    [RequirePermission("ai:prompt:query")]
    public async Task<R<PageResult<SysAiPromptVo>>> List([FromQuery] SysAiPromptQueryBo query,
        [FromQuery] PageQuery page, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiPromptPageQuery(page, query, keyword), ct));

    [HttpGet("{id:long}")]
    [OperLog("AI 提示词", BusinessType.Query, Action = "查询提示词详情", Target = "AI 提示词", TargetRouteKey = "id")]
    [RequirePermission("ai:prompt:query")]
    public async Task<R<SysAiPromptVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiPromptQuery(id), ct));

    /// <summary>
    /// 平台槽位清单（key / 名称 / 变量白名单 / 内置正文）。
    /// 前端据此打标、校验变量、提供「恢复内置正文」，是槽位定义的唯一展示来源。
    /// </summary>
    [HttpGet("slots")]
    [OperLog("AI 提示词", BusinessType.Query, Action = "查询平台槽位清单", Target = "AI 提示词")]
    [RequirePermission("ai:prompt:query")]
    public R<IReadOnlyList<AiPromptSlotDefinition>> Slots() => R.Ok(AiPromptSlots.All);

    /// <summary>版本历史（追加流；回滚由此前的某一版正文发起）。</summary>
    [HttpGet("{id:long}/versions")]
    [OperLog("AI 提示词", BusinessType.Query, Action = "查询提示词版本历史", Target = "AI 提示词", TargetRouteKey = "id")]
    [RequirePermission("ai:prompt:query")]
    public async Task<R<IReadOnlyList<SysAiPromptVersionVo>>> Versions(long id, [FromQuery] int? version,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiPromptVersionsQuery(id, version), ct));

    /// <summary>回滚到历史版本：把该版正文作为一次新编辑提交（版本号继续 +1，不物理回退）。</summary>
    [HttpPost("{id:long}/rollback")]
    [OperLog("AI 提示词", BusinessType.Update, Action = "回滚提示词版本", Target = "AI 提示词", TargetRouteKey = "id")]
    [RequirePermission("ai:prompt:edit")]
    public async Task<R<object?>> Rollback(long id, [FromBody] SysAiPromptRollbackBo body, CancellationToken ct)
    {
        if (body.Version is not { } version || version < 1)
        {
            throw new ServiceException("回滚目标版本号缺失或非法");
        }
        await mediator.Send(new RollbackSysAiPromptCommand(id, version, body.ExpectedVersion), ct);
        return R.Ok();
    }

    [HttpPost]
    [OperLog("AI 提示词", BusinessType.Insert, Action = "新增提示词", Target = "AI 提示词")]
    [RequirePermission("ai:prompt:add")]
    public async Task<R<object?>> Add([FromBody] SysAiPromptBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddSysAiPromptCommand(body), ct));

    [HttpPut]
    [OperLog("AI 提示词", BusinessType.Update, Action = "修改提示词", Target = "AI 提示词")]
    [RequirePermission("ai:prompt:edit")]
    public async Task<R<object?>> Edit([FromBody] SysAiPromptBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysAiPromptCommand(body), ct);
        return R.Ok();
    }

    [HttpDelete("{ids}")]
    [OperLog("AI 提示词", BusinessType.Delete, Action = "删除提示词", Target = "AI 提示词", TargetRouteKey = "ids")]
    [RequirePermission("ai:prompt:remove")]
    public async Task<R<object?>> Remove([FromRoute] string ids, [FromBody] SysAiAssetDeleteBo body,
        CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        if (body.Versions.Length != idArray.Length)
        {
            throw new ServiceException("提示词主键与版本数量不一致");
        }
        await mediator.Send(new DeleteSysAiPromptCommand(idArray, body.Versions), ct);
        return R.Ok();
    }
}
