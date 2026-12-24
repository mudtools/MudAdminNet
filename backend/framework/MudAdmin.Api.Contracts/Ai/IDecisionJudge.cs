namespace MudAdmin.Api.Contracts.Ai;

/// <summary>判官输入候选：只带定位信息与已脱敏片段，不外泄原文全文。</summary>
public sealed record AiDecisionJudgeCandidate(
    long ChunkId,
    long DocumentId,
    long KnowledgeId,
    string FileName,
    string? Heading,
    string Snippet,
    double Score);

/// <summary>判官请求：按问题意图对召回候选做相关性打分与过滤。</summary>
public sealed record AiDecisionJudgeRequest(
    long UserId,
    string Question,
    IReadOnlyList<AiDecisionJudgeCandidate> Candidates);

/// <summary>单片段打分结果（保留诊断；过滤以 <see cref="AiDecisionJudgeOutcome.KeptChunkIds"/> 为准）。</summary>
public sealed record AiDecisionJudgeScore(long ChunkId, double Score);

/// <summary>
/// 判官结果：<see cref="Degraded"/> 为 true 表示模型不可用或熔断，调用方按「全部保留」降级并记警告。
/// </summary>
public sealed record AiDecisionJudgeOutcome(
    bool Degraded,
    string? Reason,
    IReadOnlyList<long> KeptChunkIds,
    IReadOnlyList<AiDecisionJudgeScore> Scores);

/// <summary>
/// 候选相关性判官端口：实现位于 AI 适配器（模型访问与用量归因均在适配器内），
/// 熔断、超时与「失败即全部保留」降级语义由实现保证，调用方不重试。
/// </summary>
public interface IDecisionJudge
{
    Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request, CancellationToken ct = default);
}
