using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing;

/// <summary>
/// PRD F2.4 文件名加权嵌入：<c>merged = w·embed(文件名) + (1-w)·embed(正文)</c>。
/// </summary>
public sealed class AiKnowledgeFileNameWeightTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";
    private static readonly DateTime Now = new(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc);

    private readonly IAiKnowledgeStore _store = Substitute.For<IAiKnowledgeStore>();
    private readonly IAiKnowledgeDocumentStore _documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
    private readonly IAiKnowledgeIndexLeaseStore _leaseStore = Substitute.For<IAiKnowledgeIndexLeaseStore>();
    private readonly IStoredFileReader _fileReader = Substitute.For<IStoredFileReader>();
    private readonly IDocumentTextExtractor _textExtractor = Substitute.For<IDocumentTextExtractor>();
    private readonly IEmbeddingClient _embeddingClient = Substitute.For<IEmbeddingClient>();
    private readonly IAiModelCatalog _modelCatalog = Substitute.For<IAiModelCatalog>();
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IIdGenerator _idGenerator = Substitute.For<IIdGenerator>();
    private readonly AiKnowledgeRow _knowledge;
    private readonly AiKnowledgeDocument _document;

    public AiKnowledgeFileNameWeightTests()
    {
        _knowledge = AiKnowledgeRow.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        _knowledge.Id = KnowledgeId;
        _document = AiKnowledgeDocument.Create(KnowledgeId, 300, "文件.txt", "text/plain", 150, 1,
            $"T{Guid.NewGuid():N}");
        _document.Id = DocumentId;

        _idGenerator.NextId().Returns(900);
        _store.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(_knowledge);
        _documentStore.GetDocumentAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(_document);
        _modelCatalog.FindAsync(ModelKey, Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, ModelKey, "Embedding", AiModelTypes.Embedding, false, true, 60, 2));
        _fileReader.ReadAsync(300, Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent(new byte[150], "text/plain", "文件.txt", 1));
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok(new string('文', 150)));

        var lease = new AiKnowledgeIndexLease(DocumentId, KnowledgeId, 300, "文件.txt", "text/plain", 150,
            1, 1, Now.AddMinutes(5), "run-1");
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiKnowledgeIndexLease?>(lease));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
    }

    [Fact]
    public async Task 默认加权应按w混合文件名与内容向量()
    {
        UseVectors(content: new float[] { 1, 0 }, fileName: new float[] { 0, 1 });
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 20,
            EmbeddingBatchSize = 10,
            FileNameEmbdWeight = 0.25
        }).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.NotEmpty(completed!.Chunks);
        Assert.All(completed.Chunks, chunk =>
        {
            Assert.Equal(2, chunk.Vector.Length);
            Assert.Equal(0.75f, chunk.Vector.Span[0], 5);
            Assert.Equal(0.25f, chunk.Vector.Span[1], 5);
        });
    }

    [Fact]
    public async Task w为零时应跳过文件名嵌入调用()
    {
        UseVectors(content: new float[] { 1, 0 }, fileName: new float[] { 0, 1 });
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 20,
            EmbeddingBatchSize = 10,
            FileNameEmbdWeight = 0
        }).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.All(completed!.Chunks, chunk => Assert.Equal(new float[] { 1, 0 }, chunk.Vector.ToArray()));
        await _embeddingClient.DidNotReceive().EmbedAsync(ModelKey,
            Arg.Is<IReadOnlyList<string>>(texts =>
                texts.Any(text => text.StartsWith("__mud_filename__:", StringComparison.Ordinal))),
            Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文件名向量应命中缓存而不重复调用模型()
    {
        UseVectors(content: new float[] { 1, 0 }, fileName: new float[] { 0, 1 });
        var cache = new MemoryEmbeddingCache();
        cache.Seed(ModelKey, "__mud_filename__:文件.txt", new ReadOnlyMemory<float>(new float[] { 0, 1 }));
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 20,
            EmbeddingBatchSize = 10,
            FileNameEmbdWeight = 0.5
        }, cache).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        await _embeddingClient.DidNotReceive().EmbedAsync(ModelKey,
            Arg.Is<IReadOnlyList<string>>(texts =>
                texts.Any(text => text.StartsWith("__mud_filename__:", StringComparison.Ordinal))),
            Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    /// <summary>按输入文本区分返回内容向量 / 文件名向量（文件名键带专用前缀）。</summary>
    private void UseVectors(float[] content, float[] fileName)
    {
        _embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var texts = call.Arg<IReadOnlyList<string>>();
                var isFileName = texts.Count > 0 && texts[0].StartsWith("__mud_filename__:", StringComparison.Ordinal);
                var vector = isFileName ? fileName : content;
                return new AiEmbeddingResult(ModelKey, 2,
                    texts.Select(_ => new ReadOnlyMemory<float>(vector)).ToArray());
            });
    }

    private AiKnowledgeIndexer CreateIndexer(AiRagOptions rag, IEmbeddingCache? cache = null)
        => AiKnowledgeComposition.CreateIndexer(_store, _documentStore, _leaseStore, _fileReader, _textExtractor,
            _embeddingClient,
            _modelCatalog, _mediator, _idGenerator, new KnowledgeChunker(Options.Create(rag)), Options.Create(rag),
            Options.Create(new AiVectorStoreOptions { Provider = AiVectorStoreOptions.BuiltIn }),
            embeddingCache: cache);
}

/// <summary>最小内存嵌入缓存替身，仅服务文件名加权用例。</summary>
internal sealed class MemoryEmbeddingCache : IEmbeddingCache
{
    private readonly Dictionary<string, ReadOnlyMemory<float>> _vectors = new(StringComparer.Ordinal);

    public void Seed(string modelKey, string text, ReadOnlyMemory<float> vector)
        => _vectors[$"{modelKey}\u0002{text}"] = vector;

    public Task<IReadOnlyDictionary<string, ReadOnlyMemory<float>>> GetManyAsync(string modelKey,
        IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var result = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        foreach (var text in texts)
        {
            if (_vectors.TryGetValue($"{modelKey}\u0002{text}", out var vector))
            {
                result[text] = vector;
            }
        }
        return Task.FromResult<IReadOnlyDictionary<string, ReadOnlyMemory<float>>>(result);
    }

    public Task SetManyAsync(string modelKey, IReadOnlyDictionary<string, ReadOnlyMemory<float>> vectors,
        CancellationToken ct = default)
    {
        foreach (var (text, vector) in vectors)
        {
            _vectors[$"{modelKey}\u0002{text}"] = vector;
        }
        return Task.CompletedTask;
    }
}
