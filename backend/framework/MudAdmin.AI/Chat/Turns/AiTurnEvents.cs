using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 状态机的输出端：流式与非流式共用同一套语义事件，仅由实现决定「聚合返回」还是「逐帧下发」。
/// </summary>
internal interface IAiTurnEventSink
{
    ValueTask OnContextResetAsync(AiTurnAttemptPlan plan, CancellationToken ct);

    ValueTask OnNoHitAsync(AiTurnAttemptPlan plan, string visibleText, CancellationToken ct);

    ValueTask OnTextDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct);

    ValueTask OnReasoningDeltaAsync(AiTurnAttemptPlan plan, string delta, CancellationToken ct);

    ValueTask OnPhaseAsync(AiTurnAttemptPlan plan, string phase, string? text,
        AiSubAgentCallInfo? subAgent, CancellationToken ct);

    ValueTask OnPendingActionAsync(AiTurnAttemptPlan plan, AiPendingAction action, CancellationToken ct);

    /// <summary>引用绑定改写答案后的整体重写帧（流式专用；非流式以最终答案返回）。</summary>
    ValueTask OnAnswerFinalAsync(AiTurnAttemptPlan plan, string answer, CancellationToken ct);

    /// <summary>
    /// 引用集合补帧（流式专用）：正文与重写帧之后下发，携带本轮最终引用与审计摘要，
    /// 供前端在流结束前刷新引用面板与渲染可信度角标；非流式由回复对象直接携带。
    /// </summary>
    ValueTask OnCitationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<AiChatCitation> citations,
        AiCitationAuditSummary? audit, CancellationToken ct);

    ValueTask OnRecommendationsAsync(AiTurnAttemptPlan plan, IReadOnlyList<string> items, CancellationToken ct);

    ValueTask OnCompletedAsync(AiTurnAttemptPlan plan, AiChatReply reply, CancellationToken ct);
}

/// <summary>模型流式输出的归一化事件：引擎只消费本类型，不接触 MAF 响应对象。</summary>
internal abstract record AiModelStreamEvent;

/// <summary>正文增量（已过掩码滑窗，可直接下发/累积）。</summary>
internal sealed record AiModelTextDelta(string Text) : AiModelStreamEvent;

/// <summary>思考增量（已过掩码滑窗，走独立 reasoning 帧）。</summary>
internal sealed record AiModelReasoningDelta(string Text) : AiModelStreamEvent;

/// <summary>工具调用开始（用于下发 tool_call 阶段帧并登记耗时起点）。</summary>
internal sealed record AiModelToolStarted(string CallId, string ToolName) : AiModelStreamEvent;

/// <summary>工具调用完成（用于下发 tool_result 阶段帧并出队子智能体展示信息）。</summary>
internal sealed record AiModelToolCompleted(string CallId) : AiModelStreamEvent;

/// <summary>上游用量增量（引擎按帧累加，未回传时为 0）。</summary>
internal sealed record AiModelUsage(int InputTokens, int OutputTokens) : AiModelStreamEvent;

/// <summary>非流式模型调用结果：最终回答、思考原文与本轮 token 用量；自动运行时附加工具调用轨迹。</summary>
internal sealed record AiModelRunResult(string Answer, string? Reasoning, int InputTokens, int OutputTokens,
    IReadOnlyList<AiToolCallTrace>? ToolCallTraces = null);
