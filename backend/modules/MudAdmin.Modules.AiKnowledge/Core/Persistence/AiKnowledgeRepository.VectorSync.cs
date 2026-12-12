using System.Globalization;
using System.Text.Json;

using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed partial class AiKnowledgeRepository
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public async Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime completedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, CancellationToken ct = default)
    {
        if (document.Status != AiKnowledgeDocumentStatus.Processing)
        {
            throw new DomainException("文档正在索引或代次已变化");
        }
        ValidateTarget(target, document);
        var currentVersion = document.Version ?? 1;
        var currentLeaseUntil = document.LeaseUntil;
        await InsertTargetAsync(target, ct);
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.IndexGeneration == target.Generation)
            .ExecuteAffrowsAsync(ct);
        await InsertChunksAsync(chunks, target, ct);
        // 分段计数只算可见分段：隐藏父行是父子提升的内部结构，不计入用户可见分段数。
        var chunkCount = chunks.Count(chunk => chunk.IsVisible);
        document.Complete(target.Generation, target.TargetId, chunkCount, completedAtUtc, enhanceNote,
            metaFieldsJson, indexDigest, diagnostics);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced,
                VectorSyncError = null,
                PublishedTargetId = target.TargetId,
                ChunkCount = chunkCount,
                EnhanceNote = document.EnhanceNote,
                MetaFieldsJson = document.MetaFieldsJson,
                IndexDigest = document.IndexDigest,
                OcrApplied = document.OcrApplied,
                OcrPages = document.OcrPages,
                UnreadablePages = document.UnreadablePages,
                OcrFailureKind = document.OcrFailureKind,
                OcrAverageConfidence = document.OcrAverageConfidence,
                LowConfidenceLines = document.LowConfidenceLines,
                LowConfidencePages = document.LowConfidencePages,
                DegradedReasons = document.DegradedReasons,
                IndexStage = AiKnowledgeIndexProgress.StageCompleted,
                IndexProgress = 100,
                CancelRequested = false
            })
            .Set(a => a.IndexedAt, completedAtUtc)
            .Set(a => a.LeaseUntil, null)
            .Set(a => a.LastError, null)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, completedAtUtc)
            .Where(a => a.Id == document.Id && a.Version == currentVersion
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == target.Generation
                        && a.LeaseUntil == currentLeaseUntil)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("文档索引租约或版本已变化，请重新索引");
        }
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.VectorTargetId != target.TargetId)
            .ExecuteAffrowsAsync(ct);
        document.Version = currentVersion + 1;
        document.UpdateTime = completedAtUtc;
    }

    public async Task<long> PrepareExternalAsync(AiKnowledgeIndexLease lease, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime preparedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, CancellationToken ct = default)
    {
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == lease.DocumentId).FirstAsync(ct)
            ?? throw new ConcurrencyConflictException("知识文档不存在");
        ValidateTarget(target, document);
        if (document.Status != AiKnowledgeDocumentStatus.Processing
            || document.IndexGeneration != lease.Generation || document.LeaseUntil != lease.LeaseUntil)
        {
            throw new ConcurrencyConflictException("文档索引租约或代次已变化");
        }
        // 取消请求与收尾并发：立即收口为 Cancelled 并释放租约，不把结果发布出去。
        if (document.CancelRequested)
        {
            await CancelIndexCoreAsync(lease, preparedAtUtc, ct);
            throw new ConcurrencyConflictException("文档已请求取消索引");
        }
        await InsertTargetAsync(target, ct);
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.IndexGeneration == target.Generation)
            .ExecuteAffrowsAsync(ct);
        await InsertChunksAsync(chunks, target, ct);
        // FreeSql 无法在 Set 表达式中翻译集合 Count，先算好可见块数再落库。
        var visibleChunkCount = chunks.Count(chunk => chunk.IsVisible);
        await fsql.Insert(new AiKnowledgeVectorOutbox
        {
            Id = target.TargetId,
            TargetId = target.TargetId,
            KnowledgeId = target.KnowledgeId,
            DocumentId = target.DocumentId,
            IndexGeneration = target.Generation,
            Attempts = target.Attempts
        }).ExecuteAffrowsAsync(ct);
        document.PrepareExternalIndex(target.TargetId, visibleChunkCount, preparedAtUtc,
            enhanceNote, metaFieldsJson, indexDigest, diagnostics);
        var progressPlan = IndexProgressPlan;
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Syncing,
                VectorSyncError = null,
                ChunkCount = visibleChunkCount,
                EnhanceNote = document.EnhanceNote,
                MetaFieldsJson = document.MetaFieldsJson,
                IndexDigest = document.IndexDigest,
                OcrApplied = document.OcrApplied,
                OcrPages = document.OcrPages,
                UnreadablePages = document.UnreadablePages,
                OcrFailureKind = document.OcrFailureKind,
                OcrAverageConfidence = document.OcrAverageConfidence,
                LowConfidenceLines = document.LowConfidenceLines,
                LowConfidencePages = document.LowConfidencePages,
                DegradedReasons = document.DegradedReasons,
                IndexStage = AiKnowledgeIndexProgress.StageSyncing,
                IndexProgress = progressPlan.SyncStart,
                CancelRequested = false
            })
            .Set(a => a.IndexedAt, preparedAtUtc)
            .Set(a => a.LeaseUntil, null)
            .Set(a => a.LastError, null)
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, preparedAtUtc)
            .Where(a => a.Id == document.Id && a.Version == document.Version
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == lease.Generation && a.LeaseUntil == lease.LeaseUntil)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("文档索引租约或版本已变化");
        }
        return target.TargetId;
    }

    public async Task<bool> FailAsync(AiKnowledgeIndexLease lease, string errorMessage,
        DocumentOcrFailureKind ocrFailureKind = DocumentOcrFailureKind.None, CancellationToken ct = default)
    {
        var message = errorMessage.Length > AiKnowledgeDocument.MaxErrorLength
            ? errorMessage[..AiKnowledgeDocument.MaxErrorLength]
            : errorMessage;
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Failed)
            .Set(a => new AiKnowledgeDocument
            {
                LastError = message,
                OcrFailureKind = ocrFailureKind == DocumentOcrFailureKind.None
                    ? null
                    : ocrFailureKind.ToString(),
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed,
                VectorSyncError = message,
                IndexStage = AiKnowledgeIndexProgress.StageFailed,
                CancelRequested = false
            })
            .Set(a => a.LeaseUntil, null)
            .Set(a => new AiKnowledgeDocument { Version = (a.Version ?? 1) + 1 })
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == lease.DocumentId
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == lease.Generation && a.LeaseUntil == lease.LeaseUntil)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<IReadOnlyList<AiKnowledgeRetrievalTarget>> ListRetrievalTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget>()
            .InnerJoin((document, knowledge, target) => document.KnowledgeId == knowledge.Id)
            .InnerJoin((document, knowledge, target) =>
                target.Id == document.PublishedTargetId && target.DocumentId == document.Id)
            .Where((document, knowledge, target) => ids.Contains(knowledge.Id)
                && knowledge.Status == AiKnowledgeStatus.Enabled
                && document.Status == AiKnowledgeDocumentStatus.Ready)
            .ToListAsync((document, knowledge, target) => new AiKnowledgeRetrievalTarget(
                knowledge.Id, document.Id, target.IndexGeneration, new AiVectorTargetSnapshot(
                    target.Id, target.KnowledgeId, target.DocumentId, target.IndexGeneration, target.Attempts,
                    target.Provider, target.CollectionName, target.Dimension, target.EmbeddingModelKey)), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeRetrievalSetting>> ListRetrievalSettingsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeRow>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new AiKnowledgeRetrievalSetting(a.Id, a.VectorSimilarityWeight, a.VectorOnly,
                a.RankFeatureEnabled, a.MetadataSchemaJson), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeQueryExpansionSetting>> ListQueryExpansionSettingsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeRow>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new AiKnowledgeQueryExpansionSetting(a.Id, a.QueryExpansionEnabled,
                a.QueryExpansionModelKey), ct);
    }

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
            var document = await fsql.Select<AiKnowledgeDocument>()
                .Where(a => a.Id == candidate.DocumentId && a.IndexGeneration == candidate.IndexGeneration
                            && a.Attempts == candidate.Attempts).FirstAsync(ct);
            if (document is null || document.Status != AiKnowledgeDocumentStatus.Ready)
            {
                continue;
            }
            var leaseUntil = TruncateSeconds(nowUtc.Add(leaseDuration));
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
            var target = ToSnapshot(targetRow);
            var records = await LoadVectorRecordsAsync(target, ct);
            return new AiVectorOutboxWork(claimed.Id, claimed.Version ?? 1, ownerId,
                claimed.LeaseUntil ?? leaseUntil, target, records, requiresUpsert);
        }
        return null;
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
                var previousTarget = ToSnapshot(previous);
                var ids = await LoadVectorIdsAsync(previousTarget, ct);
                await CreateDeleteTombstoneAsync(previousTarget, ids, nowUtc, deleteRetention, ct);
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
            var leaseUntil = TruncateSeconds(nowUtc.Add(leaseDuration));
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

    private static void ValidateTarget(AiVectorTargetSnapshot target, AiKnowledgeDocument document)
    {
        if (target.TargetId <= 0 || target.DocumentId != document.Id || target.KnowledgeId != document.KnowledgeId
            || target.Generation != document.IndexGeneration || target.Attempts != document.Attempts
            || target.Dimension <= 0 || string.IsNullOrWhiteSpace(target.Provider)
            || string.IsNullOrWhiteSpace(target.Collection))
        {
            throw new DomainException("向量目标快照与知识文档不一致");
        }
    }

    private async Task InsertTargetAsync(AiVectorTargetSnapshot target, CancellationToken ct)
    {
        await fsql.Insert(new AiKnowledgeVectorTarget
        {
            Id = target.TargetId,
            KnowledgeId = target.KnowledgeId,
            DocumentId = target.DocumentId,
            IndexGeneration = target.Generation,
            Attempts = target.Attempts,
            Provider = target.Provider,
            CollectionName = target.Collection,
            Dimension = target.Dimension,
            EmbeddingModelKey = target.EmbeddingModelKey
        }).ExecuteAffrowsAsync(ct);
    }

    /// <summary>
    /// 分段分批写入：长文档在 BuiltIn 向量模式下每行携带向量 BLOB，一次性 INSERT 可达数十 MB，
    /// 极易触发 MySQL max_allowed_packet 或命令超时并导致连接 Broken；按批提交可把单条 SQL 控制在安全范围内。
    /// </summary>
    private async Task InsertChunksAsync(IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, CancellationToken ct)
    {
        const int insertBatchSize = 200;
        foreach (var chunk in chunks)
        {
            chunk.IndexGeneration = target.Generation;
            chunk.VectorTargetId = target.TargetId;
        }
        if (chunks.Count == 0)
        {
            return;
        }
        var list = chunks.ToList();
        var inserted = 0;
        for (var offset = 0; offset < list.Count; offset += insertBatchSize)
        {
            var take = Math.Min(insertBatchSize, list.Count - offset);
            inserted += await fsql.Insert(list.GetRange(offset, take)).ExecuteAffrowsAsync(ct);
        }
        if (inserted != chunks.Count)
        {
            throw new ServiceException("知识分段写入数量不一致");
        }
    }

    private async Task<IReadOnlyList<AiVectorRecord>> LoadVectorRecordsAsync(AiVectorTargetSnapshot target,
        CancellationToken ct)
    {
        var rows = await fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.VectorTargetId == target.TargetId && a.IndexGeneration == target.Generation
                        && a.IsVisible)
            .OrderBy(a => a.ChunkNo).ToListAsync(ct);
        return rows.Select(chunk => new AiVectorRecord(
            $"{target.TargetId.ToString(CultureInfo.InvariantCulture)}:{chunk.Id.ToString(CultureInfo.InvariantCulture)}",
            chunk.KnowledgeId, chunk.DocumentId, chunk.Id, chunk.IndexGeneration,
            new ReadOnlyMemory<float>(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(chunk.Vector).ToArray())))
            .ToArray();
    }

    private async Task<IReadOnlyList<string>> LoadVectorIdsAsync(AiVectorTargetSnapshot target,
        CancellationToken ct)
    {
        var records = await LoadVectorRecordsAsync(target, ct);
        return records.Select(record => record.Id).ToArray();
    }

    private async Task CreateDeleteTombstonesAsync(long knowledgeId, long? documentId, DateTime nowUtc,
        TimeSpan retention, CancellationToken ct)
    {
        var query = fsql.Select<AiKnowledgeVectorTarget>().Where(a => a.KnowledgeId == knowledgeId);
        if (documentId is > 0)
        {
            query = query.Where(a => a.DocumentId == documentId.Value);
        }
        var targets = await query.ToListAsync(ct);
        foreach (var row in targets)
        {
            var target = ToSnapshot(row);
            if (IsBuiltIn(target.Provider))
            {
                continue;
            }
            var ids = await LoadVectorIdsAsync(target, ct);
            await CreateDeleteTombstoneAsync(target, ids, nowUtc, retention, ct);
        }
    }

    private async Task CreateDeleteTombstoneAsync(AiVectorTargetSnapshot target, IReadOnlyList<string> ids,
        DateTime nowUtc, TimeSpan retention, CancellationToken ct)
    {
        if (IsBuiltIn(target.Provider))
        {
            return;
        }
        var activeLease = await fsql.Select<AiKnowledgeVectorOutbox>()
            .Where(a => a.TargetId == target.TargetId
                        && a.Status == AiKnowledgeVectorOutboxStatus.Upserting && a.LeaseUntil > nowUtc)
            .ToListAsync(a => a.LeaseUntil, ct);
        await fsql.InsertOrUpdate<AiKnowledgeVectorDelete>()
            .SetSource(new AiKnowledgeVectorDelete
            {
                Id = target.TargetId,
                DedupeKey = $"{target.DocumentId}:{target.Generation}:{target.Attempts}:{target.Provider}",
                KnowledgeId = target.KnowledgeId,
                DocumentId = target.DocumentId,
                IndexGeneration = target.Generation,
                Attempts = target.Attempts,
                Provider = target.Provider,
                CollectionName = target.Collection,
                Dimension = target.Dimension,
                EmbeddingModelKey = target.EmbeddingModelKey,
                VectorIdsJson = JsonSerializer.Serialize(ids, JsonOptions),
                RetainUntil = nowUtc.Add(retention),
                NextAttemptAt = activeLease.Count > 0 ? activeLease.Max() : null
            }).IfExistsDoNothing().ExecuteAffrowsAsync(ct);
    }

    private async Task CreateUnpublishedDeleteTombstonesAsync(long documentId, long? publishedTargetId,
        DateTime nowUtc, TimeSpan retention, CancellationToken ct)
    {
        var query = fsql.Select<AiKnowledgeVectorTarget>().Where(a => a.DocumentId == documentId);
        if (publishedTargetId is > 0)
        {
            query = query.Where(a => a.Id != publishedTargetId);
        }
        foreach (var row in await query.ToListAsync(ct))
        {
            var target = ToSnapshot(row);
            if (IsBuiltIn(target.Provider))
            {
                continue;
            }
            await CreateDeleteTombstoneAsync(target, await LoadVectorIdsAsync(target, ct), nowUtc, retention, ct);
        }
    }

    private async Task SupersedeOutboxesAsync(long knowledgeId, long? documentId, CancellationToken ct)
    {
        var query = fsql.Select<AiKnowledgeVectorOutbox>().Where(a => a.KnowledgeId == knowledgeId);
        if (documentId is > 0)
        {
            query = query.Where(a => a.DocumentId == documentId.Value);
        }
        var rows = await query.Where(a => a.Status != AiKnowledgeVectorOutboxStatus.Succeeded
            && a.Status != AiKnowledgeVectorOutboxStatus.Superseded).ToListAsync(ct);
        foreach (var row in rows)
        {
            await fsql.Update<AiKnowledgeVectorOutbox>()
                .Set(a => new AiKnowledgeVectorOutbox
                {
                    Status = AiKnowledgeVectorOutboxStatus.Superseded,
                    OwnerId = null,
                    LeaseUntil = null,
                    NextAttemptAt = null,
                    Version = a.Version + 1
                }).Where(a => a.Id == row.Id).ExecuteAffrowsAsync(ct);
        }
    }

    private static AiVectorTargetSnapshot ToSnapshot(AiKnowledgeVectorTarget target)
        => new(target.Id, target.KnowledgeId, target.DocumentId, target.IndexGeneration, target.Attempts,
            target.Provider, target.CollectionName, target.Dimension, target.EmbeddingModelKey);

    private static bool IsBuiltIn(string provider)
        => string.Equals(provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase);

    private static DateTime TruncateSeconds(DateTime value)
        => new(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, value.Kind);
}
