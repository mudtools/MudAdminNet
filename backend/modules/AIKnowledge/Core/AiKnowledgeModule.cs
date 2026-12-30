using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Application.VectorSync;
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.Modules.AiKnowledge.Install;
using MudAdmin.Modules.AiKnowledge.Persistence.Compile;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.Modules.AiKnowledge.Persistence.MemoryStores;
using MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;
using MudAdmin.Modules.AiKnowledge.Persistence.Search;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.SharedKernel.Options;
using System.Reflection;

namespace MudAdmin.Modules.AiKnowledge;

public static class AiKnowledgeModule
{
    public static Assembly Assembly => typeof(AiKnowledgeModule).Assembly;

    public static IServiceCollection AddMudAdminAiKnowledgeModule(this IServiceCollection services,
        IConfiguration configuration)
    {
        // 实体映射贡献者经 DI 汇聚（TryAddEnumerable 幂等）：组合根构建 FreeSql 实例时一次性取用
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityMappingContributor, AiKnowledgeEntityMappings>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityMappingContributor, AiKnowledgeCompileEntityMappings>());

        services.AddValidatorsFromAssembly(Assembly);
        services.Configure<AiRagOptions>(configuration.GetSection("Ai:Rag"));
        // token 计数唯一事实源在启动期绑定外部词表资产目录；未配置即只用内置编码。
        var ragSection = configuration.GetSection("Ai:Rag");
        if (ragSection.Get<AiRagOptions>() is { } configuredRag)
        {
            TokenCounter.Configure(configuredRag.TokenizerAssetDirectory);
        }
        services.AddSingleton<IEmbeddingTokenCounter, EmbeddingTokenCounter>();
        services.AddOptions<AiVectorStoreOptions>()
            .Bind(configuration.GetSection("Ai:VectorStore"))
            .Validate(value => value.GetValidationError() is null, "Ai:VectorStore 配置无效，请检查 Provider、集合前缀与外部连接配置")
            .ValidateOnStart();
        services.AddKeyedScoped<IVectorStore, BuiltInVectorStore>(AiVectorStoreOptions.BuiltIn);
        services.AddKeyedScoped<IVectorStore, PgVectorVectorStore>(AiVectorStoreOptions.PgVector);
        services.AddKeyedScoped<IVectorStore, QdrantVectorStore>(AiVectorStoreOptions.Qdrant);
        // 记忆向量双通道：独立端口与集合，避免污染知识库索引路径
        services.AddScoped<IAiMemoryVectorStore, AiMemoryVectorStore>();
        services.AddScoped<IAiVectorStoreResolver, AiVectorStoreResolver>();
        services.AddHealthChecks().AddCheck<AiVectorStoreHealthCheck>("vectorstore", tags: ["ready", "vectorstore"]);
        services.AddScoped<AiKnowledgeVectorSynchronizer>();
        services.AddScoped<KnowledgeChunker>();
        services.AddScoped<IndexLeaseCoordinator>();
        services.AddScoped<IndexProgressReporter>();
        services.AddScoped<IndexAttachmentProcessor>();
        services.AddScoped<AiVisionTranscriptionStage>();
        services.AddScoped<AiKnowledgeOcrProofreadSource>();
        services.AddScoped<AiKnowledgeExtractionPostProcessor>();
        // 外部解析器兜底：执行端未装配 MinerU/Docling 适配器时始终按本地档降级
        services.TryAddSingleton<IExternalDocumentParser, NullExternalDocumentParser>();
        // 多模态引用兜底：执行端未装配文档适配器时返回空引用
        services.TryAddSingleton<IMediaRefExtractor, NullMediaRefExtractor>();
        services.AddScoped<IndexDocumentPreparer>();
        services.AddScoped<IndexChunkBuilder>();
        services.AddScoped<IndexCompileStage>();
        services.AddScoped<IndexEnrichmentPipeline>();
        services.AddScoped<IndexEmbeddingService>();
        services.AddScoped<IndexVectorComputationService>();
        services.AddScoped<IndexVectorPublisher>();
        services.AddScoped<AiKnowledgeIndexingPipeline>();
        services.AddScoped<AiKnowledgeIndexer>();
        services.AddScoped<RetrievalTargetPreparer>();
        services.AddScoped<QueryEmbeddingService>();
        services.AddScoped<AiKnowledgeRecallService>();
        services.AddScoped<AiKnowledgeRecallOrchestrator>();
        services.AddScoped<AiKnowledgePostRetrievalPipeline>();
        services.AddScoped<AiKnowledgeKnnRefiner>();
        services.AddScoped<RetrievalCitationAssembler>();
        services.AddScoped<AiKnowledgePreviewMapper>();
        services.AddScoped<AiKnowledgeRetrievalPipeline>();
        services.AddScoped<AiKnowledgeRetriever>();
        services.AddScoped<IKnowledgeRetriever>(provider => provider.GetRequiredService<AiKnowledgeRetriever>());
        services.AddScoped<AiKnowledgePreviewer>();
        services.AddScoped<IAiKnowledgePreviewer>(provider => provider.GetRequiredService<AiKnowledgePreviewer>());
        services.AddScoped<IKnowledgeScopeResolver, AiKnowledgeScopeResolver>();
        services.AddScoped<IAiCitationAccessChecker, AiCitationAccessChecker>();
        services.AddScoped<IAiCitationBinder, AiCitationBinder>();
        services.AddScoped<IAiCitationAudit, AiCitationAudit>();
        services.AddScoped<IAiSentenceCitationAnnotator, AiSentenceCitationAnnotator>();
        services.AddScoped<IAiKnowledgeClaimFilterScope, AiKnowledgeClaimFilterScope>();
        services.AddScoped<AiKnowledgeQueryScope>();
        // 索引请求通道为单例：通知处理器入队、派发服务消费，跨作用域共享同一进程内通道。
        services.AddSingleton<AiKnowledgeIndexRequestChannel>();
        // 编译派发唤醒 hint 为单例：入队方与同进程派发器共享，只传递"有活干"信号。
        services.AddSingleton<AiKnowledgeCompileWakeup>();
        // 编译任务可靠性由数据库状态行承载；租约/产物写入/健康读取为编译存储的协作者。
        services.AddScoped<AiKnowledgeCompileLeaseStore>();
        services.AddScoped<AiKnowledgeCompileArtifactWriter>();
        services.AddScoped<AiKnowledgeCompileHealthReader>();
        services.AddScoped<AiKnowledgeCompileStore>();
        services.AddScoped<IAiKnowledgeCompileStore>(provider => provider.GetRequiredService<AiKnowledgeCompileStore>());
        services.AddScoped<IAiKnowledgeCompileQueueStore>(
            provider => provider.GetRequiredService<AiKnowledgeCompileStore>());
        services.AddScoped<IAiKnowledgeCompileArtifactReader, AiKnowledgeCompileArtifactReader>();
        services.AddScoped<IAiKnowledgeCompileCache, AiKnowledgeCompileCacheStore>();
        services.AddScoped<IAiKnowledgeClaimReader, AiKnowledgeClaimReader>();
        services.AddScoped<IAiKnowledgeGraphQueryStore, AiKnowledgeGraphQueryStore>();
        services.AddScoped<IAiKnowledgeProbeStore, AiKnowledgeProbeStore>();
        services.AddScoped<IAiKnowledgeChunkPipelineStore, AiKnowledgeChunkPipelineStore>();
        services.AddScoped<StructureTreeBuilder>();
        services.AddScoped<PageIndexBuilder>();
        services.AddScoped<WikiSummarizer>();
        services.AddScoped<AiKnowledgeClaimCompiler>();
        services.AddScoped<AiKnowledgeGraphExtractor>();
        services.AddScoped<AiKnowledgeCompileExecutor>();
        services.AddScoped<IKnowledgeStructureReader, KnowledgeStructureReader>();
        services.AddScoped<IKnowledgeGraphReader, KnowledgeGraphReader>();
        services.AddScoped<IAiKnowledgeGrepReader, AiKnowledgeGrepReader>();
        services.AddScoped<IAiKnowledgeMetadataSearcher, AiKnowledgeMetadataSearcher>();
        // 校对发布请求通道同构：发布/恢复命令即时入队，执行端单读者串行消费。
        services.AddSingleton<AiKnowledgeOcrProofreadRequestChannel>();
        services.AddScoped<AiKnowledgeVectorOutboxWriter>();
        services.AddScoped<IAiKnowledgeStore, AiKnowledgeStore>();
        services.AddScoped<IAiKnowledgeDocumentStore, AiKnowledgeDocumentStore>();
        services.AddScoped<IAiKnowledgeOcrSnapshotStore, AiKnowledgeOcrSnapshotStore>();
        services.AddScoped<IAiKnowledgeOcrCorrectionStore, AiKnowledgeOcrCorrectionStore>();
        services.AddScoped<IAiKnowledgeOcrPublishTaskStore, AiKnowledgeOcrPublishTaskStore>();
        services.AddScoped<AiKnowledgeProofreadDraftService>();
        services.AddScoped<AiKnowledgeProofreadSnapshotMigrator>();
        services.AddScoped<AiKnowledgeOcrProofreadIndexer>();
        services.AddScoped<IAiKnowledgeIndexLeaseStore, AiKnowledgeIndexLeaseStore>();
        services.AddScoped<IAiKnowledgeIndexPublicationStore, AiKnowledgeIndexPublicationStore>();
        services.AddScoped<AiKnowledgeIndexPublicationWriter>();
        services.AddScoped<IAiKnowledgeVectorOutboxStore, AiKnowledgeVectorOutboxStore>();
        services.AddScoped<AiKnowledgeProofreadOutboxSynchronizer>();
        services.AddScoped<IAiKnowledgeRetrievalReadStore, AiKnowledgeRetrievalReadStore>();
        services.AddScoped<IAiKnowledgeKeywordSearch, AiKnowledgeKeywordSearchReader>();
        services.AddSingleton<AiKeywordQueryNormalizer>();
        services.AddSingleton<IAiKeywordScorer, AiKeywordScorer>();
        services.AddScoped<IAiKnowledgeKeywordSearchDialect, SqliteFtsKeywordSearchDialect>();
        services.AddScoped<IAiKnowledgeKeywordSearchDialect, PostgresTrigramKeywordSearchDialect>();
        services.AddScoped<IAiKnowledgeKeywordSearchDialect, LikeKeywordSearchDialect>();
        services.AddScoped<IAiKnowledgeSearchIndexInitializer, AiKnowledgeSearchIndexInitializer>();
        services.AddScoped<IAiKnowledgeContentReader, AiKnowledgeContentReader>();
        // Agentic 检索只读端口：列文档 / 读分段 / 取大纲（ReadBit ∩ 库启用 ∩ 文档 Ready）
        services.AddScoped<IAiKnowledgeDocumentReader, AiKnowledgeDocumentReader>();
        services.AddScoped<IAiKnowledgeCatalog, AiKnowledgeCatalog>();
        services.AddScoped<IAiKnowledgeAccessGuard, AiKnowledgeAccessGuard>();
        services.AddScoped<IAiKnowledgeBindingAuthorizer, AiKnowledgeBindingAuthorizer>();
        services.AddScoped<AiKnowledgeCatalogAgentDirectory>();
        services.AddScoped<AiKnowledgeVoAssembler>();
        services.AddSingleton(AiKnowledgeResourceAccess.Descriptor);
        // 模块字典（文档状态、向量同步状态、解析档位、OCR 失败分类）由种子贡献者声明，须注册进 DI 才能被补种
        services.AddSingleton<IInstallSeedContributor, AiKnowledgeInstallSeedContributor>();
        // 文档中心跨模块端口（只读适配器 + 导入授权器，见 AiKnowledgeDocumentIntegrationExtensions）
        services.AddMudAdminAiKnowledgeDocumentReaders();
        services.AddMudAdminAiKnowledgeDocumentAuthorizer();
        return services;
    }
}
