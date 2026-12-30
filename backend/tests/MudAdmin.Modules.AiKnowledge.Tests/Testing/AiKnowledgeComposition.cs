using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Testing;

/// <summary>测试用真实阶段组合器：按生产依赖图拼装知识库索引/检索链路。</summary>
internal static class AiKnowledgeComposition
{
    public static AiKnowledgeIndexer CreateIndexer(
        IAiKnowledgeStore store,
        IAiKnowledgeDocumentStore documentStore,
        IAiKnowledgeIndexLeaseStore leaseStore,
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
        IDocumentPageRenderer? pageRenderer = null,
        IKnowledgeFileWriter? fileWriter = null,
        IMediaRefExtractor? mediaRefExtractor = null,
        IExternalDocumentParser? externalParser = null,
        IAiKnowledgeOcrSnapshotStore? snapshotStore = null,
        IAiKnowledgeOcrCorrectionStore? correctionStore = null)
    {
        var pipelineStore = Substitute.For<IAiKnowledgeChunkPipelineStore>();
        var leaseCoordinator = new IndexLeaseCoordinator(documentStore, store, pipelineStore, mediator,
            NullLogger<IndexLeaseCoordinator>.Instance);
        var progressReporter = new IndexProgressReporter(leaseStore,
            messages is null ? [] : [messages], ragOptions, NullLogger<IndexProgressReporter>.Instance);
        var attachmentProcessor = new IndexAttachmentProcessor(
            fileWriter ?? Substitute.For<IKnowledgeFileWriter>(), textExtractor,
            mediaRefExtractor ?? new NullMediaRefExtractor(),
            NullLogger<IndexAttachmentProcessor>.Instance);
        var visionStage = new AiVisionTranscriptionStage(
            visionTranscriber is null ? [] : [visionTranscriber],
            pageRenderer is null ? [] : [pageRenderer],
            NullLogger<AiVisionTranscriptionStage>.Instance);
        var ocrSnapshotStore = snapshotStore ?? Substitute.For<IAiKnowledgeOcrSnapshotStore>();
        var documentPreparer = new IndexDocumentPreparer(documentStore, fileReader, textExtractor,
            new AiKnowledgeExtractionPostProcessor(visionStage, attachmentProcessor), ragOptions,
            NullLogger<IndexDocumentPreparer>.Instance,
            externalParser ?? new NullExternalDocumentParser(),
            new AiKnowledgeOcrProofreadSource(
                ocrSnapshotStore,
                correctionStore ?? Substitute.For<IAiKnowledgeOcrCorrectionStore>()));
        var chunkBuilder = new IndexChunkBuilder(chunker, ragOptions, vectorOptions,
            new EmbeddingTokenCounter(), NullLogger<IndexChunkBuilder>.Instance);
        var enrichmentPipeline = new IndexEnrichmentPipeline(
            chunkEnhancer is null ? [] : [chunkEnhancer],
            metadataExtractor is null ? [] : [metadataExtractor], NullLogger<IndexEnrichmentPipeline>.Instance);
        var embeddingService = new IndexEmbeddingService(embeddingClient, modelCatalog,
            embeddingCache is null ? [] : [embeddingCache], new EmbeddingTokenCounter(), ragOptions,
            NullLogger<IndexEmbeddingService>.Instance);
        var vectorComputationService = new IndexVectorComputationService(embeddingService, ragOptions);
        var vectorPublisher = new IndexVectorPublisher(leaseCoordinator, idGenerator, vectorOptions,
            NullLogger<IndexVectorPublisher>.Instance);
        var compileQueueStore = Substitute.For<IAiKnowledgeCompileQueueStore>();
        compileQueueStore.RequestAsync(Arg.Any<CompileEnqueueIntent>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeCompileEnqueueOutcome(1, 0));
        var compileStage = new IndexCompileStage(store, documentStore, compileQueueStore,
            new AiKnowledgeCompileWakeup(), ragOptions, NullLogger<IndexCompileStage>.Instance);
        var pipeline = new AiKnowledgeIndexingPipeline(leaseCoordinator, documentPreparer, chunkBuilder,
            enrichmentPipeline, vectorComputationService, vectorPublisher, progressReporter,
            NullLogger<AiKnowledgeIndexingPipeline>.Instance);
        return new AiKnowledgeIndexer(pipeline, compileStage);
    }

