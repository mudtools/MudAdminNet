using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed class AiKnowledgeIndexPublicationStore(
    IFreeSql fsql,
    AiKnowledgeVectorOutboxWriter outboxWriter,
    IOptions<AiRagOptions> ragOptions) : IAiKnowledgeIndexPublicationStore
{
    public async Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        AiVectorTargetSnapshot target, string runId, DateTime completedAtUtc, string? enhanceNote = null,
        string? metaFieldsJson = null, string? mediaMetaJson = null, string? indexDigest = null,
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
        AiKnowledgeExtractionDiagnostics? diagnostics = null, CancellationToken ct = default)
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
}
