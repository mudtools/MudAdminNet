using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.AI;

/// <summary>
/// AI 运行记录 · 对话记录（只读运维视图，权限码 ai:chat-session:list）：
/// 跨用户会话列表与会话详情（含轮次消息），排除子智能体链路与自动任务运行会话（它们分别属于对话载体与自动任务运行）；
/// 与 <c>AiSessionController</c> 分离，避免文件级 <c>ai:chat:use</c> 权限与运维权限混用。
/// </summary>
[ApiController]
[Route("ai/session/ops")]
[Authorize]
public sealed class AiChatSessionOpsController(IMediator mediator) : ControllerBase
{
    /// <summary>对话记录分页（GET /ai/session/ops/page）：关键词 / 智能体 / 时间筛选，全部可选。</summary>
    [OperLog("AI 运行记录", BusinessType.Query, Action = "查询对话记录", Target = "对话记录",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    [HttpGet("page")]
    [RequirePermission("ai:chat-session:list")]
    public async Task<R<PageResult<AiChatSessionOpsItem>>> Page([FromQuery] AiChatSessionOpsFilter filter,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiChatSessionOpsPageQuery(filter), ct));

    /// <summary>对话记录详情（GET /ai/session/ops/{sessionId}）：会话头部 + 轮次消息，只读。</summary>
    [OperLog("AI 运行记录", BusinessType.Query, Action = "查询对话记录详情", Target = "对话记录",
        TargetRouteKey = "sessionId", IsSaveRequestData = false, IsSaveResponseData = false)]
    [HttpGet("{sessionId}")]
    [RequirePermission("ai:chat-session:list")]
    public async Task<R<AiChatSessionOpsDetail?>> Detail([FromRoute] string sessionId,
        [FromQuery] int turnLimit = 100, CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiChatSessionOpsDetailQuery(sessionId, turnLimit), ct));
}
