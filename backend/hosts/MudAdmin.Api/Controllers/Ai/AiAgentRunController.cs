using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// AI 智能体自动运行记录（docs/PRD/AI智能体自动任务运行时方案.md）：
/// 列表 / 详情只读，取消与删除为写操作；任务定义的创建、编辑、暂停复用 monitor:job:*，不在此重复暴露。
/// </summary>
[ApiController]
[OperLog("AI 自动任务运行")]
[Route("ai/agent-run")]
[Authorize]
public sealed class AiAgentRunController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询运行记录（GET /ai/agent-run/page）</summary>
    [OperLog("AI 自动任务运行", BusinessType.Query, Action = "查询运行记录", Target = "AI 自动任务运行",
        IsSaveResponseData = false)]
    [HttpGet("page")]
    [RequirePermission("ai:agent-run:list")]
    public async Task<R<PageResult<AiAgentRunListItem>>> Page([FromQuery] AiAgentRunListFilter filter,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiAgentRunListQuery(filter), ct));

    /// <summary>运行详情（GET /ai/agent-run/{id}）</summary>
    [OperLog("AI 自动任务运行", BusinessType.Query, Action = "查询运行详情", Target = "AI 自动任务运行",
        IsSaveResponseData = false)]
    [HttpGet("{id:long}")]
    [RequirePermission("ai:agent-run:list")]
    public async Task<R<AiAgentRunDetails?>> Detail(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiAgentRunDetailsQuery(id), ct));

    /// <summary>
    /// 运行轨迹（GET /ai/agent-run/{id}/trail）：轮次 + 工具调用 + 提案 + 用量，可按 agent_version_id 回溯。
    /// </summary>
    [OperLog("AI 自动任务运行", BusinessType.Query, Action = "查询运行轨迹", Target = "AI 自动任务运行",
        TargetRouteKey = "id", IsSaveResponseData = false)]
    [HttpGet("{id:long}/trail")]
    [RequirePermission("ai:agent-run:list")]
    public async Task<R<AiAgentRunTrailResult?>> Trail(long id, [FromQuery] int turnLimit = 100,
        [FromQuery] int proposalLimit = 100, CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiAgentRunTrailQuery(id, turnLimit, proposalLimit), ct));

    /// <summary>人工重跑（POST /ai/agent-run/{id}/retry）：仅 Failed / NeedsAttention 可重跑，返回新运行记录 Id。</summary>
    [OperLog("AI 自动任务运行", BusinessType.Insert, Action = "重跑运行", Target = "AI 自动任务运行")]
    [HttpPost("{id:long}/retry")]
    [RequirePermission("ai:agent-run:retry")]
    public async Task<R<long>> Retry(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new RetryAiAgentRunCommand(id), ct));

    /// <summary>投递失败重试（POST /ai/agent-run/{id}/redeliver）：仅终态且投递失败的运行可重投。</summary>
    [OperLog("AI 自动任务运行", BusinessType.Update, Action = "重投运行结果", Target = "AI 自动任务运行")]
    [HttpPost("{id:long}/redeliver")]
    [RequirePermission("ai:agent-run:redeliver")]
    public async Task<R<bool>> Redeliver(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new RedeliverAiAgentRunCommand(id), ct));

    /// <summary>取消运行（POST /ai/agent-run/{id}/cancel）：仅 Pending / Running 可取消，终态不可逆。</summary>
    [OperLog("AI 自动任务运行", BusinessType.Update, Action = "取消运行", Target = "AI 自动任务运行")]
    [HttpPost("{id:long}/cancel")]
    [RequirePermission("ai:agent-run:cancel")]
    public async Task<R<bool>> Cancel(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new CancelAiAgentRunCommand(id), ct));

    /// <summary>删除运行记录（DELETE /ai/agent-run/{id}）</summary>
    [OperLog("AI 自动任务运行", BusinessType.Delete, Action = "删除运行记录", Target = "AI 自动任务运行")]
    [HttpDelete("{id:long}")]
    [RequirePermission("ai:agent-run:remove")]
    public async Task<R<bool>> Remove(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteAiAgentRunCommand(id), ct));
}
