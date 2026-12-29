using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Indexing;

public sealed class AiKnowledgeIndexPublicationStore(
    IFreeSql fsql,
    AiKnowledgeVectorOutboxWriter outboxWriter,
    IOptions<AiRagOptions> ragOptions,
    AiKnowledgeIndexPublicationWriter publicationWriter,
    IIdGenerator idGenerator) : IAiKnowledgeIndexPublicationStore
{
    public async Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, string runId, DateTime completedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? mediaMetaJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, AiKnowledgeOcrSnapshot? baseline = null,
        CancellationToken ct = default)
    {
        if (document.Status != AiKnowledgeDocumentStatus.Processing)
        {
            throw new DomainException("文档正在索引或代次已变化");
        }
        ValidateTarget(target, document);
        var currentVersion = document.Version ?? 1;
        var currentLeaseUntil = document.LeaseUntil;
        await publicationWriter.InsertTargetAsync(target, ct);
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.IndexGeneration == target.Generation)
            .ExecuteAffrowsAsync(ct);
        await publicationWriter.InsertChunksAsync(chunks, target, ct);
        if (baseline is not null)
        {
            await AiKnowledgeOcrSnapshotAppender.AppendAsync(fsql, idGenerator, baseline, expectedVersion: null, ct);
        }
        // 分段计数只算可见分段：隐藏父行是父子提升的内部结构，不计入用户可见分段数。
        var chunkCount = chunks.Count(chunk => chunk.IsVisible);
        document.Complete(target.Generation, target.TargetId, chunkCount, completedAtUtc, enhanceNote,
            metaFieldsJson, indexDigest, diagnostics, parseProfile: document.ParseProfile,
            mediaMetaJson: mediaMetaJson);
        var affected = await BuildDocumentUpdateFromDiagnostics(
                fsql.Update<AiKnowledgeDocument>().Set(a => a.Status, AiKnowledgeDocumentStatus.Ready),
                document, AiKnowledgeVectorSyncStatus.Synced, chunkCount,
                AiKnowledgeIndexProgress.StageCompleted, 100)
            .Set(a => a.PublishedTargetId, target.TargetId)
            .Set(a => a.IndexedAt, completedAtUtc)
            .Set(a => a.LeaseUntil, null)
            .Set(a => a.LastError, null)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, completedAtUtc)
            .Where(a => a.Id == document.Id && a.Version == currentVersion
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == target.Generation
                        && a.LeaseUntil == currentLeaseUntil
                        && a.LastRunId == runId)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("文档索引租约、运行标识或版本已变化，请重新索引");
        }
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.VectorTargetId != target.TargetId)
            .ExecuteAffrowsAsync(ct);
        document.Version = currentVersion + 1;
        document.UpdateTime = completedAtUtc;
    }

    public async Task<long> PrepareExternalAsync(AiKnowledgeIndexLease lease, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, DateTime preparedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? mediaMetaJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, AiKnowledgeOcrSnapshot? baseline = null,
        CancellationToken ct = default)
    {
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == lease.DocumentId).FirstAsync(ct)
            ?? throw new ConcurrencyConflictException("知识文档不存在");
        ValidateTarget(target, document);
        if (document.Status != AiKnowledgeDocumentStatus.Processing
            || document.IndexGeneration != lease.Generation || document.LeaseUntil != lease.LeaseUntil
            || document.LastRunId != lease.RunId)
        {
            throw new ConcurrencyConflictException("文档索引租约、代次或运行标识已变化");
        }
        // 取消请求与收尾并发：立即收口为 Cancelled 并释放租约，不把结果发布出去。
        if (document.CancelRequested)
        {
            await outboxWriter.CancelIndexCoreAsync(lease, preparedAtUtc, ct);
            throw new ConcurrencyConflictException("文档已请求取消索引");
        }
        await publicationWriter.InsertTargetAsync(target, ct);
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.IndexGeneration == target.Generation)
            .ExecuteAffrowsAsync(ct);
        await publicationWriter.InsertChunksAsync(chunks, target, ct);
        if (baseline is not null)
        {
            await AiKnowledgeOcrSnapshotAppender.AppendAsync(fsql, idGenerator, baseline, expectedVersion: null, ct);
        }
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
            enhanceNote, metaFieldsJson, indexDigest, diagnostics, parseProfile: document.ParseProfile,
            mediaMetaJson: mediaMetaJson);
        var progressPlan = AiKnowledgeIndexProgress.CreatePlan(
            ragOptions.Value.IndexProgressParseWeight, ragOptions.Value.IndexProgressChunkWeight,
            ragOptions.Value.IndexProgressEmbedWeight, ragOptions.Value.IndexProgressSyncWeight);
        var affected = await BuildDocumentUpdateFromDiagnostics(
                fsql.Update<AiKnowledgeDocument>().Set(a => a.Status, AiKnowledgeDocumentStatus.Ready),
                document, AiKnowledgeVectorSyncStatus.Syncing, visibleChunkCount,
                AiKnowledgeIndexProgress.StageSyncing, progressPlan.SyncStart)
            .Set(a => a.IndexedAt, preparedAtUtc)
            .Set(a => a.LeaseUntil, null)
            .Set(a => a.LastError, null)
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, preparedAtUtc)
            .Where(a => a.Id == document.Id && a.Version == document.Version
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == lease.Generation && a.LeaseUntil == lease.LeaseUntil
                        && a.LastRunId == lease.RunId)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("文档索引租约或版本已变化");
        }
        return target.TargetId;
    }

    /// <inheritdoc />
    public Task ReplaceProofreadChunksAsync(AiKnowledgeProofreadPublishContext context,
        IReadOnlyList<AiKnowledgeChunk> chunks, AiVectorTargetSnapshot target, string runId,
        DateTime completedAtUtc, string indexDigest, string? degradedReasons = null,
        CancellationToken ct = default)
        => publicationWriter.ReplaceProofreadChunksAsync(context, chunks, target, runId, completedAtUtc,
            indexDigest, degradedReasons, ct);

    /// <inheritdoc />
    public Task<long> PrepareExternalProofreadAsync(AiKnowledgeProofreadPublishContext context,
        IReadOnlyList<AiKnowledgeChunk> chunks, AiVectorTargetSnapshot target, DateTime preparedAtUtc,
        string indexDigest, string? degradedReasons = null, CancellationToken ct = default)
        => publicationWriter.PrepareExternalProofreadAsync(context, chunks, target, preparedAtUtc, indexDigest,
            degradedReasons, ct);

    /// <summary>
    /// 索引结果落库的唯一字段映射：本地完成与外部向量准备两条发布路径共用，
    /// 新增诊断/摘要字段只改这里；<c>PublishedTargetId</c> 由调用方按目标快照单独写入。
    /// </summary>
    private static IUpdate<AiKnowledgeDocument> BuildDocumentUpdateFromDiagnostics(
        IUpdate<AiKnowledgeDocument> update, AiKnowledgeDocument document,
        string vectorSyncStatus, int chunkCount, int indexStage, int indexProgress)
        => update.Set(a => new AiKnowledgeDocument
        {
            VectorSyncStatus = vectorSyncStatus,
            VectorSyncError = null,
            ChunkCount = chunkCount,
            EnhanceNote = document.EnhanceNote,
            MetaFieldsJson = document.MetaFieldsJson,
            MediaMetaJson = document.MediaMetaJson,
            IndexDigest = document.IndexDigest,
            // 外部档回落本地后实际生效档位随之改写，必须与摘要代次一同落库
            ParseProfile = document.ParseProfile,
            // 请求档是用户选择，索引期不变；随同一语句落库避免漏更新的解释歧义
            RequestedParseProfile = document.RequestedParseProfile,
            OcrApplied = document.OcrApplied,
            OcrPages = document.OcrPages,
            UnreadablePages = document.UnreadablePages,
            OcrFailureKind = document.OcrFailureKind,
            OcrAverageConfidence = document.OcrAverageConfidence,
            LowConfidenceLines = document.LowConfidenceLines,
            LowConfidencePages = document.LowConfidencePages,
            DegradedReasons = document.DegradedReasons,
            IndexStage = indexStage,
            IndexProgress = indexProgress,
            CancelRequested = false
        });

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
}
