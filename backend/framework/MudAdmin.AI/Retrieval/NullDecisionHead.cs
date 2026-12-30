using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 关闭态判定头（<c>Ai:Rag:Judge:Head:Mode=off</c>）：全量保留候选、不做任何判定，
/// 零模型调用、零 token 用量，只记一条 <c>head=off</c> 的 skipped 指标。
/// </summary>
internal sealed class NullDecisionHead : IDecisionHead
{
    public Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var allChunkIds = request.Candidates.Select(static candidate => candidate.ChunkId).ToArray();
        AiKnowledgeMetrics.OnJudge(allChunkIds.Length, "skipped", head: AiDecisionHeadModes.Off);
        return Task.FromResult(new AiDecisionJudgeOutcome(false, "head_off", allChunkIds, []));
    }
}
