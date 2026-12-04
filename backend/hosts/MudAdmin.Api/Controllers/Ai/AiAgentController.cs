using System.Text.Json;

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
[OperLog("AI 智能体")]
[Route("ai/agent")]
[Authorize]
public sealed class AiAgentController(IMediator mediator) : ControllerBase
{
    [HttpGet("list")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体列表", Target = "AI 智能体")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<PageResult<SysAiAgentVo>>> List([FromQuery] SysAiAgentQueryBo query,
        [FromQuery] PageQuery page, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentPageQuery(page, query, keyword), ct));

    [HttpGet("{id:long}")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体详情", Target = "AI 智能体", TargetRouteKey = "id")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<SysAiAgentVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentQuery(id), ct));

    [HttpGet("config-schema")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体配置 Schema", Target = "AI 智能体")]
    [RequirePermission("ai:agent:query")]
    public Task<R<JsonElement>> ConfigSchema(CancellationToken ct)
        => Task.FromResult(R.Ok(AiAgentConfigSchema.Create()));

    [HttpGet("compare")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "对比智能体版本", Target = "AI 智能体")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<SysAiAgentVersionCompareResult>> Compare([FromQuery] long baseVersionId,
        [FromQuery] long targetVersionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentVersionCompareQuery(baseVersionId, targetVersionId), ct));

    [HttpGet("{agentId:long}/versions")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体版本", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<IReadOnlyList<SysAiAgentVersionVo>>> Versions(long agentId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentVersionsQuery(agentId), ct));

    [HttpGet("version/{id:long}")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体版本详情", Target = "AI 智能体",
        TargetRouteKey = "id")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<SysAiAgentVersionVo?>> Version(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentVersionQuery(id), ct));

    [HttpPost]
    [OperLog("AI 智能体", BusinessType.Insert, Action = "新增智能体", Target = "AI 智能体")]
    [RequirePermission("ai:agent:add")]
    public async Task<R<object?>> Add([FromBody] SysAiAgentBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddSysAiAgentCommand(body), ct));

    [HttpPut]
    [OperLog("AI 智能体", BusinessType.Update, Action = "修改智能体", Target = "AI 智能体")]
    [RequirePermission("ai:agent:edit")]
    public async Task<R<object?>> Edit([FromBody] SysAiAgentBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysAiAgentCommand(body), ct);
        return R.Ok();
    }

    [HttpPost("draft")]
    [OperLog("AI 智能体", BusinessType.Insert, Action = "保存智能体草稿", Target = "AI 智能体")]
    [RequirePermission("ai:agent:add")]
    public async Task<R<SysAiAgentDraftResult>> SaveDraft([FromBody] SysAiAgentDraftBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateSysAiAgentDraftCommand(body), ct));

    [HttpPut("draft")]
    [OperLog("AI 智能体", BusinessType.Update, Action = "保存智能体草稿", Target = "AI 智能体")]
    [RequirePermission("ai:agent:edit")]
    public async Task<R<SysAiAgentDraftResult>> UpdateDraft([FromBody] SysAiAgentDraftBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateSysAiAgentDraftCommand(body), ct));

    [HttpGet("{agentId:long}/publish-check")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "发布体检", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:publish")]
    public async Task<R<AiAgentPublishCheckResult>> PublishCheck(long agentId, [FromQuery] long agentVersionId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiAgentPublishCheckQuery(agentId, agentVersionId), ct));

    [HttpPut("{agentId:long}/publish")]
    [OperLog("AI 智能体", BusinessType.Update, Action = "发布智能体", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:publish")]
    public async Task<R<object?>> Publish(long agentId, [FromBody] SysAiAgentPublishBo body, CancellationToken ct)
    {
        await mediator.Send(new PublishSysAiAgentCommand(agentId, body.AgentVersionId, body.Version), ct);
        return R.Ok();
    }

    [HttpPost("{agentId:long}/rollback")]
    [OperLog("AI 智能体", BusinessType.Insert, Action = "回滚智能体版本", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:rollback")]
    public async Task<R<SysAiAgentDraftResult>> Rollback(long agentId, [FromBody] SysAiAgentRollbackBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new RollbackSysAiAgentCommand(agentId, body.SourceVersionId, body.AgentVersion), ct));

    [HttpPut("{agentId:long}/archive")]
    [OperLog("AI 智能体", BusinessType.Update, Action = "归档智能体版本", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:archive")]
    public async Task<R<object?>> Archive(long agentId, [FromBody] SysAiAgentArchiveBo body, CancellationToken ct)
    {
        await mediator.Send(new ArchiveSysAiAgentCommand(agentId, body.AgentVersionId, body.Version), ct);
        return R.Ok();
    }

    [HttpDelete("{agentId:long}/draft")]
    [OperLog("AI 智能体", BusinessType.Delete, Action = "丢弃智能体草稿", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:remove")]
    public async Task<R<object?>> DiscardDraft(long agentId, [FromBody] SysAiAgentDiscardDraftBo body,
        CancellationToken ct)
    {
        await mediator.Send(new DiscardSysAiAgentDraftCommand(agentId, body.AgentVersionId, body.Version), ct);
        return R.Ok();
    }

    [HttpDelete("{ids}")]
    [OperLog("AI 智能体", BusinessType.Delete, Action = "删除智能体", Target = "AI 智能体", TargetRouteKey = "ids")]
    [RequirePermission("ai:agent:remove")]
    public async Task<R<object?>> Remove([FromRoute] string ids, [FromBody] SysAiAssetDeleteBo body,
        CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        if (body.Versions.Length != idArray.Length)
        {
            throw new ServiceException("智能体主键与版本数量不一致");
        }
        await mediator.Send(new DeleteSysAiAgentCommand(idArray, body.Versions), ct);
        return R.Ok();
    }
}
