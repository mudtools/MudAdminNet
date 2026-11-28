using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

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
