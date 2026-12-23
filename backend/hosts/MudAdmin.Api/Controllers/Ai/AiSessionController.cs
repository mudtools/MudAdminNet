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
/// AI 会话控制器（docs/需求说明-05-AI.md）：
/// 历史由服务端会话库提供，前端只按 sessionId 拉取；所有动作都按当前用户过滤，
/// 越权与不存在同语义（列表/轮次返回空，删除返回 false）。
/// 与 <c>AiChatController</c> 同域同权限：会话是对话的一部分，不能只放行对话端点。
/// </summary>
[ApiController]
[Route("ai/session")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
[SkipXss]
[RequirePermission("ai:chat:use")]
public sealed class AiSessionController(IMediator mediator) : ControllerBase
{
    /// <summary>会话列表（GET /ai/session/list；按最后消息时间倒序分页）</summary>
    [OperLog("AI 对话", BusinessType.Query, Action = "查询会话列表", Target = "AI 会话",
        IsSaveResponseData = false)]
    [HttpGet("list")]
    public async Task<R<PageResult<AiSessionSummaryItem>>> List([FromQuery] int pageNum = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiSessionListQuery(pageNum, pageSize), ct));

    /// <summary>会话轮次（GET /ai/session/{sessionId}/turns；beforeSeq 向上翻页）</summary>
    [OperLog("AI 对话", BusinessType.Query, Action = "查询会话轮次", Target = "AI 会话",
        TargetRouteKey = "sessionId", IsSaveResponseData = false)]
    [HttpGet("{sessionId}/turns")]
    public async Task<R<AiSessionTurnsResult>> Turns([FromRoute] string sessionId,
        [FromQuery] int? beforeSeq, [FromQuery] int limit = 20, CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiSessionTurnsQuery(sessionId, beforeSeq, limit), ct));

    /// <summary>删除会话（DELETE /ai/session/{sessionId}；逻辑删会话 + 物理删轮次）</summary>
    [OperLog("AI 对话", BusinessType.Delete, Action = "删除会话", Target = "AI 会话",
        TargetRouteKey = "sessionId")]
    [HttpDelete("{sessionId}")]
    public async Task<R<bool>> Delete([FromRoute] string sessionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteAiSessionCommand(sessionId), ct));

    /// <summary>
    /// 上下文用量（GET /ai/session/{sessionId}/context-usage）：
    /// 返回已用/预算/百分比、是否已压缩；会话不存在或越权返回 null。
    /// </summary>
    [OperLog("AI 对话", BusinessType.Query, Action = "查询上下文用量", Target = "AI 会话",
        TargetRouteKey = "sessionId", IsSaveResponseData = false)]
    [HttpGet("{sessionId}/context-usage")]
    public async Task<R<AiContextUsage?>> ContextUsage([FromRoute] string sessionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiContextUsageQuery(sessionId), ct));

    /// <summary>回滚最后一轮（POST /ai/session/{sessionId}/rollback；供"重新生成/编辑重发"使用）</summary>
    [OperLog("AI 对话", BusinessType.Delete, Action = "回滚会话轮次", Target = "AI 会话",
        TargetRouteKey = "sessionId")]
    [HttpPost("{sessionId}/rollback")]
    [RepeatSubmit]
    public async Task<R<bool>> Rollback([FromRoute] string sessionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new RollbackAiSessionTurnCommand(sessionId), ct));

    /// <summary>
    /// 提交/更新回答反馈（PUT /ai/session/{sessionId}/turns/{seq}/feedback；幂等 upsert）。
    /// 仅会话归属人可写；请求体与响应都不采集（备注属用户输入，避免进运维日志）。
    /// </summary>
    [OperLog("AI 对话", BusinessType.Update, Action = "提交回答反馈", Target = "AI 会话",
        TargetRouteKey = "sessionId", IsSaveRequestData = false, IsSaveResponseData = false)]
    [HttpPut("{sessionId}/turns/{seq}/feedback")]
    public async Task<R<AiTurnFeedback?>> Feedback([FromRoute] string sessionId, [FromRoute] int seq,
        [FromBody] SetAiTurnFeedbackRequest request, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new SetAiTurnFeedbackCommand(sessionId, seq, request.Rating, request.ReasonTags, request.Comment), ct));

    /// <summary>
    /// 清空回答反馈（DELETE /ai/session/{sessionId}/turns/{seq}/feedback）；幂等，同样不采集请求/响应。
    /// </summary>
    [OperLog("AI 对话", BusinessType.Delete, Action = "取消回答反馈", Target = "AI 会话",
        TargetRouteKey = "sessionId", IsSaveRequestData = false, IsSaveResponseData = false)]
    [HttpDelete("{sessionId}/turns/{seq}/feedback")]
    public async Task<R<AiTurnFeedback?>> ClearFeedback([FromRoute] string sessionId, [FromRoute] int seq,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new ClearAiTurnFeedbackCommand(sessionId, seq), ct));

    /// <summary>
    /// 压缩记录（GET /ai/session/{sessionId}/compactions）：会话「详情」抽屉展示每次压缩的时间、跨度与摘要；
    /// 越权与不存在同语义返回空列表。
    /// </summary>
    [OperLog("AI 对话", BusinessType.Query, Action = "查询会话压缩记录", Target = "AI 会话",
        TargetRouteKey = "sessionId", IsSaveResponseData = false)]
    [HttpGet("{sessionId}/compactions")]
    public async Task<R<IReadOnlyList<AiChatCompactionItem>>> Compactions([FromRoute] string sessionId,
        [FromQuery] int limit = 50, CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiSessionCompactionsQuery(sessionId, limit), ct));
}
