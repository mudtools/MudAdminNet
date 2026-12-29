using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Indexing;

/// <summary>
/// 索引发布写入与人工校对代次切换：目标/分段落库、内置向量同事务替换、外部向量预写发件箱。
/// 由发布存储与校对发布链路共用，避免目标行写入逻辑出现第二份实现。
/// </summary>
public sealed class AiKnowledgeIndexPublicationWriter(
    IFreeSql fsql,
    IAiKnowledgeOcrSnapshotStore snapshotStore,
    IAiKnowledgeOcrPublishTaskStore publishTaskStore)
{
    /// <summary>插入向量目标行；目标主键即向量集合标识。</summary>
    public async Task InsertTargetAsync(AiVectorTargetSnapshot target, CancellationToken ct)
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
    public async Task InsertChunksAsync(IReadOnlyList<AiKnowledgeChunk> chunks,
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

    /// <summary>内置向量校对发布：同事务替换分段并推进文档到新目标代次。</summary>
    public async Task ReplaceProofreadChunksAsync(AiKnowledgeProofreadPublishContext context,
        IReadOnlyList<AiKnowledgeChunk> chunks, AiVectorTargetSnapshot target, string runId,
        DateTime completedAtUtc, string indexDigest, string? degradedReasons = null,
        CancellationToken ct = default)
    {
        var (document, task) = await ValidateProofreadContextAsync(context, indexDigest, ct);
        ValidateProofreadTarget(target, document, context);
        await InsertTargetAsync(target, ct);
        await InsertChunksAsync(chunks, target, ct);
        var chunkCount = chunks.Count(chunk => chunk.IsVisible);
        var isActive = string.Equals(task.Mode, AiKnowledgeOcrPublishMode.Correction, StringComparison.Ordinal);
        document.CompleteProofreadSync(isActive, isActive ? task.PayloadHash : null,
            isActive ? AiKnowledgeProofreadStatus.Active : AiKnowledgeProofreadStatus.None,
            indexDigest, target.TargetId, target.Generation, chunkCount, completedAtUtc);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.PublishedTargetId, document.PublishedTargetId)
            .Set(a => a.IndexGeneration, document.IndexGeneration)
            .Set(a => a.ChunkCount, document.ChunkCount)
            .Set(a => a.IndexDigest, document.IndexDigest)
            .Set(a => a.ProofreadAppliedHash, document.ProofreadAppliedHash)
            .Set(a => a.ProofreadStatus, document.ProofreadStatus)
            .Set(a => a.ProofreadSyncStatus, document.ProofreadSyncStatus)
            .Set(a => a.ProofreadSyncError, document.ProofreadSyncError)
            .Set(a => a.IndexStage, AiKnowledgeIndexProgress.StageCompleted)
            .Set(a => a.IndexProgress, 100)
            .Set(a => a.IndexedAt, document.IndexedAt)
            .Set(a => a.DegradedReasons, degradedReasons ?? document.DegradedReasons)
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, completedAtUtc)
            .Where(a => a.Id == document.Id && a.Version == document.Version
                        && a.Status == AiKnowledgeDocumentStatus.Ready
                        && a.LeaseUntil == null)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("文档版本或索引状态已变化，请重新发布校对");
        }
        await fsql.Delete<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == document.Id && a.VectorTargetId != target.TargetId)
            .ExecuteAffrowsAsync(ct);
        task.Succeed();
        await publishTaskStore.SaveTaskAsync(task, task.Version, ct);
    }

    /// <summary>外部向量校对预写：插入分段与发件箱行，等待向量同步任务切换目标。</summary>
    public async Task<long> PrepareExternalProofreadAsync(AiKnowledgeProofreadPublishContext context,
        IReadOnlyList<AiKnowledgeChunk> chunks, AiVectorTargetSnapshot target, DateTime preparedAtUtc,
        string indexDigest, string? degradedReasons = null, CancellationToken ct = default)
    {
        var (document, task) = await ValidateProofreadContextAsync(context, indexDigest, ct);
        ValidateProofreadTarget(target, document, context);
        // 先推进领域态再落库，避免同步中重放先插目标/分段才被拒绝。
        var expectedProofreadSyncStatus = document.ProofreadSyncStatus;
        document.MarkProofreadSyncing(preparedAtUtc);
        await InsertTargetAsync(target, ct);
        await InsertChunksAsync(chunks, target, ct);
        await fsql.Insert(new AiKnowledgeVectorOutbox
        {
            Id = target.TargetId,
            TargetId = target.TargetId,
            KnowledgeId = target.KnowledgeId,
            DocumentId = target.DocumentId,
            IndexGeneration = target.Generation,
            Attempts = target.Attempts,
            PublishMode = AiKnowledgeVectorPublishMode.Proofread,
            ProofreadTaskId = context.TaskId
        }).ExecuteAffrowsAsync(ct);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.ProofreadSyncStatus, document.ProofreadSyncStatus)
            .Set(a => a.ProofreadSyncError, document.ProofreadSyncError)
            .Set(a => a.DegradedReasons, degradedReasons ?? document.DegradedReasons)
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, preparedAtUtc)
            .Where(a => a.Id == document.Id && a.Version == document.Version
                        && a.Status == AiKnowledgeDocumentStatus.Ready
                        && a.ProofreadSyncStatus == expectedProofreadSyncStatus)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("文档版本或校对同步状态已变化，请重新发布校对");
        }
        task.MarkVectorSyncing();
        await publishTaskStore.SaveTaskAsync(task, task.Version, ct);
        return target.TargetId;
    }

    private async Task<(AiKnowledgeDocument Document, AiKnowledgeOcrPublishTask Task)> ValidateProofreadContextAsync(
        AiKnowledgeProofreadPublishContext context, string indexDigest, CancellationToken ct)
    {
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == context.DocumentId).FirstAsync(ct)
            ?? throw new ConcurrencyConflictException("知识文档不存在");
        if (document.KnowledgeId != context.KnowledgeId || document.Status != AiKnowledgeDocumentStatus.Ready)
        {
            throw new ConcurrencyConflictException("文档正在重新索引，请完成后再发布");
        }
        if (context.ExpectedBaseTargetId is not null && document.PublishedTargetId != context.ExpectedBaseTargetId)
        {
            throw new ConcurrencyConflictException("校对发布基准目标已变化，请重新发布校对");
        }
        if (string.IsNullOrWhiteSpace(indexDigest))
        {
            throw new ConcurrencyConflictException("校对发布缺少索引摘要");
        }
        var snapshot = await snapshotStore.GetSnapshotAsync(document.Id, ct);
        if (snapshot is null || snapshot.DocumentId != document.Id
            || snapshot.SourceOssId != document.OssId
            || !string.Equals(snapshot.SourceSha256, context.SourceSha256, StringComparison.Ordinal))
        {
            throw new ConcurrencyConflictException("源文件已变化，请重新索引后再发布校对");
        }
        var task = await publishTaskStore.GetLatestActiveTaskAsync(document.Id, ct);
        if (task is null || task.Id != context.TaskId
            || !string.Equals(task.LastRunId, context.TaskRunId, StringComparison.Ordinal)
            || !string.Equals(task.SourceSha256, context.SourceSha256, StringComparison.Ordinal)
            || task.Status is not (AiKnowledgeOcrPublishTaskStatus.Processing
                or AiKnowledgeOcrPublishTaskStatus.VectorSyncing))
        {
            throw new ConcurrencyConflictException("校对任务已被更新的重跑或校对任务取代");
        }
        return (document, task);
    }

    private static void ValidateProofreadTarget(AiVectorTargetSnapshot target, AiKnowledgeDocument document,
        AiKnowledgeProofreadPublishContext context)
    {
        if (target.TargetId <= 0 || target.DocumentId != document.Id || target.KnowledgeId != document.KnowledgeId
            || target.Generation != context.TargetGeneration || target.Attempts != document.Attempts
            || target.Dimension <= 0 || string.IsNullOrWhiteSpace(target.Provider)
            || string.IsNullOrWhiteSpace(target.Collection))
        {
            throw new DomainException("校对向量目标快照与知识文档不一致");
        }
    }
}
