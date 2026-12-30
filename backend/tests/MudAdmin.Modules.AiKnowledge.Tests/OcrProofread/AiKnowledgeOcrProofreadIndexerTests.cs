using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;
using NSubstitute;
using System.Text.Json;

namespace MudAdmin.Modules.AiKnowledge.Tests.OcrProofread;

/// <summary>
/// 校对增量索引器：跳 OCR 重放、失败隔离与摘要口径。
/// </summary>
public sealed class AiKnowledgeOcrProofreadIndexerTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long SnapshotId = 300;
    private const long CorrectionId = 400;
    private const long TaskId = 500;
    private const long OssId = 600;
    private const long BaseTargetId = 700;
    private const string ModelKey = "embedding";
    private const string SourceSha256 =
        "1111111111111111111111111111111111111111111111111111111111111111";
    private static readonly DateTime Now = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);

    private readonly IAiKnowledgeStore _store = Substitute.For<IAiKnowledgeStore>();
    private readonly IAiKnowledgeDocumentStore _documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
    private readonly IAiKnowledgeOcrSnapshotStore _snapshotStore = Substitute.For<IAiKnowledgeOcrSnapshotStore>();
    private readonly IAiKnowledgeOcrCorrectionStore _correctionStore = Substitute.For<IAiKnowledgeOcrCorrectionStore>();
    private readonly IAiKnowledgeOcrPublishTaskStore _publishTaskStore = Substitute.For<IAiKnowledgeOcrPublishTaskStore>();
    private readonly IStoredFileReader _fileReader = Substitute.For<IStoredFileReader>();
    private readonly IDocumentTextExtractor _textExtractor = Substitute.For<IDocumentTextExtractor>();
    private readonly IEmbeddingClient _embeddingClient = Substitute.For<IEmbeddingClient>();
    private readonly IAiModelCatalog _modelCatalog = Substitute.For<IAiModelCatalog>();
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IIdGenerator _idGenerator = Substitute.For<IIdGenerator>();
    private readonly MutableTimeProvider _time = new(Now);
    private readonly AiKnowledgeBase _knowledge = CreateKnowledge();
    private readonly AiKnowledgeDocument _document = CreateDocument();
    private readonly AiKnowledgeOcrSnapshot _snapshot = CreateSnapshot();
    private readonly AiKnowledgeOcrCorrection _correction = CreateCorrection();
    private readonly AiKnowledgeOcrPublishTask _task;

    public AiKnowledgeOcrProofreadIndexerTests()
    {
        _task = CreateTask(_correction.PublishedHash ?? "");
        _store.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(_knowledge);
        _documentStore.GetDocumentAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(_document);
        _snapshotStore.GetSnapshotAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(_snapshot);
        _correctionStore.GetCorrectionAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(_correction);
        _publishTaskStore.GetTaskAsync(TaskId, Arg.Any<CancellationToken>()).Returns(_task);
        _publishTaskStore.GetLatestActiveTaskAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(_task);
        _modelCatalog.FindAsync(ModelKey, Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, ModelKey, "Embedding", AiModelTypes.Embedding, false, true, 60, 2));
        _idGenerator.NextId().Returns(900);
        _embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => new AiEmbeddingResult(ModelKey, 2,
                call.Arg<IReadOnlyList<string>>()
                    .Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 }).ToArray()));
    }

    [Fact]
    public async Task 校对发布应跳过OCR并用人工文本替换机器行()
    {
        CompleteAiKnowledgeProofreadCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeProofreadCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeProofreadCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer().IndexAsync(TaskId, CancellationToken.None));

        Assert.NotNull(completed);
        Assert.Contains(completed!.Chunks, chunk => chunk.Content.Contains("人工文本", StringComparison.Ordinal));
        Assert.DoesNotContain(completed.Chunks,
            chunk => chunk.Content.Contains("机器文本", StringComparison.Ordinal));
        await _textExtractor.DidNotReceive().ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
        await _fileReader.DidNotReceive().ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        var expectedDigest = IndexDigest.ComputeIndexDigestFromSha256(SourceSha256, _knowledge,
            _document.OcrMode, RagOptions(), new IndexDigest.DocumentParseInputs(_snapshot.ParseProfile,
                _document.AttachIndexEnabled), effectiveProofreadHash: _correction.PublishedHash!);
        Assert.Equal(expectedDigest, completed.IndexDigest);
        Assert.Equal(TaskId, completed.Context.TaskId);
        Assert.Equal(SourceSha256, completed.Context.SourceSha256);
    }

    [Fact]
    public async Task 向量化失败应收口任务且不改写文档主状态()
    {
        _embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<AiEmbeddingResult>(new InvalidOperationException("连接断开")));

        Assert.False(await CreateIndexer().IndexAsync(TaskId, CancellationToken.None));

        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Failed, _task.Status);
        Assert.Equal("校对发布失败，请稍后重试", _task.LastError);
        Assert.Equal(AiKnowledgeDocumentStatus.Ready, _document.Status);
        Assert.Null(_document.LastError);
        await _mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeProofreadCommand>(),
            Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<PrepareExternalAiKnowledgeProofreadCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 外部向量应只准备目标并进入待同步()
    {
        PrepareExternalAiKnowledgeProofreadCommand? prepared = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<PrepareExternalAiKnowledgeProofreadCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                prepared = call.Arg<PrepareExternalAiKnowledgeProofreadCommand>();
                return ValueTask.FromResult(900L);
            });

        Assert.True(await CreateIndexer(provider: AiVectorStoreOptions.Qdrant).IndexAsync(TaskId,
            CancellationToken.None));

        Assert.NotNull(prepared);
        Assert.Equal(900, prepared!.Target.TargetId);
        Assert.Equal(AiVectorStoreOptions.Qdrant, prepared.Target.Provider);
        Assert.Equal(_task.Id, prepared.Context.TaskId);
        // 向量同步态由发布命令事务写入，索引器自身不得越权改任务状态。
        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Processing, _task.Status);
        await _mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeProofreadCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 任务已被更新任务取代时应放弃且不写失败红标()
    {
        var newer = AiKnowledgeOcrPublishTask.Create(DocumentId, KnowledgeId, CorrectionId, 1,
            AiKnowledgeOcrPublishMode.Correction, _correction.PublishedHash!, 2, SourceSha256, BaseTargetId);
        newer.Id = TaskId + 1;
        _publishTaskStore.GetLatestActiveTaskAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(newer);

        Assert.False(await CreateIndexer().IndexAsync(TaskId, CancellationToken.None));

        Assert.Equal(AiKnowledgeOcrPublishTaskStatus.Processing, _task.Status);
        Assert.Null(_task.LastError);
        await _mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeProofreadCommand>(),
            Arg.Any<CancellationToken>());
    }

    private static AiRagOptions RagOptions() => new()
    {
        ChunkTargetChars = 100,
        ChunkOverlapChars = 20,
        EmbeddingBatchSize = 1
    };

    private AiKnowledgeOcrProofreadIndexer CreateIndexer(string provider = AiVectorStoreOptions.BuiltIn)
    {
        var rag = RagOptions();
        var ragOptions = Options.Create(rag);
        var chunker = new KnowledgeChunker(ragOptions);
        var vectorOptions = Options.Create(new AiVectorStoreOptions { Provider = provider });
        var chunkBuilder = new IndexChunkBuilder(chunker, ragOptions, vectorOptions,
            new EmbeddingTokenCounter(), NullLogger<IndexChunkBuilder>.Instance);
        var enrichmentPipeline = new IndexEnrichmentPipeline([], [],
            NullLogger<IndexEnrichmentPipeline>.Instance);
        var embeddingService = new IndexEmbeddingService(_embeddingClient, _modelCatalog, [],
            new EmbeddingTokenCounter(), ragOptions, NullLogger<IndexEmbeddingService>.Instance);
        return new AiKnowledgeOcrProofreadIndexer(_documentStore, _store, _snapshotStore, _correctionStore,
            _publishTaskStore, Substitute.For<IAiKnowledgeChunkPipelineStore>(), chunkBuilder, enrichmentPipeline,
            embeddingService, new IndexVectorComputationService(embeddingService, ragOptions),
            _idGenerator, _mediator,
            ragOptions, vectorOptions, _time, NullLogger<AiKnowledgeOcrProofreadIndexer>.Instance);
    }

    private static AiKnowledgeBase CreateKnowledge()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        return knowledge;
    }

    private static AiKnowledgeDocument CreateDocument()
    {
        var document = AiKnowledgeDocument.Create(KnowledgeId, OssId, "文件.pdf", "application/pdf", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.IndexGeneration = 1;
        document.Attempts = 1;
        document.PublishedTargetId = BaseTargetId;
        document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        document.ProofreadStatus = AiKnowledgeProofreadStatus.Active;
        document.ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Idle;
        return document;
    }

    private static AiKnowledgeOcrSnapshot CreateSnapshot()
    {
        var line = new AiKnowledgeOcrBaselineLine("g0l0", "机器文本", null, null, null, null, null);
        var group = new AiKnowledgeOcrBaselineGroup(0, 1, AiKnowledgeOcrProofreadShape.SourceKindOcr,
            nameof(DocumentSectionKind.Body), false, false, null, [line]);
        var props = new AiKnowledgeOcrSectionProps("机器文本", null, null, 1, null, null, null, null,
            nameof(DocumentSectionKind.Body), null, null, false);
        var snapshot = AiKnowledgeOcrSnapshot.Create(DocumentId, KnowledgeId, OssId, SourceSha256,
            AiKnowledgeParseProfile.Local, AiKnowledgeOcrMode.Default, 1,
            Serialize<AiKnowledgeOcrPageGeometry[]>([new AiKnowledgeOcrPageGeometry(1, 600, 800)]),
            Serialize<AiKnowledgeOcrBaselineGroup[]>([group]),
            new string('a', 64), 1, 1, sectionPropsJson: Serialize<AiKnowledgeOcrSectionProps[]>([props]));
        snapshot.Id = SnapshotId;
        return snapshot;
    }

    private static AiKnowledgeOcrCorrection CreateCorrection()
    {
        var item = new AiKnowledgeOcrProofreadItem(AiKnowledgeOcrProofreadShape.LineItemType, "g0", ["g0l0"],
            "人工文本", null, null, null, null, null, AiKnowledgeOcrProofreadShape.OriginBaseline, true, false,
            null, false);
        var payload = new AiKnowledgeOcrProofreadPagePayload(1, false, [item]);
        return AiKnowledgeOcrCorrection.Create(DocumentId, KnowledgeId, SnapshotId, new string('a', 64),
            SourceSha256, publishedJson: ProofreadJson.EncodePayload([payload]),
            publishedHash: ProofreadJson.ComputePayloadHash([payload]));
    }

    private static AiKnowledgeOcrPublishTask CreateTask(string payloadHash)
    {
        var task = AiKnowledgeOcrPublishTask.Create(DocumentId, KnowledgeId, CorrectionId, 1,
            AiKnowledgeOcrPublishMode.Correction, payloadHash, 1, SourceSha256, BaseTargetId);
        task.Id = TaskId;
        return task;
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonDefaults.Web);

    private sealed class MutableTimeProvider(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }
}
