using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Dtos;

public sealed record AiKnowledgeEmbeddingModelOption(
    string ModelKey,
    string DisplayName,
    int? Dimension,
    bool Enabled);

public sealed class AiKnowledgeVo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";
    public string EmbeddingModelName { get; set; } = "";
    public int EmbeddingDimension { get; set; }
    public string Status { get; set; } = AiKnowledgeStatus.Enabled;
    public long OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public string DeptName { get; set; } = "";
    public int DocumentCount { get; set; }
    public int ReadyDocumentCount { get; set; }
    public int FailedDocumentCount { get; set; }
    public int SyncingDocumentCount { get; set; }
    public int DraftReferenceCount { get; set; }
    public int PublishedReferenceCount { get; set; }
    public int ArchivedReferenceCount { get; set; }
    public IReadOnlyList<AiAgentVersionReference> DraftReferences { get; set; } = [];
    public IReadOnlyList<AiAgentVersionReference> PublishedReferences { get; set; } = [];
    public IReadOnlyList<AiAgentVersionReference> ArchivedReferences { get; set; } = [];
    public bool CanQuery { get; set; }
    public bool CanRead { get; set; }
    public bool CanEditDocuments { get; set; }
    public bool CanManage { get; set; }
    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

/// <summary>列表行级能力；由后端批量裁决，前端只负责展示。</summary>
public sealed record AiKnowledgeCapabilities(bool CanQuery, bool CanRead, bool CanEditDocuments, bool CanManage);

/// <summary>召回测试入参；与运行时检索共用同一管线与 ReadBit 可见性过滤。</summary>
public sealed record AiKnowledgePreviewBo
{
    public IReadOnlyList<long> KnowledgeIds { get; init; } = [];
    public string Query { get; init; } = string.Empty;
    public int TopK { get; init; } = 5;
    public double Threshold { get; init; } = 0.2;
    public string? RerankModelKey { get; init; }
}

public sealed record AiKnowledgePreviewItem(long KnowledgeId, string KnowledgeName, long DocumentId,
    string FileName, long ChunkId, int ChunkNo, string Snippet, double Score,
    int StartPosition = 0, int EndPosition = 0, string? Heading = null, int? Page = null);

public sealed record AiKnowledgePreviewVo(IReadOnlyList<AiKnowledgePreviewItem> Items, long ElapsedMilliseconds);

public sealed record AiKnowledgeLimitsVo(int MaxDocumentBytes, IReadOnlyList<string> AllowedExtensions);

/// <summary>业务端只读知识库目录项；不暴露模型、所有者与授权明细。</summary>
public sealed record AiKnowledgeCatalogItemVo(long Id, string Name, string? Description, int DocumentCount,
    int ReadyDocumentCount, bool CanRead, DateTime? UpdateTime);

/// <summary>业务端知识库详情；不返回所有者、模型、引用与授权明细。</summary>
public sealed record AiKnowledgeCatalogDetailVo(long Id, string Name, string? Description, int DocumentCount,
    int ReadyDocumentCount, int FailedDocumentCount, int SyncingDocumentCount, bool CanRead, DateTime? UpdateTime);

/// <summary>业务端知识文档目录项；不返回 OSS、索引租约与错误明细等内部字段。</summary>
public sealed record AiKnowledgeCatalogDocumentVo(long Id, long KnowledgeId, string FileName, string? ContentType,
    long FileSize, string Status, string VectorSyncStatus, int ChunkCount, DateTime? IndexedAt,
    DateTime? CreateTime);

public sealed class AiKnowledgeBo
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";
}

public sealed class AiKnowledgeUpdateBo
{
    public long Id { get; set; }
    public int Version { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";
}

public sealed class AiKnowledgeStatusBo
{
    public int Version { get; set; }
    public bool Enabled { get; set; }
}

public sealed class AiKnowledgeDocumentVo
{
    public long Id { get; set; }
    public long KnowledgeId { get; set; }
    public long OssId { get; set; }
    public string FileName { get; set; } = "";
    public string? ContentType { get; set; }
    public long FileSize { get; set; }
    public long OwnerId { get; set; }
    public string Status { get; set; } = AiKnowledgeDocumentStatus.Pending;
    public string VectorSyncStatus { get; set; } = AiKnowledgeVectorSyncStatus.Pending;
    public string? VectorSyncError { get; set; }
    public int IndexGeneration { get; set; }
    public int Attempts { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public string? LastError { get; set; }
    public int ChunkCount { get; set; }
    public DateTime? IndexedAt { get; set; }
    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}