    public static AiKnowledgeRetrievalPipeline CreateRetrievalPipeline(
        IAiKnowledgeRetrievalReadStore readStore,
        IAiKnowledgeKeywordSearch keywordSearch,
        IAiKnowledgeCatalog knowledgeCatalog,
        IAiModelCatalog modelCatalog,
        IEmbeddingClient embeddingClient,
        IRerankClient rerankClient,
        IAiVectorStoreResolver vectorStoreResolver,
        IAiKnowledgeAccessGuard accessGuard,
        IOptions<AiRagOptions> ragOptions,
        IAiKnowledgeQueryExpander? queryExpander = null,
        IEmbeddingCache? embeddingCache = null,
        IDecisionHead? decisionHead = null)
    {
        var targetPreparer = new RetrievalTargetPreparer(readStore, knowledgeCatalog, accessGuard, ragOptions,
            NullLogger<RetrievalTargetPreparer>.Instance);
        var queryEmbeddingService = new QueryEmbeddingService(readStore, modelCatalog, embeddingClient,
            queryExpander is null ? [] : [queryExpander],
            embeddingCache is null ? [] : [embeddingCache], NullLogger<QueryEmbeddingService>.Instance);
        var recallService = new AiKnowledgeRecallService(keywordSearch, vectorStoreResolver, ragOptions,
            new AiKeywordScorer(ragOptions), new AiKeywordQueryNormalizer(ragOptions),
            NullLogger<AiKnowledgeRecallService>.Instance);
        var recallOrchestrator = new AiKnowledgeRecallOrchestrator(recallService, ragOptions);
        var postRetrievalPipeline = new AiKnowledgePostRetrievalPipeline(readStore, rerankClient, ragOptions,
            NullLogger<AiKnowledgePostRetrievalPipeline>.Instance);
        var knnRefiner = new AiKnowledgeKnnRefiner(readStore);
        var citationAssembler = new RetrievalCitationAssembler(readStore, ragOptions);
        return new AiKnowledgeRetrievalPipeline(targetPreparer, queryEmbeddingService, recallOrchestrator,
            postRetrievalPipeline, knnRefiner, citationAssembler,
            decisionHead ?? new PassThroughDecisionHead());
    }

    /// <summary>未显式装配判定头时按「全部保留」透传（与历史无判定头行为一致）。</summary>
    private sealed class PassThroughDecisionHead : IDecisionHead
    {
        public Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new AiDecisionJudgeOutcome(false, null,
                request.Candidates.Select(static candidate => candidate.ChunkId).ToArray(), []));
    }

    public static AiKnowledgeRetriever CreateRetriever(
        IAiKnowledgeRetrievalReadStore readStore,
        IAiKnowledgeKeywordSearch keywordSearch,
        IAiKnowledgeCatalog knowledgeCatalog,
        IAiModelCatalog modelCatalog,
        IEmbeddingClient embeddingClient,
        IRerankClient rerankClient,
        IAiVectorStoreResolver vectorStoreResolver,
        IAiKnowledgeAccessGuard accessGuard,
        IOptions<AiRagOptions> ragOptions,
        IAiKnowledgeQueryExpander? queryExpander = null,
        IEmbeddingCache? embeddingCache = null)
        => new(CreateRetrievalPipeline(readStore, keywordSearch, knowledgeCatalog, modelCatalog, embeddingClient,
            rerankClient, vectorStoreResolver, accessGuard, ragOptions, queryExpander, embeddingCache));

    public static AiKnowledgePreviewer CreatePreviewer(
        IAiKnowledgeRetrievalReadStore readStore,
        IAiKnowledgeKeywordSearch keywordSearch,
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
        => new(CreateRetrievalPipeline(readStore, keywordSearch, knowledgeCatalog, modelCatalog, embeddingClient,
                rerankClient, vectorStoreResolver, accessGuard, ragOptions, queryExpander, embeddingCache),
            new AiKnowledgePreviewMapper(readStore), currentUser);
}
