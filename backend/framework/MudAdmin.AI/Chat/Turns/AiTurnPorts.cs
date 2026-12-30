using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>引擎与阶段类之间的内部端口：便于单元测试替换，不改变依赖方向。</summary>
internal interface IAiTurnPlanner
{
    Task<(AiTurnPreparation Preparation, AiTurnAttemptPlan Plan)> PrepareAsync(AiChatRequest request,
        AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker, CancellationToken ct);

    Task<AiTurnAttemptPlan> PrepareFallbackAsync(AiTurnPreparation preparation, AiModelDescriptor fallbackModel,
        AiTurnCallContext call, IAiSubAgentInvoker? subAgentInvoker, CancellationToken ct);
}

/// <summary>模型执行端口：只暴露归一化结果与事件，MAF 类型不外泄。</summary>
internal interface IAiModelTurnRunner
{
    Task<AiModelRunResult> InvokeAsync(AiTurnAttemptPlan plan, CancellationToken ct);

    Task<AiModelStreamSession> OpenStreamAsync(AiTurnAttemptPlan plan, CancellationToken ct);

    /// <summary>无工具独立模型调用（终答合成兜底用）：不带任何工具与工具调用轨迹，不计对话用量行。</summary>
    Task<AiModelRunResult> InvokeWithoutToolsAsync(AiModelDescriptor model, string? instructions,
        IReadOnlyList<ChatMessage> messages, int maxOutputTokens, CancellationToken ct)
        => Task.FromResult(new AiModelRunResult(string.Empty, null, 0, 0));

    /// <summary>检索场景无工具模型调用（编译证据探测用）：用量按检索场景独立记账，不占对话预扣。</summary>
    Task<AiModelRunResult> InvokeRetrievalSceneAsync(AiModelDescriptor model, long userId, string? instructions,
        IReadOnlyList<ChatMessage> messages, int maxOutputTokens, CancellationToken ct)
        => Task.FromResult(new AiModelRunResult(string.Empty, null, 0, 0));
}

/// <summary>配额账本端口：预扣、归还与输出结算三段分开，调用方持有本跳预留清单。</summary>
internal interface IAiQuotaLedger
{
    Task<AiQuotaReservation> ReserveAsync(AiTurnAttemptPlan plan, CancellationToken ct);

    Task ReleaseAsync(IReadOnlyList<AiQuotaReservation> reservations, CancellationToken ct);

    Task CommitOutputAsync(string modelKey, int outputTokens, CancellationToken ct);
}

/// <summary>单次预扣条目（实际服务模型 + 输入 token），归还按同口径回退。</summary>
internal readonly record struct AiQuotaReservation(string ModelKey, int InputTokens);

/// <summary>用量写入端口：一行一请求，父子轮归因由调用方随计划传入。</summary>
internal interface IAiChatUsageWriter
{
    Task WriteAsync(AiTurnAttemptPlan plan, bool success, bool stream, long startedAt, int inputTokens,
        int outputTokens, string? degradedFrom, CancellationToken ct);
}

/// <summary>回答后处理端口：掩码、引用绑定、推荐与落库思考副本口径。</summary>
internal interface IAiResponseFinalizer
{
    Task<string> MaskAsync(string content, CancellationToken ct);

    Task<IAiStreamingMask> StartStreamingMaskAsync(CancellationToken ct);

    /// <param name="retrieval">本次尝试的检索账本；agentic 模式下作为引用绑定全集，prefetch 忽略。</param>
    Task<(string Answer, IReadOnlyList<AiChatCitation> Citations)> FinalizeAnswerAsync(AiTurnPreparation preparation,
        string answer, CancellationToken ct, AiRetrievalLedger? retrieval = null);

    /// <summary>
    /// 定稿 + 只读引用审计 + strict 降级：审计在绑定后执行，绝不重写编号或篡改绑定集合；
    /// 未启用/无审计器/无引用时审计摘要为 null（warn 档原样返回，strict 剔除未核实标记与引用）。
    /// </summary>
    Task<(string Answer, IReadOnlyList<AiChatCitation> Citations, AiCitationAuditSummary? Audit)>
        FinalizeAnswerWithAuditAsync(AiTurnPreparation preparation, string answer, CancellationToken ct,
            AiRetrievalLedger? retrieval = null);

    Task<string?> MaskReasoningAsync(string? reasoning, CancellationToken ct);

    Task<IReadOnlyList<string>> RecommendAsync(AiTurnPreparation preparation, AiModelDescriptor model,
        string answer, CancellationToken ct);

    string? PersistableReasoning(string? reasoning);
}

/// <summary>
/// 轮次落库端口：引擎只经此访问 CQRS 写入。
/// 返回本轮 user/assistant seq；空正文/未登录/落库失败时返回 null（调用方据此决定是否在结束帧下发 assistantSeq）。
/// </summary>
internal interface IAiTurnRecorder
{
    Task<AiChatTurnWriteResult?> AppendTurnAsync(AiTurnAppend append, CancellationToken ct);
}
