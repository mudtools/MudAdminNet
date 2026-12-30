using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 判定头端口：相关性判定统一入口。实现为 <c>LocalDecisionHead</c> / <c>RemoteDecisionHead</c> / <c>NullDecisionHead</c>，
/// 由唯一装配点按 <see cref="AiDecisionHeadModes"/> 选路；业务调用点只依赖本端口。
/// </summary>
public interface IDecisionHead
{
    Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request, CancellationToken ct = default);
}

/// <summary>
/// 远程判定头请求：只带检索意图与已脱敏候选摘要（片段限长），不含完整会话与租户密钥。
/// </summary>
public sealed record AiRemoteDecisionHeadRequest(
    string Intent,
    IReadOnlyList<AiRemoteDecisionHeadCandidate> Candidates,
    string Side = AiDecisionJudgeSides.Snippet,
    string? ToolName = null);

/// <summary>远程判定头候选：以 <see cref="ChunkId"/> 回传打分，避免外泄库内其它标识。</summary>
public sealed record AiRemoteDecisionHeadCandidate(
    long ChunkId,
    string FileName,
    string? Heading,
    string Snippet);

/// <summary>
/// 远程判定头响应：<c>{"items":[{"chunkId":101,"prob":0.9}]}</c>；未回传的候选按保留处理，
/// 概率低于本地保留线者剔除。
/// </summary>
public sealed record AiRemoteDecisionHeadResponse(
    IReadOnlyList<AiRemoteDecisionHeadItem> Items);

/// <summary>单个候选的远程打分（0~1）。</summary>
public sealed record AiRemoteDecisionHeadItem(long ChunkId, double Prob);
