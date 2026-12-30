using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>入队意图合并：读取 + CAS 重试，序号增量绝不因并发丢失；独立成类型以守住主仓储行数预算。</summary>
internal static class AiKnowledgeCompileRequestMerger
{
    private const int MergeMaxAttempts = 3;

    public static async Task<(bool Updated, bool Coalesced)> MergeAsync(IFreeSql fsql,
        TimeProvider timeProvider,
        Func<long, long, CancellationToken, Task<AiKnowledgeCompileState?>> loadStateAsync,
        CompileEnqueueIntent intent, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        for (var attempt = 0; attempt < MergeMaxAttempts; attempt++)
        {
            var state = await loadStateAsync(intent.KnowledgeId, intent.DocumentId, ct);
            if (state is null)
            {
                return (false, false);
            }

            var priorStatus = state.Status;
            var keepActiveLease = state.Status == AiKnowledgeCompileStatus.Compiling
                                  && state.LeaseUntil is not null && state.LeaseUntil > now;
            state.RequestNext(intent.TargetIndexGeneration, intent.Force, intent.Priority, now, keepActiveLease);
            var affected = await fsql.Update<AiKnowledgeCompileState>()
                .Set(a => a.Status, state.Status)
                .Set(a => a.Stage, state.Stage)
                .Set(a => a.ArtifactDigest, state.ArtifactDigest)
                .Set(a => a.RequestedSeq, state.RequestedSeq)
                .Set(a => a.StartedRunSeq, state.StartedRunSeq)
                .Set(a => a.CompletedSeq, state.CompletedSeq)
                .Set(a => a.RequestedForce, state.RequestedForce)
                .Set(a => a.RunningForce, state.RunningForce)
                .Set(a => a.Priority, state.Priority)
                .Set(a => a.TargetIndexGeneration, state.TargetIndexGeneration)
                .Set(a => a.ArtifactIndexGeneration, state.ArtifactIndexGeneration)
                .Set(a => a.RunToken, state.RunToken)
                .Set(a => a.LeaseOwner, state.LeaseOwner)
                .Set(a => a.LeaseUntil, state.LeaseUntil)
                .Set(a => a.HeartbeatAtUtc, state.HeartbeatAtUtc)
                .Set(a => a.NextRetryAtUtc, state.NextRetryAtUtc)
                .Set(a => a.AttemptCount, state.AttemptCount)
                .Set(a => a.ErrorCode, state.ErrorCode)
                .Set(a => a.ErrorMessage, state.ErrorMessage)
                .Set(a => a.ArtifactCountsJson, state.ArtifactCountsJson)
                .Set(a => a.StartedAtUtc, state.StartedAtUtc)
                .Set(a => a.FinishedAtUtc, state.FinishedAtUtc)
                .Set(a => a.Version + 1)
                .Set(a => a.UpdateTime, now)
                .Where(a => a.Id == state.Id && a.Version == state.Version && a.DelFlag == "0")
                .ExecuteAffrowsAsync(ct);
            if (affected == 1)
            {
                return (true, priorStatus is AiKnowledgeCompileStatus.Pending
                               or AiKnowledgeCompileStatus.Compiling);
            }
        }

        throw new ConcurrencyConflictException();
    }

    public static AiKnowledgeCompileEnqueueOutcome ToOutcome((bool Updated, bool Coalesced) merged)
        => merged.Updated
            ? new AiKnowledgeCompileEnqueueOutcome(merged.Coalesced ? 0 : 1, merged.Coalesced ? 1 : 0)
            : new AiKnowledgeCompileEnqueueOutcome(0, 0);
}
