using FreeSql;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Jobs;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;
using NSubstitute;
using Quartz;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MudAdmin.Modules.AiKnowledge.Tests.Jobs;

/// <summary>
/// 校对发布兜底任务离线集成冒烟：真实 SQLite 存储 + 真实增量索引器 + 真实发布端口，
/// 验证任务从 pending 被扫描、抢占、重建文本并收口为 succeeded。
/// </summary>
public sealed class AiKnowledgeOcrProofreadJobSqliteTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long SourceOssId = 300;
    private const string ModelKey = "embedding";
    private const string SourceSha256 =
        "1111111111111111111111111111111111111111111111111111111111111111";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_proofread_job_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly MutableTimeProvider _time = new(new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc));
    private readonly SequentialIdGenerator _idGenerator = new(1000);
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IJobRetryPolicy _retryPolicy = Substitute.For<IJobRetryPolicy>();
    private readonly IJobLogWriter _jobLogWriter = Substitute.For<IJobLogWriter>();
    private readonly AiKnowledgeDocumentStore _documentStore;
    private readonly AiKnowledgeOcrPublishTaskStore _publishTaskStore;
    private readonly AiKnowledgeOcrSnapshotStore _snapshotStore;
    private readonly AiKnowledgeOcrCorrectionStore _correctionStore;
    private readonly AiKnowledgeIndexPublicationStore _publicationStore;
    private readonly AiRagOptions _rag = new()
    {
        ChunkTargetChars = 100,
        ChunkOverlapChars = 20,
        EmbeddingBatchSize = 1
    };
    private ServiceProvider? _provider;

    public AiKnowledgeOcrProofreadJobSqliteTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorTarget>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorOutbox>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeVectorDelete>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrSnapshot>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrCorrection>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeOcrPublishTask>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        _fsql.GlobalFilter.Apply<MudAdmin.SharedKernel.Domain.LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");

        var queryScope = new AiKnowledgeQueryScope(Substitute.For<ICurrentUser>(),
            Substitute.For<IAiKnowledgeAccessGuard>());
        var outboxWriter = new AiKnowledgeVectorOutboxWriter(_fsql);
        _publishTaskStore = new AiKnowledgeOcrPublishTaskStore(_fsql, _idGenerator);
        _snapshotStore = new AiKnowledgeOcrSnapshotStore(_fsql, _idGenerator);
        _correctionStore = new AiKnowledgeOcrCorrectionStore(_fsql, _idGenerator);
        _documentStore = new AiKnowledgeDocumentStore(_fsql, _time, queryScope, outboxWriter,
            Substitute.For<IDocumentKnowledgeImportGuard>(), Options.Create(_rag));
        _publicationStore = new AiKnowledgeIndexPublicationStore(_fsql, outboxWriter,
            Options.Create(_rag), new AiKnowledgeIndexPublicationWriter(_fsql, _snapshotStore, _publishTaskStore),
            _idGenerator);

        _retryPolicy.ExecuteAsync(Arg.Any<Func<CancellationToken, Task<JobExecutionResult>>>(),
                Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<JobExecutionResult>>>()(
                call.Arg<CancellationToken>()));
    }

    [Fact]
    public async Task 兜底任务应扫描滞留任务并完成校对发布收口()
    {
        var (taskId, correction) = await SeedPendingTaskAsync();
        var (indexer, knowledge) = CreateIndexer(correction.PublishedHash!);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<GetPendingAiKnowledgeOcrProofreadTaskIdsQuery>(),
                Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<IReadOnlyList<long>>([taskId]));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeProofreadCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                var command = call.Arg<CompleteAiKnowledgeProofreadCommand>();
                var chunks = command.Chunks.Select(chunk => AiKnowledgeChunk.Create(command.Target.DocumentId,
                    command.Target.KnowledgeId, chunk.ChunkNo, chunk.Content, chunk.TokenCount,
                    MemoryMarshal.AsBytes(chunk.Vector.Span).ToArray(), command.Target.Generation,
                    command.Target.TargetId, chunk.StartPosition, chunk.EndPosition, chunk.Heading,
                    chunk.HeadingLevel, chunk.Page, chunk.Top, chunk.Left, chunk.ParentKey, chunk.IsVisible,
                    chunk.PrefixText, chunk.Keywords, chunk.Questions, chunk.SemanticSource,
                    chunk.SemanticDescription, chunk.Summary,
                    sourceKind: chunk.SourceKind, pipelineVersionId: chunk.PipelineVersionId,
                    mediaRefsJson: chunk.MediaRefsJson)).ToArray();
                _publicationStore.ReplaceProofreadChunksAsync(command.Context, chunks, command.Target,
                    command.RunId, command.CompletedAtUtc, command.IndexDigest).GetAwaiter().GetResult();
                return ValueTask.FromResult(true);
            });
        JobLogEntry? log = null;
        _jobLogWriter.WriteAsync(Arg.Any<JobLogEntry>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            log = call.Arg<JobLogEntry>();
            return Task.CompletedTask;
        });

        await CreateJob(indexer, knowledge).Execute(CreateContext());

        Assert.NotNull(log);
        Assert.Equal("0", log!.Status);
        Assert.Contains("成功收口 1 个", log.Message);

        var task = await _publishTaskStore.GetTaskAsync(taskId);
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Succeeded, task!.Status);

        var document = (await _documentStore.GetDocumentAsync(DocumentId))!;
        Assert.Equal(2, document.IndexGeneration);
        Assert.Equal(1, document.ChunkCount);
        Assert.Equal(correction.PublishedHash, document.ProofreadAppliedHash);
        Assert.Equal(AiKnowledgeProofreadStatus.Active, document.ProofreadStatus);
        Assert.Equal(AiKnowledgeProofreadSyncStatus.Idle, document.ProofreadSyncStatus);
        Assert.True(document.PublishedTargetId > 1000);
        var publishedChunk = Assert.Single(await _fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == DocumentId).ToListAsync());
        Assert.Equal(document.PublishedTargetId, publishedChunk.VectorTargetId);
        Assert.Contains("人工文本", publishedChunk.Content);
    }

    public void Dispose()
    {
        _provider?.Dispose();
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    private async Task<(long TaskId, AiKnowledgeOcrCorrection Correction)> SeedPendingTaskAsync()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, SourceOssId, "文件.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        await _documentStore.AddDocumentAsync(document);
        await _fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument
            {
                Status = AiKnowledgeDocumentStatus.Ready,
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced,
                PublishedTargetId = 500,
                IndexGeneration = 1,
                Attempts = 1,
                ChunkCount = 1
            })
            .Where(a => a.Id == DocumentId)
            .ExecuteAffrowsAsync();

        var line = new AiKnowledgeOcrBaselineLine("g0l0", "机器文本", null, null, null, null, null);
        var group = new AiKnowledgeOcrBaselineGroup(0, 1, AiKnowledgeOcrProofreadShape.SourceKindOcr,
            nameof(DocumentSectionKind.Body), false, false, null, [line]);
        var props = new AiKnowledgeOcrSectionProps("机器文本", null, null, 1, null, null, null, null,
            nameof(DocumentSectionKind.Body), null, null, false);
        var snapshot = AiKnowledgeOcrSnapshot.Create(DocumentId, KnowledgeId, SourceOssId, SourceSha256,
            AiKnowledgeParseProfile.Local, AiKnowledgeOcrMode.Default, 1,
            Serialize<AiKnowledgeOcrPageGeometry[]>([new AiKnowledgeOcrPageGeometry(1, 600, 800)]),
            Serialize<AiKnowledgeOcrBaselineGroup[]>([group]),
            new string('a', 64), 1, 1, sectionPropsJson: Serialize<AiKnowledgeOcrSectionProps[]>([props]));
        await _snapshotStore.SaveSnapshotAsync(snapshot, null);
        var storedSnapshot = (await _snapshotStore.GetSnapshotAsync(DocumentId))!;

        var item = new AiKnowledgeOcrProofreadItem(AiKnowledgeOcrProofreadShape.LineItemType, "g0", ["g0l0"],
            "人工文本", null, null, null, null, null, AiKnowledgeOcrProofreadShape.OriginBaseline, true, false,
            null, false);
        var payload = new AiKnowledgeOcrProofreadPagePayload(1, false, [item]);
        var correction = AiKnowledgeOcrCorrection.Create(DocumentId, KnowledgeId, storedSnapshot.Id,
            new string('a', 64), SourceSha256,
            publishedJson: ProofreadJson.EncodePayload([payload]),
            publishedHash: ProofreadJson.ComputePayloadHash([payload]));
        await _correctionStore.SaveCorrectionAsync(correction, null);
        var storedCorrection = (await _correctionStore.GetCorrectionAsync(DocumentId))!;

        var task = AiKnowledgeOcrPublishTask.Create(DocumentId, KnowledgeId, storedCorrection.Id,
            storedCorrection.Version ?? 1, AiKnowledgeOcrPublishMode.Correction, storedCorrection.PublishedHash!, 2,
            SourceSha256, 500);
        await _publishTaskStore.SaveTaskAsync(task, null);
        var storedTask = (await _publishTaskStore.GetTaskAsync(task.Id))!;
        // 兜底扫描按最小滞留时长过滤，把创建时间回拨到窗口之外。
        await _fsql.Update<AiKnowledgeOcrPublishTask>()
            .Set(a => a.CreateTime, _time.Now.AddHours(-1))
            .Set(a => a.UpdateTime, _time.Now.AddHours(-1))
            .Where(a => a.Id == storedTask.Id)
            .ExecuteAffrowsAsync();
        return (storedTask.Id, storedCorrection);
    }

    private (AiKnowledgeOcrProofreadIndexer Indexer, AiKnowledgeBase Knowledge) CreateIndexer(string publishedHash)
    {
        var ragOptions = Options.Create(_rag);
        var vectorOptions = Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn });
        var embeddingClient = Substitute.For<IEmbeddingClient>();
        ReadOnlyMemory<float> vector = new float[] { 1, 0 };
        embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new AiEmbeddingResult(ModelKey, 2,
                call.Arg<IReadOnlyList<string>>().Select(_ => vector).ToArray()));
        var modelCatalog = Substitute.For<IAiModelCatalog>();
        modelCatalog.FindAsync(ModelKey, Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, ModelKey, "Embedding", AiModelTypes.Embedding, false, true, 60, 2));
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        var knowledgeStore = Substitute.For<IAiKnowledgeStore>();
        knowledgeStore.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(knowledge);

        var chunkBuilder = new IndexChunkBuilder(new KnowledgeChunker(ragOptions), ragOptions, vectorOptions,
            new EmbeddingTokenCounter(), NullLogger<IndexChunkBuilder>.Instance);
        var enrichmentPipeline = new IndexEnrichmentPipeline([], [],
            NullLogger<IndexEnrichmentPipeline>.Instance);
        var embeddingService = new IndexEmbeddingService(embeddingClient, modelCatalog, [],
            new EmbeddingTokenCounter(), ragOptions, NullLogger<IndexEmbeddingService>.Instance);
        var indexer = new AiKnowledgeOcrProofreadIndexer(_documentStore, knowledgeStore, _snapshotStore,
            _correctionStore, _publishTaskStore, Substitute.For<IAiKnowledgeChunkPipelineStore>(),
            chunkBuilder, enrichmentPipeline, embeddingService,
            new IndexVectorComputationService(embeddingService, ragOptions),
            new SequentialIdGenerator(9000), _mediator, ragOptions, vectorOptions, _time,
            NullLogger<AiKnowledgeOcrProofreadIndexer>.Instance);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_mediator);
        services.AddSingleton<TimeProvider>(_time);
        services.AddSingleton(_publishTaskStore);
        services.AddSingleton(_publicationStore);
        services.AddSingleton(indexer);
        _provider = services.BuildServiceProvider();
        return (indexer, knowledge);
    }

    private AiKnowledgeOcrProofreadJob CreateJob(AiKnowledgeOcrProofreadIndexer indexer, AiKnowledgeBase knowledge)
    {
        var scopeFactory = new TestScopeFactory(_provider!);
        return new AiKnowledgeOcrProofreadJob(NullLogger<AiKnowledgeOcrProofreadJob>.Instance, _retryPolicy,
            _jobLogWriter, scopeFactory, new AiKnowledgeOcrProofreadRunner(scopeFactory), Options.Create(_rag));
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonDefaults.Web);

    private static IJobExecutionContext CreateContext()
    {
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<AiKnowledgeOcrProofreadJob>()
            .WithIdentity("aiKnowledgeOcrProofread", "mudadmin").Build());
        context.MergedJobDataMap.Returns(new JobDataMap());
        return context;
    }

    private sealed class MutableTimeProvider(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }

    private sealed class SequentialIdGenerator(long start) : IIdGenerator
    {
        private long _next = start;
        public long NextId() => Interlocked.Increment(ref _next);
    }

    private sealed class TestScopeFactory(IServiceProvider provider) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => provider.CreateScope();

        public AsyncServiceScope CreateAsyncScope() => new(CreateScope());
    }
}
