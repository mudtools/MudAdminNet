using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// 用户长期记忆控制器（docs/PRD/AI能力完善方案.md FR-1；治理页见 PRD-15）：
/// 只能读写本人记忆，所有查询强制按当前用户过滤，越权与不存在同语义。
/// 与对话同域放行（管理端页面为主，接口三端可用以便后续扩展）。
/// </summary>
[ApiController]
[OperLog("AI 记忆")]
[Route("ai/memory")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
[SkipXss]
public sealed class AiMemoryController(IMediator mediator) : ControllerBase
{
    /// <summary>本人记忆分页（GET /ai/memory/list；有效项优先，可按类型/关键词/状态筛选）</summary>
    [HttpGet("list")]
    [OperLog("AI 记忆", BusinessType.Query, Action = "查询记忆列表", Target = "AI 记忆",
        IsSaveResponseData = false)]
    [RequirePermission("ai:memory:query")]
    public async Task<R<PageResult<AiMemoryItem>>> List([FromQuery] int pageNum = 1,
        [FromQuery] int pageSize = 20, [FromQuery] string? memoryType = null,
        [FromQuery] string? keyword = null, [FromQuery] string? status = null, CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiMemoryPageQuery(pageNum, pageSize, memoryType, keyword, status), ct));

    /// <summary>本人记忆配额（GET /ai/memory/quota；活跃条数 / 上限）</summary>
    [HttpGet("quota")]
    [OperLog("AI 记忆", BusinessType.Query, Action = "查询记忆配额", Target = "AI 记忆",
        IsSaveResponseData = false)]
    [RequirePermission("ai:memory:query")]
    public async Task<R<AiMemoryQuotaVo>> Quota(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiMemoryQuotaQuery(), ct));

    /// <summary>新增记忆（POST /ai/memory；同类型同关键词自动转为更新，返回是否合并）</summary>
    [HttpPost]
    [OperLog("AI 记忆", BusinessType.Insert, Action = "新增记忆", Target = "AI 记忆")]
    [RequirePermission("ai:memory:edit")]
    public async Task<R<AiMemorySaveResult>> Create([FromBody] AiMemoryCreateRequest body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateAiMemoryCommand(body), ct));

    /// <summary>更正记忆（PUT /ai/memory/{id}；类型不可改，越权/不存在返回 false）</summary>
    [HttpPut("{id:long}")]
    [OperLog("AI 记忆", BusinessType.Update, Action = "更正记忆", Target = "AI 记忆",
        TargetRouteKey = "id")]
    [RequirePermission("ai:memory:edit")]
    public async Task<R<bool>> Update([FromRoute] long id, [FromBody] AiMemoryUpdateRequest body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateAiMemoryCommand(id, body), ct));

    /// <summary>遗忘记忆（DELETE /ai/memory/{id}；逻辑删除，越权/不存在返回 false）</summary>
    [HttpDelete("{id:long}")]
    [OperLog("AI 记忆", BusinessType.Delete, Action = "遗忘记忆", Target = "AI 记忆",
        TargetRouteKey = "id")]
    [RequirePermission("ai:memory:edit")]
    public async Task<R<bool>> Delete([FromRoute] long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteAiMemoryCommand(id), ct));

    /// <summary>批量遗忘记忆（DELETE /ai/memory/batch；仅删本人，返回实际删除条数）</summary>
    [HttpDelete("batch")]
    [OperLog("AI 记忆", BusinessType.Delete, Action = "批量遗忘记忆", Target = "AI 记忆")]
    [RequirePermission("ai:memory:edit")]
    public async Task<R<int>> BatchDelete([FromBody] AiMemoryBatchDeleteRequest body, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteAiMemoriesCommand(body.Ids), ct));
}
