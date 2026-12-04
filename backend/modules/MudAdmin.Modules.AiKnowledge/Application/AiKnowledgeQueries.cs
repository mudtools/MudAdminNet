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

/// <summary>F-22 分段查看：按文档分页/关键词列出分段（排障场景，响应不含向量本体）。</summary>
public sealed record GetAiKnowledgeDocumentChunksQuery(long KnowledgeId, long DocumentId, PageQuery Page,
    string? Keyword) : IQuery<PageResult<AiKnowledgeChunkVo>>;
public sealed record GetAiKnowledgeReferencesQuery(long KnowledgeId) : IQuery<IReadOnlyList<AiAgentVersionReference>>;
public sealed record GetPendingAiKnowledgeDocumentIdsQuery(int BatchSize) : IQuery<IReadOnlyList<long>>;
public sealed record GetAiKnowledgeEmbeddingModelsQuery : IQuery<IReadOnlyList<AiKnowledgeEmbeddingModelOption>>;
public sealed record GetAiKnowledgeGrantsQuery(long KnowledgeId) : IQuery<ResourceGrantConfigVo>;
public sealed record GetAiKnowledgeCatalogQuery(string? Keyword) : IQuery<IReadOnlyList<AiKnowledgeCatalogItemVo>>;
public sealed record GetAiKnowledgeCatalogDetailQuery(long Id) : IQuery<AiKnowledgeCatalogDetailVo?>;
public sealed record GetAiKnowledgeCatalogDocumentsQuery(long KnowledgeId)
    : IQuery<IReadOnlyList<AiKnowledgeCatalogDocumentVo>>;
