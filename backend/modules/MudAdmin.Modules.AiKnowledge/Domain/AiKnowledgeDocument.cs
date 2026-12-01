using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledgeDocument : AuditableEntity
{
    public const int MaxFileNameLength = 255;
    public const int MaxContentTypeLength = 150;
    public const int MaxErrorLength = 2_000;

    public long Id { get; set; }
    public long KnowledgeId { get; set; }
    public long SourceDocumentId { get; set; }
    public long OssId { get; set; }
    public string FileName { get; set; } = "";
    public string? ContentType { get; set; }
    public long FileSize { get; set; }
    public long OwnerId { get; set; }
    public string Status { get; set; } = AiKnowledgeDocumentStatus.Pending;
    public int IndexGeneration { get; set; } = 1;
    public int Attempts { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public string? LastError { get; set; }
    public int ChunkCount { get; set; }
    public DateTime? IndexedAt { get; set; }
    public string VectorSyncStatus { get; set; } = AiKnowledgeVectorSyncStatus.Pending;
    public string? VectorSyncError { get; set; }
    public long? PublishedTargetId { get; set; }
    public int? Version { get; set; } = 1;

    public static AiKnowledgeDocument Create(long knowledgeId, long ossId, string fileName,
        string? contentType, long fileSize, long ownerId, long? sourceDocumentId = null)
    {
        if (knowledgeId <= 0 || ossId <= 0 || sourceDocumentId is <= 0)
        {
            throw new DomainException("知识库、文件或源文档标识无效");
        }
        var documentSourceId = sourceDocumentId ?? 0;
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > MaxFileNameLength)
        {
            throw new DomainException("文件名不能为空且不能超过 255 个字符");
        }
        if (fileSize < 0)
        {
            throw new DomainException("文件大小不能为负数");
        }
        return new AiKnowledgeDocument
        {
            KnowledgeId = knowledgeId,
            SourceDocumentId = documentSourceId,
            OssId = ossId,
            FileName = fileName,
            ContentType = contentType is { Length: > MaxContentTypeLength }
                ? throw new DomainException("文件类型标识过长") : contentType,
            FileSize = fileSize,
            OwnerId = ownerId,
            Status = AiKnowledgeDocumentStatus.Pending,
            IndexGeneration = 1,
            Attempts = 0,
            ChunkCount = 0,
            Version = 1
        };
    }

    public void Claim(int attempts, DateTime leaseUntilUtc)
    {
        if (Status is not (AiKnowledgeDocumentStatus.Pending or AiKnowledgeDocumentStatus.Failed))
        {
            throw new DomainException("只有待索引或索引失败的文档可以重新索引");
        }
        Status = AiKnowledgeDocumentStatus.Processing;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending;
        Attempts = attempts;
        LeaseUntil = leaseUntilUtc;
        LastError = null;
    }

    public void Reclaim(DateTime nowUtc, DateTime leaseUntilUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || LeaseUntil is null || LeaseUntil > nowUtc)
        {
            throw new DomainException("文档租约尚未失效，不能重新抢占");
        }
        LeaseUntil = leaseUntilUtc;
        LastError = null;
    }

    public void Complete(int generation, long publishedTargetId, int chunkCount, DateTime indexedAtUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || generation != IndexGeneration
            || publishedTargetId <= 0)
        {
            throw new DomainException("文档索引代次已变化，不能完成旧任务");
        }
        Status = AiKnowledgeDocumentStatus.Ready;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        VectorSyncError = null;
        PublishedTargetId = publishedTargetId;
        ChunkCount = chunkCount;
        IndexedAt = indexedAtUtc;
        LeaseUntil = null;
        LastError = null;
    }

    public void PrepareExternalIndex(long targetId, int chunkCount, DateTime indexedAtUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || targetId <= 0)
        {
            throw new DomainException("文档正在索引或代次已变化");
        }
        Status = AiKnowledgeDocumentStatus.Ready;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Syncing;
        VectorSyncError = null;
        ChunkCount = chunkCount;
        IndexedAt = indexedAtUtc;
        LeaseUntil = null;
        LastError = null;
    }

    public void PublishExternalIndex(long targetId, DateTime publishedAtUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Ready || targetId <= 0)
        {
            throw new DomainException("文档尚未完成本地索引，不能发布向量代次");
        }
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        VectorSyncError = null;
        PublishedTargetId = targetId;
        IndexedAt = publishedAtUtc;
    }

    public void MarkVectorSyncFailed(string errorMessage)
    {
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed;
        VectorSyncError = errorMessage.Length > MaxErrorLength
            ? errorMessage[..MaxErrorLength]
            : errorMessage;
    }

    public void Fail(int generation, string errorMessage)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || generation != IndexGeneration)
        {
            throw new DomainException("文档索引代次已变化，不能写入旧任务结果");
        }
        Status = AiKnowledgeDocumentStatus.Failed;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed;
        LastError = errorMessage.Length > MaxErrorLength ? errorMessage[..MaxErrorLength] : errorMessage;
        VectorSyncError = LastError;
        LeaseUntil = null;
    }

    public void Reprocess(DateTime nowUtc)
    {
        if (Status == AiKnowledgeDocumentStatus.Processing && LeaseUntil > nowUtc)
        {
            throw new DomainException("文档正在索引中，不能重复提交");
        }
        Status = AiKnowledgeDocumentStatus.Pending;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending;
        VectorSyncError = null;
        IndexGeneration++;
        Attempts = 0;
        LeaseUntil = null;
        LastError = null;
        ChunkCount = 0;
        IndexedAt = null;
    }
}
