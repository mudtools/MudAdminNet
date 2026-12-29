using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Indexing;

/// <summary>
/// 校对增量向量同步：按文档与最新有效任务抢占发件箱，切换时代收口校对代次，失败只写校对子状态。
/// 从通用发件箱存储中拆出，保持普通索引分支逻辑不被校对规则污染。
/// </summary>
public sealed class AiKnowledgeProofreadOutboxSynchronizer(
    IFreeSql fsql,
    AiKnowledgeVectorOutboxWriter outboxWriter,
    IAiKnowledgeOcrPublishTaskStore publishTaskStore)
{
    /// <summary>
    /// 解析可抢占文档：校对增量只按文档与最新有效任务匹配，
    /// 否则目标代次永远领先文档一行，任务将无法被 claim。
    /// </summary>
    public async Task<AiKnowledgeDocument?> ResolveClaimDocumentAsync(AiKnowledgeVectorOutbox candidate,
        CancellationToken ct)
    {
        var document = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == candidate.DocumentId && a.Status == AiKnowledgeDocumentStatus.Ready).FirstAsync(ct);
        if (document is null || candidate.ProofreadTaskId is not > 0)
        {
            return null;
        }
        var task = await publishTaskStore.GetTaskAsync(candidate.ProofreadTaskId.Value, ct);
        var latest = await publishTaskStore.GetLatestActiveTaskAsync(candidate.DocumentId, ct);
        var active = task is not null && latest is not null && latest.Id == task.Id
            && task.Status is AiKnowledgeOcrPublishTaskStatus.Pending
                or AiKnowledgeOcrPublishTaskStatus.Processing
                or AiKnowledgeOcrPublishTaskStatus.VectorSyncing;
        if (active)
        {
            return document;
        }

        // 任务已被新任务或重跑取代：直接终态关闭旧 Outbox，避免死信堆积与重复切换。
        await fsql.Update<AiKnowledgeVectorOutbox>()
            .Set(a => new AiKnowledgeVectorOutbox
            {
                Status = AiKnowledgeVectorOutboxStatus.Failed,
                OwnerId = null,
                LeaseUntil = null,
                NextAttemptAt = null,
                LastError = "校对发布已被更新的重跑或校对任务取代"
            })
            .Where(a => a.Id == candidate.Id && a.Version == candidate.Version
                        && a.Status == candidate.Status)
            .ExecuteAffrowsAsync(ct);
        return null;
    }

    /// <summary>校对增量发布切换：只推进校对冗余列与新目标代次，不触碰主索引的向量同步状态与进度。</summary>
    public async Task PublishAsync(AiKnowledgeVectorOutbox outbox, int version, string ownerId,
        DateTime leaseUntil, DateTime nowUtc, TimeSpan deleteRetention, CancellationToken ct)
    {
        var document = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == outbox.DocumentId).FirstAsync(ct);
        var task = outbox.ProofreadTaskId is > 0
            ? await publishTaskStore.GetTaskAsync(outbox.ProofreadTaskId.Value, ct)
            : null;
        // 幂等：任务已收口且目标已生效时直接完成 Outbox，支持向量任务重放。
        if (document is { Status: AiKnowledgeDocumentStatus.Ready, PublishedTargetId: > 0 }
            && document.PublishedTargetId == outbox.TargetId
            && task is { Status: AiKnowledgeOcrPublishTaskStatus.Succeeded })
        {
            await TerminateOutboxSucceededAsync(outbox.Id, version, ownerId, leaseUntil, ct);
            return;
        }
        if (document is null || document.Status != AiKnowledgeDocumentStatus.Ready || task is null
            || task.Status is AiKnowledgeOcrPublishTaskStatus.Superseded
                or AiKnowledgeOcrPublishTaskStatus.Failed
                or AiKnowledgeOcrPublishTaskStatus.Succeeded
            || string.IsNullOrWhiteSpace(task.PublishDigest))
        {
            await TerminateOutboxFailedAsync(outbox.Id, version, ownerId, leaseUntil,
                "校对发布已被更新的重跑或校对任务取代", ct);
            return;
        }
        var latest = await publishTaskStore.GetLatestActiveTaskAsync(document.Id, ct);
        if (latest is null || latest.Id != task.Id
            || task.Status is not (AiKnowledgeOcrPublishTaskStatus.Processing
                or AiKnowledgeOcrPublishTaskStatus.VectorSyncing))
        {
            await TerminateOutboxFailedAsync(outbox.Id, version, ownerId, leaseUntil,
                "校对发布已被更新的重跑或校对任务取代", ct);
            task.Supersede();
            await publishTaskStore.SaveTaskAsync(task, task.Version, ct);
            return;
        }

        var isActive = string.Equals(task.Mode, AiKnowledgeOcrPublishMode.Correction, StringComparison.Ordinal);
        var chunkCount = Convert.ToInt32(await fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.VectorTargetId == outbox.TargetId && a.IsVisible).CountAsync(ct));
        await TerminateOutboxSucceededAsync(outbox.Id, version, ownerId, leaseUntil, ct);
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
        document.CompleteProofreadSync(isActive, isActive ? task.PayloadHash : null,
            isActive ? AiKnowledgeProofreadStatus.Active : AiKnowledgeProofreadStatus.None,
            task.PublishDigest, outbox.TargetId, outbox.IndexGeneration, chunkCount, nowUtc);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.PublishedTargetId, document.PublishedTargetId)
            .Set(a => a.IndexGeneration, document.IndexGeneration)
            .Set(a => a.ChunkCount, document.ChunkCount)
            .Set(a => a.IndexDigest, document.IndexDigest)
            .Set(a => a.ProofreadAppliedHash, document.ProofreadAppliedHash)
            .Set(a => a.ProofreadStatus, document.ProofreadStatus)
            .Set(a => a.ProofreadSyncStatus, document.ProofreadSyncStatus)
            .Set(a => a.ProofreadSyncError, document.ProofreadSyncError)
            .Set(a => a.IndexedAt, document.IndexedAt)
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == document.Id && a.Version == document.Version
                        && a.Status == AiKnowledgeDocumentStatus.Ready
                        && a.ProofreadSyncStatus == AiKnowledgeProofreadSyncStatus.Syncing)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("知识文档版本或校对同步状态已变化");
        }
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.VectorTargetId != outbox.TargetId)
            .ExecuteAffrowsAsync(ct);
        task.Succeed();
        await publishTaskStore.SaveTaskAsync(task, task.Version, ct);
    }

    /// <summary>校对增量同步失败：只收口校对子状态与任务，主索引代次/目标/错误列一律不动。</summary>
    public async Task FailAsync(AiKnowledgeVectorOutbox outbox, int version, string ownerId,
        DateTime leaseUntil, string message, CancellationToken ct)
    {
        // 与索引分支一致先做 fencing：迟到所有者不得收口已被重新抢占的校对任务。
        if (outbox.Version != version || outbox.OwnerId != ownerId || outbox.LeaseUntil != leaseUntil
            || outbox.Status is not (AiKnowledgeVectorOutboxStatus.Upserting
                or AiKnowledgeVectorOutboxStatus.Upserted))
        {
            throw new ConcurrencyConflictException("向量同步租约已变化");
        }
        if (outbox.ProofreadTaskId is > 0)
        {
            var task = await publishTaskStore.GetTaskAsync(outbox.ProofreadTaskId.Value, ct);
            if (task is not null && task.Status is not (AiKnowledgeOcrPublishTaskStatus.Failed
                    or AiKnowledgeOcrPublishTaskStatus.Succeeded
                    or AiKnowledgeOcrPublishTaskStatus.Superseded))
            {
                task.Fail(message);
                await publishTaskStore.SaveTaskAsync(task, task.Version, ct);
            }
        }
        await fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument
            {
                ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Failed,
                ProofreadSyncError = message
            })
            .Where(a => a.Id == outbox.DocumentId && a.Status == AiKnowledgeDocumentStatus.Ready)
            .ExecuteAffrowsAsync(ct);
    }

    private async Task TerminateOutboxSucceededAsync(long outboxId, int version, string ownerId,
        DateTime leaseUntil, CancellationToken ct)
    {
        await fsql.Update<AiKnowledgeVectorOutbox>()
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
    }

    private async Task TerminateOutboxFailedAsync(long outboxId, int version, string ownerId,
        DateTime leaseUntil, string errorMessage, CancellationToken ct)
    {
        await fsql.Update<AiKnowledgeVectorOutbox>()
            .Set(a => new AiKnowledgeVectorOutbox
            {
                Status = AiKnowledgeVectorOutboxStatus.Failed,
                OwnerId = null,
                LeaseUntil = null,
                NextAttemptAt = null,
                LastError = errorMessage
            })
            .Where(a => a.Id == outboxId && a.Version == version && a.OwnerId == ownerId
                        && a.LeaseUntil == leaseUntil
                        && (a.Status == AiKnowledgeVectorOutboxStatus.Upserting
                            || a.Status == AiKnowledgeVectorOutboxStatus.Upserted))
            .ExecuteAffrowsAsync(ct);
    }
}
