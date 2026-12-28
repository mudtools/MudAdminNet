namespace MudAdmin.Modules.AiKnowledge.Dtos;

public sealed record AiKnowledgeCatalogAgentVo(long AgentId, string AgentKey, string AgentName);

public sealed record AiKnowledgeCatalogItemVo(long Id, string Code, string Name, string? Description,
    int DocumentCount, int ReadyDocumentCount, bool CanRead, DateTime? UpdateTime,
    IReadOnlyList<AiKnowledgeCatalogAgentVo> Agents);

/// <summary>业务端知识库详情；不返回所有者、模型、引用与授权明细。</summary>
public sealed record AiKnowledgeCatalogDetailVo(long Id, string Code, string Name, string? Description,
    int DocumentCount, int ReadyDocumentCount, int FailedDocumentCount, int SyncingDocumentCount, bool CanRead,
    DateTime? UpdateTime, IReadOnlyList<AiKnowledgeCatalogAgentVo> Agents);

/// <summary>业务端知识文档目录项；不返回 OSS、索引租约与错误明细等内部字段。</summary>
public sealed record AiKnowledgeCatalogDocumentVo(long Id, string Code, long KnowledgeId, string FileName,
    string? ContentType, long FileSize, string Status, string VectorSyncStatus, int ChunkCount, DateTime? IndexedAt,
    DateTime? CreateTime, bool CanDownloadOriginal);
