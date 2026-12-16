using System.Threading.Channels;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Ai.Chat.Turns;

/// <summary>流式帧构造：字段口径与重构前的 <c>CreateStreamChunk</c> 完全一致。</summary>
internal static class AiTurnChunkMapper
{
    public static AiChatStreamChunk Build(AiTurnAttemptPlan plan, string delta, bool done, string? degradedFrom,
        string? phase = null, string? phaseText = null, string? reasoningDelta = null,
        IReadOnlyList<string>? recommendations = null, AiPendingAction? pendingAction = null,
        AiSubAgentCallInfo? subAgent = null)
        => new(plan.Preparation.SessionId, delta, done, plan.Model.ModelKey,
            degradedFrom ?? plan.DegradedFrom, phase, phaseText,
            plan.Preparation.Citations.Count > 0 ? plan.Preparation.Citations : null,
            plan.Preparation.Agent.AgentId, plan.Preparation.Agent.AgentVersionId,
            plan.Scope.Kind, plan.Scope.ScopeId, reasoningDelta, recommendations, pendingAction,
            plan.EffectiveParameters, subAgent);
}

/// <summary>
/// 非流式输出端：聚合为 <see cref="AiChatReply"/>；<see cref="Completion"/> 在引擎完成时收敛。
/// </summary>
internal sealed class AiReplyCollector : IAiTurnEventSink
{
    private readonly TaskCompletionSource<AiChatReply> _completion = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly System.Text.StringBuilder _answer = new();
    private readonly System.Text.StringBuilder _reasoning = new();
    private IReadOnlyList<string> _recommendations = [];

    /// <summary>引擎完成（含无命中/异常收尾）后的最终回复。</summary>
    public Task<AiChatReply> Completion => _completion.Task;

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

    public ValueTask OnRecommendationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<string> items,
        CancellationToken ct)
    {
        _recommendations = items;
        return ValueTask.CompletedTask;
    }

    public ValueTask OnCompletedAsync(AiTurnAttemptPlan plan, AiChatReply reply, CancellationToken ct)
    {
        _completion.TrySetResult(reply);
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// 流式输出端：把归一化事件映射为 SSE 负载写入通道。写入前领取背压许可，
/// 由消费端在读到帧后发放下一枚，保证「未被消费的帧不进入已服务判定」。
/// </summary>
internal sealed class AiChunkWriter(ChannelWriter<AiChatStreamChunk> writer, SemaphoreSlim gate)
    : IAiTurnEventSink
{
    public async ValueTask OnContextResetAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false, null,
            "context_reset", "上下文已重置"), ct);

    public async ValueTask OnNoHitAsync(AiTurnAttemptPlan plan, string visibleText, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, visibleText, false, null,
            "no_hit", "未检索到相关知识"), ct);

    public async ValueTask OnTextDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, delta, false, null), ct);

    public async ValueTask OnReasoningDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false, null,
            "reasoning", null, delta), ct);

    public async ValueTask OnPhaseAsync(AiTurnAttemptPlan plan, string phase, string? text,
        AiSubAgentCallInfo? subAgent, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false, null,
            phase, text, subAgent: subAgent), ct);

    public async ValueTask OnPendingActionAsync(AiTurnAttemptPlan plan, AiPendingAction action,
        CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false, null,
            pendingAction: action), ct);

    public async ValueTask OnAnswerFinalAsync(AiTurnAttemptPlan plan, string answer, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, answer, false, null,
            "answer_final"), ct);

    public async ValueTask OnRecommendationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<string> items,
        CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, false, null,
            "recommendations", recommendations: items), ct);

    public async ValueTask OnCompletedAsync(AiTurnAttemptPlan plan, AiChatReply reply, CancellationToken ct)
        => await WriteAsync(AiTurnChunkMapper.Build(plan, string.Empty, true, reply.DegradedFrom), ct);

    private async ValueTask WriteAsync(AiChatStreamChunk chunk, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        await writer.WriteAsync(chunk, ct).ConfigureAwait(false);
    }
}
