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
    public int DocumentCount { get; set; }
    public int ReadyDocumentCount { get; set; }
    public bool IsReferenced { get; set; }
    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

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
