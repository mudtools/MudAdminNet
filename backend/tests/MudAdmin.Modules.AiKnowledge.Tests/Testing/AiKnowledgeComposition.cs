using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Testing;

/// <summary>测试用真实阶段组合器：按生产依赖图拼装知识库索引/检索链路，不保留旧上帝类构造。</summary>
internal static class AiKnowledgeComposition
{
    public static AiKnowledgeIndexer CreateIndexer(
        IAiKnowledgeRepository repository,
        IStoredFileReader fileReader,
        IDocumentTextExtractor textExtractor,
        IEmbeddingClient embeddingClient,
        IAiModelCatalog modelCatalog,
        IMediator mediator,
        IIdGenerator idGenerator,
        KnowledgeChunker chunker,
        IOptions<AiRagOptions> ragOptions,
        IOptions<AiVectorStoreOptions> vectorOptions,
        IEmbeddingCache? embeddingCache = null,
        IAiKnowledgeChunkEnhancer? chunkEnhancer = null,
        IAiMetadataExtractor? metadataExtractor = null,
        IMessageService? messages = null,
        IAiKnowledgeVisionTranscriber? visionTranscriber = null,
        IDocumentPageRenderer? pageRenderer = null)
    {
        var leaseCoordinator = new IndexLeaseCoordinator(repository, mediator,
            NullLogger<IndexLeaseCoordinator>.Instance);
        var progressReporter = new IndexProgressReporter(repository,
            messages is null ? [] : [messages], ragOptions, NullLogger<IndexProgressReporter>.Instance);
        var documentPreparer = new IndexDocumentPreparer(repository, fileReader, textExtractor,
            visionTranscriber is null ? [] : [visionTranscriber],
            pageRenderer is null ? [] : [pageRenderer], ragOptions, NullLogger<IndexDocumentPreparer>.Instance);
        var chunkBuilder = new IndexChunkBuilder(chunker, ragOptions, vectorOptions,
            NullLogger<IndexChunkBuilder>.Instance);
        var enrichmentPipeline = new IndexEnrichmentPipeline(
            chunkEnhancer is null ? [] : [chunkEnhancer],
            metadataExtractor is null ? [] : [metadataExtractor], NullLogger<IndexEnrichmentPipeline>.Instance);
        var embeddingService = new IndexEmbeddingService(embeddingClient, modelCatalog,
            embeddingCache is null ? [] : [embeddingCache], ragOptions, NullLogger<IndexEmbeddingService>.Instance);
        var vectorPublisher = new IndexVectorPublisher(leaseCoordinator, idGenerator, vectorOptions,
            NullLogger<IndexVectorPublisher>.Instance);
        var pipeline = new AiKnowledgeIndexingPipeline(leaseCoordinator, documentPreparer, chunkBuilder,
            enrichmentPipeline, embeddingService, vectorPublisher, progressReporter,
            NullLogger<AiKnowledgeIndexingPipeline>.Instance);
        return new AiKnowledgeIndexer(pipeline);
    }

    public static AiKnowledgeRetrievalPipeline CreateRetrievalPipeline(
        IAiKnowledgeRepository repository,
        IAiKnowledgeCatalog knowledgeCatalog,
        IAiModelCatalog modelCatalog,
        IEmbeddingClient embeddingClient,
        IRerankClient rerankClient,
        IAiVectorStoreResolver vectorStoreResolver,
        IAiKnowledgeAccessGuard accessGuard,
        IOptions<AiRagOptions> ragOptions,
        IAiKnowledgeQueryExpander? queryExpander = null,
        IEmbeddingCache? embeddingCache = null)
    {
        var targetPreparer = new RetrievalTargetPreparer(repository, knowledgeCatalog, accessGuard, ragOptions,
            NullLogger<RetrievalTargetPreparer>.Instance);
        var queryEmbeddingService = new QueryEmbeddingService(repository, modelCatalog, embeddingClient,
            queryExpander is null ? [] : [queryExpander],
            embeddingCache is null ? [] : [embeddingCache], NullLogger<QueryEmbeddingService>.Instance);
        var recallService = new AiKnowledgeRecallService(repository, vectorStoreResolver, ragOptions,
            NullLogger<AiKnowledgeRecallService>.Instance);
        var recallOrchestrator = new AiKnowledgeRecallOrchestrator(recallService, ragOptions);
        var postRetrievalPipeline = new AiKnowledgePostRetrievalPipeline(repository, rerankClient, ragOptions,
            NullLogger<AiKnowledgePostRetrievalPipeline>.Instance);
        var citationAssembler = new RetrievalCitationAssembler(repository, ragOptions);
        return new AiKnowledgeRetrievalPipeline(targetPreparer, queryEmbeddingService, recallOrchestrator,
            postRetrievalPipeline, citationAssembler);
    }

    public static AiKnowledgeRetriever CreateRetriever(
        IAiKnowledgeRepository repository,
        IAiKnowledgeCatalog knowledgeCatalog,
        IAiModelCatalog modelCatalog,
        IEmbeddingClient embeddingClient,
        IRerankClient rerankClient,
        IAiVectorStoreResolver vectorStoreResolver,
        IAiKnowledgeAccessGuard accessGuard,
        IOptions<AiRagOptions> ragOptions,
        IAiKnowledgeQueryExpander? queryExpander = null,
        IEmbeddingCache? embeddingCache = null)
        => new(CreateRetrievalPipeline(repository, knowledgeCatalog, modelCatalog, embeddingClient, rerankClient,
            vectorStoreResolver, accessGuard, ragOptions, queryExpander, embeddingCache));

    public static AiKnowledgePreviewer CreatePreviewer(
        IAiKnowledgeRepository repository,
        IAiKnowledgeCatalog knowledgeCatalog,
        IAiModelCatalog modelCatalog,
        IEmbeddingClient embeddingClient,
        IRerankClient rerankClient,
        IAiVectorStoreResolver vectorStoreResolver,
        IAiKnowledgeAccessGuard accessGuard,
        IOptions<AiRagOptions> ragOptions,
        ICurrentUser currentUser,
        IAiKnowledgeQueryExpander? queryExpander = null,
        IEmbeddingCache? embeddingCache = null)
        => new(CreateRetrievalPipeline(repository, knowledgeCatalog, modelCatalog, embeddingClient, rerankClient,
                vectorStoreResolver, accessGuard, ragOptions, queryExpander, embeddingCache),
            new AiKnowledgePreviewMapper(repository), currentUser);
}
