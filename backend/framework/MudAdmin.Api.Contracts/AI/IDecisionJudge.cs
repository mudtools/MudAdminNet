namespace MudAdmin.Api.Contracts.AI;

/// <summary>判官输入候选：只带定位信息与已脱敏片段，不外泄原文全文。</summary>
public sealed record AiDecisionJudgeCandidate(
    long ChunkId,
    long DocumentId,
    long KnowledgeId,
    string FileName,
    string? Heading,
    string Snippet,
    double Score);

/// <summary>判官判定侧别：决定候选是否足以服务当前检索动作。</summary>
public static class AiDecisionJudgeSides
{
    public const string Snippet = "Snippet";
    public const string DeepRead = "DeepRead";
    public const string Claim = "Claim";
}

/// <summary>判官请求：按本次检索意图与侧别对召回候选做相关性打分与过滤。</summary>
public sealed record AiDecisionJudgeRequest(
    long UserId,
    string Question,
    IReadOnlyList<AiDecisionJudgeCandidate> Candidates,
    string? Intent = null,
    string Side = AiDecisionJudgeSides.Snippet,
    string? ToolName = null,
    int KeepTopN = 3);

/// <summary>单片段打分结果（保留诊断；过滤以 <see cref="AiDecisionJudgeOutcome.KeptChunkIds"/> 为准）。</summary>
public sealed record AiDecisionJudgeScore(long ChunkId, double Score);

/// <summary>
/// 判官结果：<see cref="Degraded"/> 为 true 表示模型不可用、熔断或全部批次失败，调用方按「全部保留」降级并记警告；
/// <see cref="DegradedBatches"/> 为单批失败降级保留的批次数（头部豁免候选不计入批次索引）。
/// </summary>
public sealed record AiDecisionJudgeOutcome(
    bool Degraded,
    string? Reason,
    IReadOnlyList<long> KeptChunkIds,
    IReadOnlyList<AiDecisionJudgeScore> Scores,
    int DegradedBatches = 0);

/// <summary>
/// 候选相关性判官端口：实现位于 AI 适配器（模型访问与用量归因均在适配器内），
/// 熔断、超时与「失败即全部保留」降级语义由实现保证，调用方不重试。
/// </summary>
public interface IDecisionJudge
{
    Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request, CancellationToken ct = default);
}
