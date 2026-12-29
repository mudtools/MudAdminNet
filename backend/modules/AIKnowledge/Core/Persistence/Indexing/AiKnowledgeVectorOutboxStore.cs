using System.Text.Json;

using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Indexing;

public sealed class AiKnowledgeVectorOutboxStore(
    IFreeSql fsql,
    AiKnowledgeVectorOutboxWriter outboxWriter,
    AiKnowledgeProofreadOutboxSynchronizer proofreadSynchronizer) : IAiKnowledgeVectorOutboxStore
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public async Task<AiVectorOutboxWork?> ClaimVectorOutboxAsync(string ownerId, DateTime nowUtc,
        TimeSpan leaseDuration, CancellationToken ct = default)
    {
        var candidates = await fsql.Select<AiKnowledgeVectorOutbox>()
            .Where(a => ((a.Status == AiKnowledgeVectorOutboxStatus.Pending
                          || a.Status == AiKnowledgeVectorOutboxStatus.Failed)
                         && (a.NextAttemptAt == null || a.NextAttemptAt <= nowUtc))
                        || (a.Status == AiKnowledgeVectorOutboxStatus.Upserting && a.LeaseUntil <= nowUtc)
                        || a.Status == AiKnowledgeVectorOutboxStatus.Upserted)
            .OrderBy(a => a.Id).Limit(20).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var document = await ResolveClaimDocumentAsync(candidate, ct);
            if (document is null)
            {
                continue;
            }
            var leaseUntil = AiKnowledgeVectorOutboxWriter.TruncateSeconds(nowUtc.Add(leaseDuration));
            var requiresUpsert = candidate.Status != AiKnowledgeVectorOutboxStatus.Upserted;
            var affected = await fsql.Update<AiKnowledgeVectorOutbox>()
                .Set(a => new AiKnowledgeVectorOutbox
                {
                    Status = requiresUpsert ? AiKnowledgeVectorOutboxStatus.Upserting : AiKnowledgeVectorOutboxStatus.Upserted,
                    OwnerId = ownerId,
                    LeaseUntil = leaseUntil,
                    LastError = null,
                    Version = (a.Version ?? 1) + 1
                })
                .Where(a => a.Id == candidate.Id && a.Version == candidate.Version
                            && a.Status == candidate.Status && a.OwnerId == candidate.OwnerId
                            && a.LeaseUntil == candidate.LeaseUntil)
                .ExecuteAffrowsAsync(ct);
            if (affected == 0)
            {
                continue;
            }
            var claimed = await fsql.Select<AiKnowledgeVectorOutbox>().Where(a => a.Id == candidate.Id).FirstAsync(ct);
            var targetRow = await fsql.Select<AiKnowledgeVectorTarget>()
                .Where(a => a.Id == candidate.TargetId).FirstAsync(ct);
            if (claimed is null || targetRow is null)
            {
                throw new ConcurrencyConflictException("向量同步任务或目标不存在");
            }
            var target = AiKnowledgeVectorOutboxWriter.ToSnapshot(targetRow);
            var records = await outboxWriter.LoadVectorRecordsAsync(target, ct);
            return new AiVectorOutboxWork(claimed.Id, claimed.Version ?? 1, ownerId,
                claimed.LeaseUntil ?? leaseUntil, target, records, requiresUpsert);
        }
        return null;
    }

    /// <summary>
    /// 解析可抢占文档：普通索引保持代次强等；校对增量按文档与最新有效任务匹配，规则在专属协作者内。
    /// </summary>
    private async Task<AiKnowledgeDocument?> ResolveClaimDocumentAsync(AiKnowledgeVectorOutbox candidate,
        CancellationToken ct)
    {
        if (!string.Equals(candidate.PublishMode, AiKnowledgeVectorPublishMode.Proofread, StringComparison.Ordinal))
        {
            return await fsql.Select<AiKnowledgeDocument>()
                .Where(a => a.Id == candidate.DocumentId && a.IndexGeneration == candidate.IndexGeneration
                            && a.Attempts == candidate.Attempts).FirstAsync(ct);
        }
        return await proofreadSynchronizer.ResolveClaimDocumentAsync(candidate, ct);
    }

    public async Task MarkVectorUpsertedAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<AiKnowledgeVectorOutbox>()
            .Set(a => new AiKnowledgeVectorOutbox
            {
                Status = AiKnowledgeVectorOutboxStatus.Upserted,
                NextAttemptAt = null,
                LastError = null
            })
            .Where(a => a.Id == outboxId && a.Version == version && a.OwnerId == ownerId
                        && a.LeaseUntil == leaseUntil && a.Status == AiKnowledgeVectorOutboxStatus.Upserting)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("向量同步租约已变化");
        }
    }

    public async Task PublishVectorOutboxAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        DateTime nowUtc, TimeSpan deleteRetention, CancellationToken ct = default)
    {
        var outbox = await fsql.Select<AiKnowledgeVectorOutbox>().Where(a => a.Id == outboxId).FirstAsync(ct)
            ?? throw new ConcurrencyConflictException("向量同步任务不存在");
        if (outbox.Version != version || outbox.OwnerId != ownerId || outbox.LeaseUntil != leaseUntil
            || outbox.Status is not (AiKnowledgeVectorOutboxStatus.Upserting or AiKnowledgeVectorOutboxStatus.Upserted))
        {
            throw new ConcurrencyConflictException("向量同步租约已变化");
        }
        if (string.Equals(outbox.PublishMode, AiKnowledgeVectorPublishMode.Proofread, StringComparison.Ordinal))
        {
            await proofreadSynchronizer.PublishAsync(outbox, version, ownerId, leaseUntil, nowUtc,
                deleteRetention, ct);
            return;
        }
        var document = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == outbox.DocumentId).FirstAsync(ct)
            ?? throw new ConcurrencyConflictException("知识文档不存在");
        if (document.Status != AiKnowledgeDocumentStatus.Ready
            || document.IndexGeneration != outbox.IndexGeneration || document.Attempts != outbox.Attempts)
        {
            throw new ConcurrencyConflictException("知识文档代次已变化");
        }
        var affected = await fsql.Update<AiKnowledgeVectorOutbox>()
            .Set(a => new AiKnowledgeVectorOutbox
            {
                Status = AiKnowledgeVectorOutboxStatus.Succeeded,
                OwnerId = null,
                LeaseUntil = null,
                NextAttemptAt = null,
                LastError = null
            })
            .Where(a => a.Id == outboxId && a.Version == version && a.OwnerId == ownerId
                        && a.LeaseUntil == leaseUntil
                        && (a.Status == AiKnowledgeVectorOutboxStatus.Upserting
                            || a.Status == AiKnowledgeVectorOutboxStatus.Upserted))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("向量同步租约已变化");
        }
        if (document.PublishedTargetId is > 0 && document.PublishedTargetId != outbox.TargetId)
        {
            var previous = await fsql.Select<AiKnowledgeVectorTarget>()
                .Where(a => a.Id == document.PublishedTargetId).FirstAsync(ct);
            if (previous is not null)
            {
                var previousTarget = AiKnowledgeVectorOutboxWriter.ToSnapshot(previous);
                await outboxWriter.CreateDeleteTombstoneAsync(previousTarget,
                    await outboxWriter.LoadVectorIdsAsync(previousTarget, ct), nowUtc, deleteRetention, ct);
            }
        }
        var documentAffected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced,
                VectorSyncError = null,
                PublishedTargetId = outbox.TargetId,
                IndexStage = AiKnowledgeIndexProgress.StageCompleted,
                IndexProgress = 100
            })
            .Set(a => a.IndexedAt, nowUtc)
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == document.Id && a.Version == document.Version
                        && a.Status == AiKnowledgeDocumentStatus.Ready
                        && a.IndexGeneration == outbox.IndexGeneration)
            .ExecuteAffrowsAsync(ct);
        if (documentAffected == 0)
        {
            throw new ConcurrencyConflictException("知识文档版本已变化");
        }
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.VectorTargetId != outbox.TargetId)
            .ExecuteAffrowsAsync(ct);
    }

    public async Task FailVectorOutboxAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        string errorMessage, DateTime nextAttemptAtUtc, CancellationToken ct = default)
    {
        var message = errorMessage.Length > AiKnowledgeVectorOutbox.MaxErrorLength
            ? errorMessage[..AiKnowledgeVectorOutbox.MaxErrorLength]
            : errorMessage;
        var outbox = await fsql.Select<AiKnowledgeVectorOutbox>().Where(a => a.Id == outboxId).FirstAsync(ct)
            ?? throw new ConcurrencyConflictException("向量同步任务不存在");
        if (string.Equals(outbox.PublishMode, AiKnowledgeVectorPublishMode.Proofread, StringComparison.Ordinal))
        {
            await proofreadSynchronizer.FailAsync(outbox, version, ownerId, leaseUntil, message, ct);
            return;
        }
        var affected = await fsql.Update<AiKnowledgeVectorOutbox>()
            .Set(a => new AiKnowledgeVectorOutbox
            {
                Status = AiKnowledgeVectorOutboxStatus.Failed,
                OwnerId = null,
                LeaseUntil = null,
                NextAttemptAt = nextAttemptAtUtc,
                LastError = message
            })
            .Where(a => a.Id == outboxId && a.Version == version && a.OwnerId == ownerId
                        && a.LeaseUntil == leaseUntil && a.Status == AiKnowledgeVectorOutboxStatus.Upserting)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("向量同步租约已变化");
        }
        await fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed,
                VectorSyncError = message,
                IndexStage = AiKnowledgeIndexProgress.StageFailed
            })
            .Where(a => a.Id == outbox.DocumentId && a.IndexGeneration == outbox.IndexGeneration
                        && a.Status == AiKnowledgeDocumentStatus.Ready)
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<AiVectorDeleteWork?> ClaimVectorDeleteAsync(string ownerId, DateTime nowUtc,
        TimeSpan leaseDuration, CancellationToken ct = default)
    {
        var candidates = await fsql.Select<AiKnowledgeVectorDelete>()
            .Where(a => (a.Status == AiKnowledgeVectorDeleteStatus.Pending
                         && (a.NextAttemptAt == null || a.NextAttemptAt <= nowUtc))
                        || (a.Status == AiKnowledgeVectorDeleteStatus.Deleting && a.LeaseUntil <= nowUtc))
            .OrderBy(a => a.Id).Limit(20).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            var leaseUntil = AiKnowledgeVectorOutboxWriter.TruncateSeconds(nowUtc.Add(leaseDuration));
            var affected = await fsql.Update<AiKnowledgeVectorDelete>()
                .Set(a => new AiKnowledgeVectorDelete
                {
                    Status = AiKnowledgeVectorDeleteStatus.Deleting,
                    OwnerId = ownerId,
                    LeaseUntil = leaseUntil,
                    LastError = null,
                    Version = (a.Version ?? 1) + 1
                })
                .Where(a => a.Id == candidate.Id && a.Version == candidate.Version
                            && a.Status == candidate.Status && a.OwnerId == candidate.OwnerId
                            && a.LeaseUntil == candidate.LeaseUntil)
                .ExecuteAffrowsAsync(ct);
            if (affected == 0)
            {
                continue;
            }
            var claimed = await fsql.Select<AiKnowledgeVectorDelete>().Where(a => a.Id == candidate.Id).FirstAsync(ct);
            if (claimed is null)
            {
                throw new ConcurrencyConflictException("向量删除任务不存在");
            }
            var ids = JsonSerializer.Deserialize<string[]>(claimed.VectorIdsJson, JsonOptions) ?? [];
            var target = new AiVectorTargetSnapshot(0, claimed.KnowledgeId, claimed.DocumentId,
                claimed.IndexGeneration, claimed.Attempts, claimed.Provider, claimed.CollectionName,
                claimed.Dimension, claimed.EmbeddingModelKey);
            return new AiVectorDeleteWork(claimed.Id, claimed.Version ?? 1, ownerId,
                claimed.LeaseUntil ?? leaseUntil, target, ids);
        }
        return null;
    }

    public async Task MarkVectorDeleteCleanedAsync(long deleteId, int version, string ownerId, DateTime leaseUntil,
        DateTime nowUtc, TimeSpan deleteRetention, CancellationToken ct = default)
    {
        var row = await fsql.Select<AiKnowledgeVectorDelete>().Where(a => a.Id == deleteId).FirstAsync(ct)
            ?? throw new ConcurrencyConflictException("向量删除任务不存在");
        if (row.Version != version || row.OwnerId != ownerId || row.LeaseUntil != leaseUntil
            || row.Status != AiKnowledgeVectorDeleteStatus.Deleting)
        {
            throw new ConcurrencyConflictException("向量删除租约已变化");
        }
        var finish = row.LastCleanupAt is not null;
        if (finish)
        {
            row.Succeed();
        }
        else
        {
            row.Retain(nowUtc, nowUtc.Add(deleteRetention));
        }
        var affected = await fsql.Update<AiKnowledgeVectorDelete>()
            .Set(a => new AiKnowledgeVectorDelete
            {
                Status = row.Status,
                OwnerId = null,
                LeaseUntil = null,
                LastCleanupAt = row.LastCleanupAt,
                NextAttemptAt = row.NextAttemptAt,
                LastError = null,
                FailureCount = row.FailureCount
            })
            .Where(a => a.Id == deleteId && a.Version == version && a.OwnerId == ownerId
                        && a.LeaseUntil == leaseUntil && a.Status == AiKnowledgeVectorDeleteStatus.Deleting)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("向量删除租约已变化");
        }
    }

    /// <summary>
    /// 清理失败：累加失败次数并重排下次尝试时间；达到上限转入死信（返回 <c>true</c>），不再被自动 Claim。
    /// </summary>
    public async Task<bool> FailVectorDeleteAsync(long deleteId, int version, string ownerId, DateTime leaseUntil,
        string errorMessage, DateTime nextAttemptAtUtc, DateTime nowUtc, int maxFailures, CancellationToken ct = default)
    {
        var row = await fsql.Select<AiKnowledgeVectorDelete>().Where(a => a.Id == deleteId).FirstAsync(ct)
                  ?? throw new ConcurrencyConflictException("向量删除任务不存在");
        if (row.Version != version || row.OwnerId != ownerId || row.LeaseUntil != leaseUntil
            || row.Status != AiKnowledgeVectorDeleteStatus.Deleting)
        {
            throw new ConcurrencyConflictException("向量删除租约已变化");
        }
        var deadLettered = row.Fail(errorMessage, nextAttemptAtUtc, nowUtc, maxFailures);
        var affected = await fsql.Update<AiKnowledgeVectorDelete>()
            .Set(a => new AiKnowledgeVectorDelete
            {
                Status = row.Status,
                OwnerId = null,
                LeaseUntil = null,
                NextAttemptAt = row.NextAttemptAt,
                LastError = row.LastError,
                FailureCount = row.FailureCount,
                DeadLetteredAt = row.DeadLetteredAt
            })
            .Where(a => a.Id == deleteId && a.Version == version && a.OwnerId == ownerId
                        && a.LeaseUntil == leaseUntil && a.Status == AiKnowledgeVectorDeleteStatus.Deleting)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("向量删除租约已变化");
        }

        return deadLettered;
    }

    /// <summary>人工重置死信：回到待清理并清零失败计数，下一轮扫描重新尝试。</summary>
    public async Task ResetVectorDeleteDeadLetterAsync(long knowledgeId, long deleteId, CancellationToken ct = default)
    {
        var row = await fsql.Select<AiKnowledgeVectorDelete>().Where(a => a.Id == deleteId).FirstAsync(ct)
                  ?? throw new ServiceException("向量删除任务不存在");
        if (row.KnowledgeId != knowledgeId)
        {
            throw new ServiceException("向量删除任务不属于该知识库");
        }
        if (row.Status != AiKnowledgeVectorDeleteStatus.DeadLetter)
        {
            throw new ServiceException("只有死信状态的向量墓碑可以重置");
        }
        row.ResetDeadLetter();
        var affected = await fsql.Update<AiKnowledgeVectorDelete>()
            .Set(a => new AiKnowledgeVectorDelete
            {
                Status = row.Status,
                FailureCount = 0,
                DeadLetteredAt = null,
                NextAttemptAt = null,
                LastError = null
            })
            .Where(a => a.Id == deleteId && a.Version == row.Version
                        && a.Status == AiKnowledgeVectorDeleteStatus.DeadLetter)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("向量删除任务状态已变化");
        }
    }
}
