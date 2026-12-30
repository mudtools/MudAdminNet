using System.Threading.Channels;

using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>流式帧构造：字段口径与重构前的 <c>CreateStreamChunk</c> 完全一致。</summary>
internal static class AiTurnChunkMapper
{
    public static AiChatStreamChunk Build(AiTurnAttemptPlan plan, string delta, bool done,
        string? phase = null, string? phaseText = null, string? reasoningDelta = null,
        IReadOnlyList<string>? recommendations = null, AiPendingAction? pendingAction = null,
        AiSubAgentCallInfo? subAgent = null, IReadOnlyList<AiChatCitation>? citations = null,
        AiCitationAuditSummary? audit = null, int? assistantSeq = null, DateTime? completedAt = null, int? inputTokens = null,
        int? outputTokens = null, int? durationMs = null)
        => new(plan.Preparation.SessionId, delta, done, plan.Model.ModelKey,
            plan.DegradedFrom, phase, phaseText,
            // 引用只随终态帧下发：绑定裁决发生在流结束之后，
            // 中间帧携带的只是「注入的检索片段」，并非最终被引用的集合。
            citations ?? (done && plan.Preparation.Citations.Count > 0 ? plan.Preparation.Citations : null),
            // 审计摘要与引用同帧下发：只含计数与档位、不含正文，前端据此渲染可信度角标
            audit,
            plan.Preparation.Agent.AgentId, plan.Preparation.Agent.AgentVersionId,
            plan.Scope.Kind, plan.Scope.ScopeId, reasoningDelta, recommendations, pendingAction,
            plan.EffectiveParameters, subAgent,
            // 元信息同样只随 done 帧下发（assistantSeq 供即时反馈定位当轮消息）
            done ? assistantSeq : null, done ? completedAt : null,
            done ? inputTokens : null, done ? outputTokens : null, done ? durationMs : null,
            // 运行标识：Push（长任务/自动运行）优先，其次交互短流的 Chat run；前端据此定位停止入口
            plan.AttemptScope.Push?.RunId ?? plan.AttemptScope.Run?.RunId);
}

/// <summary>
/// 非流式输出端：聚合引擎事件；最终回复由 <see cref="AiTurnEngine.RunAsync"/> 直接返回。
/// </summary>
internal sealed class AiReplyCollector : IAiTurnEventSink
{
    private readonly System.Text.StringBuilder _answer = new();
    private readonly System.Text.StringBuilder _reasoning = new();
    private IReadOnlyList<string> _recommendations = [];

    public ValueTask OnContextResetAsync(AiTurnAttemptPlan plan, CancellationToken ct) => ValueTask.CompletedTask;

    public ValueTask OnNoHitAsync(AiTurnAttemptPlan plan, string visibleText, CancellationToken ct)
    {
        _answer.Clear();
        _answer.Append(visibleText);
        return ValueTask.CompletedTask;
    }

    public ValueTask OnTextDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
    {
        _answer.Append(delta);
        return ValueTask.CompletedTask;
    }

    public ValueTask OnReasoningDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
    {
        _reasoning.Append(delta);
        return ValueTask.CompletedTask;
    }

    public ValueTask OnPhaseAsync(AiTurnAttemptPlan plan, string phase, string? text, AiSubAgentCallInfo? subAgent,
        CancellationToken ct) => ValueTask.CompletedTask;

    public ValueTask OnPendingActionAsync(AiTurnAttemptPlan plan, AiPendingAction action, CancellationToken ct)
        => ValueTask.CompletedTask;

    public ValueTask OnAnswerFinalAsync(AiTurnAttemptPlan plan, string answer, CancellationToken ct)
    {
        _answer.Clear();
        _answer.Append(answer);
        return ValueTask.CompletedTask;
    }

    public ValueTask OnCitationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<AiChatCitation> citations,
        AiCitationAuditSummary? audit, CancellationToken ct) => ValueTask.CompletedTask;

    public ValueTask OnRecommendationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<string> items,
        CancellationToken ct)
    {
        _recommendations = items;
        return ValueTask.CompletedTask;
    }

    public ValueTask OnCompletedAsync(AiTurnAttemptPlan plan, AiChatReply reply, CancellationToken ct)
        => ValueTask.CompletedTask;
}

/// <summary>
/// 流式输出端：把归一化事件映射为 SSE 负载写入通道。写入前领取背压许可，
/// 由消费端在读到帧后发放下一枚，保证「未被消费的帧不进入已服务判定」。
/// </summary>
internal sealed class AiChunkWriter(ChannelWriter<AiChatStreamChunk> writer, SemaphoreSlim gate)
    : IAiTurnEventSink
{
    public async ValueTask OnContextResetAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false,
            "context_reset", "上下文已重置"), ct);

    public async ValueTask OnNoHitAsync(AiTurnAttemptPlan plan, string visibleText, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, visibleText, false,
            "no_hit", "未检索到相关知识"), ct);

    public async ValueTask OnTextDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, delta, false), ct);

    public async ValueTask OnReasoningDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false,
            "reasoning", null, delta), ct);

    public async ValueTask OnPhaseAsync(AiTurnAttemptPlan plan, string phase, string? text,
        AiSubAgentCallInfo? subAgent, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false,
            phase, text, subAgent: subAgent), ct);

    public async ValueTask OnPendingActionAsync(AiTurnAttemptPlan plan, AiPendingAction action,
        CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false,
            pendingAction: action), ct);

    public async ValueTask OnAnswerFinalAsync(AiTurnAttemptPlan plan, string answer, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, answer, false,
            "answer_final"), ct);

    /// <summary>
    /// 引用补帧：正文重写之后、结束帧之前下发，事件名由控制器映射为 <c>citations</c>。
    /// 仅在确有最终引用时下发，避免无召回轮次产生空帧噪声。
    /// </summary>
    public async ValueTask OnCitationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<AiChatCitation> citations,
        AiCitationAuditSummary? audit, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false,
            "citations", citations: citations, audit: audit), ct);

    public async ValueTask OnRecommendationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<string> items,
        CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false,
            "recommendations", recommendations: items), ct);

    /// <summary>
    /// 结束帧：透传本轮落库后的助手 seq 与元信息（token/耗时/完成时间）。
    /// 落库失败时 reply.AssistantSeq 为 null，前端据此不显示反馈入口。
    /// </summary>
    public async ValueTask OnCompletedAsync(AiTurnAttemptPlan plan, AiChatReply reply, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, true,
            assistantSeq: reply.AssistantSeq, completedAt: reply.CompletedAt,
            inputTokens: reply.InputTokens, outputTokens: reply.OutputTokens,
            durationMs: reply.DurationMs), ct);

    private async ValueTask WriteAsync(AiChatStreamChunk chunk, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        await writer.WriteAsync(chunk, ct).ConfigureAwait(false);
    }
}
