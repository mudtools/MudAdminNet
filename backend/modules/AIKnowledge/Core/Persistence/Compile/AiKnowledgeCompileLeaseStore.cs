using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// 编译任务租约协调：候选扫描、条件 UPDATE 乐观 CAS 领取、心跳续租与停机释放。
/// 与入队合并分离，避免单表队列实现膨胀；所有写回都以 <see cref="AiKnowledgeCompileState.RunToken"/> fencing。
/// </summary>
public sealed partial class AiKnowledgeCompileLeaseStore(
    IFreeSql fsql,
    ILogger<AiKnowledgeCompileLeaseStore> logger)
{
    public async Task<AiKnowledgeCompileClaim?> ClaimNextAsync(string leaseOwner, TimeSpan leaseDuration,
        int maxAttempts, DateTime nowUtc, CancellationToken ct = default)
    {
        // 候选规模受 pending/过期租约限制，取数后在内存按调度优先级排序并截断 Top16：
        // FreeSql 异步查询对多列 ThenBy 的类型推断不稳定，且该排序只影响本轮选取顺序。
        // 只投影领取 CAS 必需列，避免把 ArtifactCountsJson 等大字段读进内存。
        var candidates = (await fsql.Select<AiKnowledgeCompileState>()
            .Where(a => a.DelFlag == "0")
            .Where(a => (a.Status == AiKnowledgeCompileStatus.Pending
                         && (a.NextRetryAtUtc == null || a.NextRetryAtUtc <= nowUtc))
                        || (a.Status == AiKnowledgeCompileStatus.Compiling && a.LeaseUntil != null
                            && a.LeaseUntil <= nowUtc))
            .ToListAsync(a => new { a.Id, a.Version, a.Status, a.AttemptCount, a.RequestedSeq, a.RequestedForce,
                a.LeaseUntil, a.Priority, a.UpdateTime }, ct))
            .Select(row => new ClaimCandidate(row.Id, row.Version, row.Status, row.AttemptCount,
                row.RequestedSeq, row.RequestedForce, row.LeaseUntil, row.Priority, row.UpdateTime))
            .OrderByDescending(candidate => candidate.Priority)
            .ThenBy(candidate => candidate.UpdateTime)
            .ThenBy(candidate => candidate.Id)
            .Take(16)
            .ToList();

        foreach (var candidate in candidates)
        {
            if (candidate.Status == AiKnowledgeCompileStatus.Compiling
                && candidate.AttemptCount >= maxAttempts)
            {
                await CloseExpiredLeaseAsync(candidate, nowUtc, ct);
                continue;
            }

            var runToken = Guid.NewGuid().ToString("N");
            var affected = await fsql.Update<AiKnowledgeCompileState>()
                .Set(a => a.Status, AiKnowledgeCompileStatus.Compiling)
                .Set(a => a.RunToken, runToken)
                .Set(a => a.LeaseOwner, leaseOwner)
                .Set(a => a.LeaseUntil, nowUtc.Add(leaseDuration))
                .Set(a => a.HeartbeatAtUtc, nowUtc)
                .Set(a => a.StartedRunSeq, candidate.RequestedSeq)
                .Set(a => a.RunningForce, candidate.RequestedForce)
                .Set(a => a.RequestedForce, false)
                .Set(a => a.AttemptCount + 1)
                .Set(a => a.StartedAtUtc, nowUtc)
                .Set(a => a.FinishedAtUtc, (DateTime?)null)
                .Set(a => a.Stage, (string?)null)
                .Set(a => a.Version + 1)
                .Set(a => a.UpdateTime, nowUtc)
                .Where(a => a.Id == candidate.Id && a.Version == candidate.Version && a.DelFlag == "0"
                            && ((a.Status == AiKnowledgeCompileStatus.Pending
                                 && (a.NextRetryAtUtc == null || a.NextRetryAtUtc <= nowUtc))
                                || (a.Status == AiKnowledgeCompileStatus.Compiling && a.LeaseUntil != null
                                    && a.LeaseUntil <= nowUtc)))
                .ExecuteAffrowsAsync(ct);
            if (affected != 1)
            {
                continue;
            }

            var claimed = await fsql.Select<AiKnowledgeCompileState>()
                .Where(a => a.Id == candidate.Id)
                .FirstAsync(a => new AiKnowledgeCompileClaim(a.RunToken ?? "", a.KnowledgeId, a.DocumentId,
                    (int)a.StartedRunSeq, a.AttemptCount, a.RunningForce, a.TargetIndexGeneration,
                    a.LeaseUntil ?? nowUtc.Add(leaseDuration)), ct);
            Log.Claimed(logger, claimed.KnowledgeId, claimed.DocumentId, claimed.StartedRunSeq);
            return claimed;
        }

        return null;
    }

    public async Task<bool> RenewLeaseAsync(long knowledgeId, long documentId, string runToken, string leaseOwner,
        DateTime newLeaseUntil, DateTime nowUtc, CancellationToken ct = default)
    {
        var affected = await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.LeaseUntil, newLeaseUntil)
            .Set(a => a.HeartbeatAtUtc, nowUtc)
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId
                        && a.RunToken == runToken && a.LeaseOwner == leaseOwner
                        && a.Status == AiKnowledgeCompileStatus.Compiling && a.LeaseUntil != null
                        && a.LeaseUntil > nowUtc && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        return affected == 1;
    }

    public async Task ReleaseLeaseAsync(long knowledgeId, long documentId, string runToken, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Status, AiKnowledgeCompileStatus.Pending)
            .Set(a => a.NextRetryAtUtc, nowUtc)
            .Set(a => a.RunToken, (string?)null)
            .Set(a => a.LeaseOwner, (string?)null)
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .Set(a => a.HeartbeatAtUtc, (DateTime?)null)
            .Set(a => a.Stage, (string?)null)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId
                        && a.RunToken == runToken && a.Status == AiKnowledgeCompileStatus.Compiling && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected == 1)
        {
            Log.Released(logger, knowledgeId, documentId);
        }
    }

    private async Task CloseExpiredLeaseAsync(ClaimCandidate candidate, DateTime nowUtc, CancellationToken ct)
    {
        var affected = await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Status, AiKnowledgeCompileStatus.Failed)
            .Set(a => a.ErrorCode, AiKnowledgeCompileErrorCodes.LeaseExpired)
            .Set(a => a.ErrorMessage, $"执行租约过期且尝试次数已达上限（{candidate.AttemptCount}）")
            .Set(a => a.FinishedAtUtc, nowUtc)
            .Set(a => a.NextRetryAtUtc, (DateTime?)null)
            .Set(a => a.RunToken, (string?)null)
            .Set(a => a.LeaseOwner, (string?)null)
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .Set(a => a.HeartbeatAtUtc, (DateTime?)null)
            .Set(a => a.Stage, (string?)null)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == candidate.Id && a.Version == candidate.Version && a.DelFlag == "0"
                        && a.Status == AiKnowledgeCompileStatus.Compiling)
            .ExecuteAffrowsAsync(ct);
        if (affected == 1)
        {
            Log.LeaseExpiredTerminal(logger, candidate.Id);
        }
    }

    private sealed record ClaimCandidate(long Id, int? Version, string Status, int AttemptCount, long RequestedSeq,
        bool RequestedForce, DateTime? LeaseUntil, int Priority, DateTime? UpdateTime);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "编译任务领取成功：knowledgeId={KnowledgeId}, documentId={DocumentId}, startedRunSeq={StartedRunSeq}")]
        public static partial void Claimed(ILogger logger, long knowledgeId, long documentId, int startedRunSeq);

        [LoggerMessage(Level = LogLevel.Warning, Message = "编译任务租约过期且达到尝试上限，已收口 failed：id={Id}")]
        public static partial void LeaseExpiredTerminal(ILogger logger, long id);

        [LoggerMessage(Level = LogLevel.Debug, Message = "编译任务租约已释放回 pending：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void Released(ILogger logger, long knowledgeId, long documentId);
    }
}
