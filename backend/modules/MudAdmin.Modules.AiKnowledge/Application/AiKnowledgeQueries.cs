using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application;

public sealed record GetAiKnowledgePageQuery(PageQuery Page, string? Name, string? Status, string? Keyword)
    : IQuery<PageResult<AiKnowledgeVo>>;
public sealed record GetAiKnowledgeQuery(long Id) : IQuery<AiKnowledgeVo?>;
public sealed record GetAiKnowledgeDocumentsQuery(long KnowledgeId) : IQuery<IReadOnlyList<AiKnowledgeDocumentVo>>;

/// <summary>
/// 分段查看：按文档分页/关键词列出分段，<paramref name="ChunkId"/> 非空时精确定位单条
/// （引用回跳场景：只取该分段，不返回整篇）。排障场景，响应不含向量本体。
/// </summary>
public sealed record GetAiKnowledgeDocumentChunksQuery(long KnowledgeId, long DocumentId, PageQuery Page,
    string? Keyword, long? ChunkId = null) : IQuery<PageResult<AiKnowledgeChunkVo>>;
public sealed record GetAiKnowledgeReferencesQuery(long KnowledgeId) : IQuery<IReadOnlyList<AiAgentVersionReference>>;
public sealed record GetPendingAiKnowledgeDocumentIdsQuery(int BatchSize) : IQuery<IReadOnlyList<long>>;
public sealed record GetAiKnowledgeEmbeddingModelsQuery : IQuery<IReadOnlyList<AiKnowledgeEmbeddingModelOption>>;
public sealed record GetAiKnowledgeGrantsQuery(long KnowledgeId) : IQuery<ResourceGrantConfigVo>;
public sealed record GetAiKnowledgeCatalogQuery(PageQuery Page, string? Keyword)
    : IQuery<PageResult<AiKnowledgeCatalogItemVo>>;
public sealed record GetAiKnowledgeCatalogDetailQuery(long Id) : IQuery<AiKnowledgeCatalogDetailVo?>;
public sealed record GetAiKnowledgeCatalogDocumentsQuery(long KnowledgeId, PageQuery Page)
    : IQuery<PageResult<AiKnowledgeCatalogDocumentVo>>;
