using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledgeDocument : LogicalDeleteEntity
{
    public const int MaxFileNameLength = 255;
    public const int MaxContentTypeLength = 150;
    public const int MaxErrorLength = 2_000;

    /// <summary>增强/抽取注记列宽（不可读页、乱码页、关键词增强失败等）。</summary>
    public const int MaxEnhanceNoteLength = 512;

    /// <summary>文档元数据 JSON 列宽；与 <c>ai_knowledge_document.meta_fields_json</c> 对齐。</summary>
    public const int MaxMetaFieldsLength = 8_000;

    public long Id { get; set; }
    public long KnowledgeId { get; set; }

    /// <summary>
    /// 来源文档主键（文档中心导入）；<c>null</c> 表示"知识库内直传文档"。
    /// </summary>
    /// <remarks>
    /// 直传文档必须存 <c>NULL</c> 而不能沿用 0 哨兵：唯一索引
    /// <c>uk_ai_knowledge_document_source(source_document_id, knowledge_id)</c> 会把同一知识库下
    /// 多条 <c>source_document_id = 0</c> 的记录判成重复，导致"一个知识库只能上传一篇文档"。
    /// 在 NULL 语义下（PostgreSQL / MySQL / SQLite）多条直传文档互不冲突。
    /// </remarks>
    public long? SourceDocumentId { get; set; }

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

    /// <summary>抽取/增强注记（成功也可能有）；重新处理时清空。</summary>
    public string? EnhanceNote { get; set; }

    /// <summary>
    /// 文档级元数据（JSON 对象，键为库级 schema 声明的字段）；<c>null</c> 表示未抽取。
    /// <para>只用于检索前过滤，不进入分段正文与向量。</para>
    /// </summary>
    public string? MetaFieldsJson { get; set; }

    /// <summary>
    /// 上一次成功索引的 digest（文件内容 + 分块/增强配置）；命中时可复用上一代分段，跳过解析与 LLM 增强。
    /// </summary>
    public string? IndexDigest { get; set; }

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
            // 直传文档（未传 sourceDocumentId）落库为 NULL，见 SourceDocumentId 注释。
            SourceDocumentId = sourceDocumentId,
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

    public void Complete(int generation, long publishedTargetId, int chunkCount, DateTime indexedAtUtc,
        string? enhanceNote = null, string? metaFieldsJson = null, string? indexDigest = null)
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
        EnhanceNote = NormalizeNote(enhanceNote);
        MetaFieldsJson = NormalizeMetaFields(metaFieldsJson);
        IndexDigest = NormalizeDigest(indexDigest);
    }

    public void PrepareExternalIndex(long targetId, int chunkCount, DateTime indexedAtUtc,
        string? enhanceNote = null, string? metaFieldsJson = null, string? indexDigest = null)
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
        EnhanceNote = NormalizeNote(enhanceNote);
        MetaFieldsJson = NormalizeMetaFields(metaFieldsJson);
        IndexDigest = NormalizeDigest(indexDigest);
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

    /// <summary>重处理：递增代次并清空结果字段，但保留 digest/元数据以便命中复用。</summary>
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
        EnhanceNote = null;
        ChunkCount = 0;
        IndexedAt = null;
    }

    private static string? NormalizeMetaFields(string? metaFieldsJson)
        => AiKnowledgeMetadataSchema.NormalizeMetaFields(metaFieldsJson);

    private static string? NormalizeDigest(string? digest)
        => string.IsNullOrWhiteSpace(digest) ? null : digest.Trim();

    private static string? NormalizeNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return null;
        }
        var trimmed = note.Trim();
        return trimmed.Length <= MaxEnhanceNoteLength ? trimmed : trimmed[..MaxEnhanceNoteLength];
    }
}
