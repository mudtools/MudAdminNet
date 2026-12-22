using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing;

public sealed class AiKnowledgeIndexerTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";
    private static readonly DateTime Now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);
    private static readonly int[] ExpectedChunkNumbers = [1, 2];

    private readonly IAiKnowledgeStore _store = Substitute.For<IAiKnowledgeStore>();
    private readonly IAiKnowledgeDocumentStore _documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
    private readonly IAiKnowledgeIndexLeaseStore _leaseStore = Substitute.For<IAiKnowledgeIndexLeaseStore>();
    private readonly IStoredFileReader _fileReader = Substitute.For<IStoredFileReader>();
    private readonly IDocumentTextExtractor _textExtractor = Substitute.For<IDocumentTextExtractor>();
    private readonly IEmbeddingClient _embeddingClient = Substitute.For<IEmbeddingClient>();
    private readonly IAiModelCatalog _modelCatalog = Substitute.For<IAiModelCatalog>();
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IIdGenerator _idGenerator = Substitute.For<IIdGenerator>();
    private readonly AiKnowledgeRow _knowledge = CreateKnowledge();
    private readonly AiKnowledgeDocument _document =
        AiKnowledgeDocument.Create(KnowledgeId, 300, "文件.txt", "text/plain", 150, 1, $"T{Guid.NewGuid():N}");
    private readonly AiKnowledgeIndexLease _lease = new(DocumentId, KnowledgeId, 300, "文件.txt",
        "text/plain", 150, 1, 1, Now.AddMinutes(5), "run-1");

    private static AiKnowledgeRow CreateKnowledge()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        return knowledge;
    }

    public AiKnowledgeIndexerTests()
    {
        _idGenerator.NextId().Returns(900);
        _store.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(_knowledge);
        _document.Id = DocumentId;
        _documentStore.GetDocumentAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(_document);
        _modelCatalog.FindAsync(ModelKey, Arg.Any<CancellationToken>()).Returns(
            new AiModelCatalogItem(1, ModelKey, "Embedding", AiModelTypes.Embedding, false, true, 60, 2));
        _fileReader.ReadAsync(300, Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent(new byte[150], "text/plain", "文件.txt", 1));
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok(new string('文', 150)));
        ReadOnlyMemory<float> vector = new float[] { 1, 0 };
        _embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>())
            .Returns(new AiEmbeddingResult(ModelKey, 2, [vector]));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiKnowledgeIndexLease?>(_lease));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
    }

    [Fact]
    public async Task 成功索引应按批次向量化并提交连续分段()
    {
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer().IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Equal(_lease, completed.Lease);
        Assert.Equal(ExpectedChunkNumbers, completed.Chunks.Select(chunk => chunk.ChunkNo));
        Assert.All(completed.Chunks, chunk => Assert.Equal(2, chunk.Vector.Length));
        // 成功路径的诊断不带 OCR 失败分类，避免把上一代/无关失败写进失败筛选字段。
        Assert.NotNull(completed.Diagnostics);
        Assert.Equal(DocumentOcrFailureKind.None, completed.Diagnostics!.OcrFailureKind);
        // 2 个分段 + 1 次文件名加权向量（PRD F2.4，默认 w=0.1）。
        await _embeddingClient.Received(3).EmbedAsync(ModelKey,
            Arg.Is<IReadOnlyList<string>>(texts => texts.Count == 1), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<FailAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 成功索引应记录成功耗时()
    {
        using var metrics = new AiKnowledgeMetricsRecorder();

        Assert.True(await CreateIndexer().IndexAsync(DocumentId));

        var duration = Assert.Single(metrics.Histograms, item => item.Instrument == "indexing.duration");
        Assert.Contains("result=success", duration.Tags, StringComparison.Ordinal);
        Assert.Empty(metrics.Counters.Where(item => item.Instrument == "indexing.failed.count"));
    }

    [Fact]
    public async Task 租约Attempts大于1应记录重试执行()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiKnowledgeIndexLease?>(
                new AiKnowledgeIndexLease(DocumentId, KnowledgeId, 300, "文件.txt", "text/plain", 150,
                    1, 2, Now.AddMinutes(5), "run-1")));
        using var metrics = new AiKnowledgeMetricsRecorder();

        Assert.True(await CreateIndexer().IndexAsync(DocumentId));

        Assert.Contains(metrics.Counters,
            item => item.Instrument == "indexing.retry.count" && item.Value == 1);
    }

    [Fact]
    public async Task 瞬态故障应记录transient失败与耗时()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromException<bool>(
                new InvalidOperationException("Connection must be Open; current state is Broken")));
        using var metrics = new AiKnowledgeMetricsRecorder();

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        Assert.Contains(metrics.Counters,
            item => item.Instrument == "indexing.failed.count"
                && item.Tags.Contains("reason=transient", StringComparison.Ordinal));
        var duration = Assert.Single(metrics.Histograms, item => item.Instrument == "indexing.duration");
        Assert.Contains("result=transient", duration.Tags, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 向量阶段永久失败应记录embedding原因与failed耗时()
    {
        _embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>())
            .Returns(new AiEmbeddingResult(ModelKey, 1,
                Enumerable.Range(0, 1).Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 }).ToArray()));
        using var metrics = new AiKnowledgeMetricsRecorder();

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        Assert.Contains(metrics.Counters,
            item => item.Instrument == "indexing.failed.count"
                && item.Tags.Contains("reason=embedding", StringComparison.Ordinal));
        var duration = Assert.Single(metrics.Histograms, item => item.Instrument == "indexing.duration");
        Assert.Contains("result=failed", duration.Tags, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 纯图形空区域应生成语义占位分段并对关键词回退向量化()
    {
        ///：空正文的 Figure 区域也要有可检索的分段，
        // 且描述只进展位/关键词通道，绝不进 Content（否则引用会把模型的话当原文）。
        var sections = new List<DocumentSection>
        {
            new("第一段正文。" + new string('甲', 120), Page: 1),
            new(string.Empty, Kind: DocumentSectionKind.Figure, Page: 1,
                RegionLabel: "image", SemanticDescription: "系统架构示意图，包含接入层与存储层")
        };
        var extractedText = string.Join("\n", sections.Select(section => section.Text));
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok(extractedText, sections));
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer().IndexAsync(DocumentId));

        var placeholder = Assert.Single(completed!.Chunks, chunk => chunk.Content.Length == 0);
        Assert.Equal(AiKnowledgeChunk.SemanticSourceRegionDescription, placeholder.SemanticSource);
        Assert.Contains("系统架构示意图", placeholder.Keywords!);
        Assert.DoesNotContain(completed.Chunks,
            chunk => chunk.Content.Contains("系统架构示意图", StringComparison.Ordinal));
        // 空正文块不得把空串喂给 embedding：本次调用里必须出现回退后的关键词文本。
        await _embeddingClient.Received().EmbedAsync(ModelKey,
            Arg.Is<IReadOnlyList<string>>(
                texts => texts.Any(text => text.Contains("系统架构示意图", StringComparison.Ordinal))),
            Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 外部提供程序应只准备本地代次并交给同步队列()
    {
        Assert.True(await CreateIndexer(AiVectorStoreOptions.Qdrant).IndexAsync(DocumentId));

        await _mediator.Received(1).Send(Arg.Is<PrepareExternalAiKnowledgeDocumentCommand>(command =>
            command.Target.TargetId == 900 && command.Target.Provider == AiVectorStoreOptions.Qdrant
            && command.Target.Generation == _lease.Generation && command.Chunks.Count == 2),
            Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 扫描PDF应标记失败且不调用向量服务()
    {
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Fail("该 PDF 未包含可提取的文本（可能是扫描件）")
                with { UnreadablePages = [1], OcrFailureKind = DocumentOcrFailureKind.NoTextFound });

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        // NoTextFound 会追加「改增强档重跑」的操作指引，因此错误文案断言用包含。
        await _mediator.Received(1).Send(Arg.Is<FailAiKnowledgeDocumentCommand>(command =>
            command.Lease == _lease
            && command.Error!.Contains("该 PDF 未包含可提取的文本（可能是扫描件）")
            && command.OcrFailureKind == DocumentOcrFailureKind.NoTextFound),
            Arg.Any<CancellationToken>());
        await _embeddingClient.DidNotReceive().EmbedAsync(Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 连接断开类瞬态故障应保留租约而不标记文档失败()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromException<bool>(
                new InvalidOperationException("Connection must be Open; current state is Broken")));

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.DidNotReceive().Send(Arg.Any<FailAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 观察到取消请求应在收口后退出且不发失败通知()
    {
        // 抢占后首个检查点即命中取消：不解析、不 embedding、不发布。
        _leaseStore.IsCancelRequestedAsync(DocumentId, _lease.Generation, _lease.RunId, Arg.Any<CancellationToken>())
            .Returns(true);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CancelAiKnowledgeIndexCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.Received(1).Send(
            Arg.Is<CancelAiKnowledgeIndexCommand>(command => command.Lease == _lease),
            Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<FailAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
        await _embeddingClient.DidNotReceive().EmbedAsync(Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 取消请求在批次边界生效并丢弃已算向量()
    {
        // 抢占后、解析后、分段后三个检查点均未取消；首个 embedding 批次完成后命中取消。
        _leaseStore.IsCancelRequestedAsync(DocumentId, _lease.Generation, _lease.RunId, Arg.Any<CancellationToken>())
            .Returns(false, false, false, true);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CancelAiKnowledgeIndexCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        // 只跑了第一批：第二批不会继续消耗模型成本。
        await _embeddingClient.Received(1).EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Any<CancelAiKnowledgeIndexCommand>(), Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 取消收口写库失败应保留取消语义且不升级为索引失败()
    {
        _leaseStore.IsCancelRequestedAsync(DocumentId, _lease.Generation, _lease.RunId, Arg.Any<CancellationToken>())
            .Returns(true);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CancelAiKnowledgeIndexCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromException<bool>(
                new InvalidOperationException("Connection must be Open; current state is Broken")));

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        // 取消收口失败由租约到期后的下一轮兜底，不能转成文档失败/失败通知。
        await _mediator.DidNotReceive().Send(Arg.Any<FailAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档被字符上限截断应标记失败并提示上限()
    {
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("截断正文", truncated: true));

        Assert.False(await CreateIndexer(rag: new AiRagOptions
        {
            MaxDocumentChars = 1234,
            ChunkTargetChars = 100,
            ChunkOverlapChars = 20,
            EmbeddingBatchSize = 1
        }).IndexAsync(DocumentId));

        await _mediator.Received(1).Send(Arg.Is<FailAiKnowledgeDocumentCommand>(command =>
            command.Error.Contains("1234") && command.Error.Contains("字符上限")),
            Arg.Any<CancellationToken>());
        await _embeddingClient.DidNotReceive().EmbedAsync(Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 部分页不可读仍有可读内容时应照常建索引()
    {
        var extracted = DocumentTextResult.Ok("第一页正文", [new DocumentSection("第一页正文", Page: 1)])
            with { UnreadablePages = [2], Note = "第 2 页未能识别文字，内容可能不完整" };
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(extracted);

        Assert.True(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.DidNotReceive().Send(Arg.Any<FailAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task Embedding数量或维度错误应标记失败且不提交分段(int dimension, int count)
    {
        _embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>())
            .Returns(new AiEmbeddingResult(ModelKey, dimension,
                Enumerable.Range(0, count).Select(_ => (ReadOnlyMemory<float>)new float[] { 1, 0 }).ToArray()));

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.Received(1).Send(Arg.Is<FailAiKnowledgeDocumentCommand>(command =>
            command.Error == "Embedding 返回数量或维度与模型配置不一致"), Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 模型缺失或停用应拒绝索引()
    {
        _modelCatalog.FindAsync(ModelKey, Arg.Any<CancellationToken>()).Returns((AiModelCatalogItem?)null);

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.Received(1).Send(Arg.Is<FailAiKnowledgeDocumentCommand>(command =>
            command.Error == "Embedding 模型不存在"), Arg.Any<CancellationToken>());
        await _fileReader.DidNotReceive().ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 租约抢占失败不应读取文件或向量化()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiKnowledgeIndexLease?>(null));

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _fileReader.DidNotReceive().ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _embeddingClient.DidNotReceive().EmbedAsync(Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 取消应向上传播且不把文档写成失败()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        _embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<AiEmbeddingResult>(cancellation.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateIndexer().IndexAsync(DocumentId, cancellation.Token));

        await _mediator.DidNotReceive().Send(Arg.Any<FailAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 旧代次完成冲突应静默放弃且不覆盖为失败()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromException<bool>(new ConcurrencyConflictException()));

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.DidNotReceive().Send(Arg.Any<FailAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 父子分块应物化隐藏父行且父行不参与向量化()
    {
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });
        var rag = new AiRagOptions
        {
            ParentChildEnabled = true,
            ChunkTargetChars = 100,
            ChunkOverlapChars = 0,
            ParentChunkTargetChars = 300,
            EmbeddingBatchSize = 1
        };

        Assert.True(await CreateIndexer(rag: rag).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        var hidden = completed.Chunks.Where(chunk => !chunk.IsVisible).ToArray();
        var visible = completed.Chunks.Where(chunk => chunk.IsVisible).ToArray();
        Assert.NotEmpty(hidden);
        Assert.NotEmpty(visible);
        Assert.All(hidden, chunk =>
        {
            Assert.Equal(0, chunk.Vector.Length);
            Assert.Equal(0, chunk.TokenCount);
            Assert.False(string.IsNullOrEmpty(chunk.ParentKey));
        });
        Assert.All(visible, chunk =>
        {
            Assert.True(chunk.Vector.Length > 0);
            Assert.False(string.IsNullOrEmpty(chunk.ParentKey));
            Assert.Equal(
                MudAdmin.Infrastructure.Abstractions.Text.TokenCounter.Count(
                    rag.ChunkTokenizerModel, chunk.Content),
                chunk.TokenCount);
        });
        // 每个隐藏父行都存在共享同一父块键的可见子行（提升关系成立）。
        var visibleKeys = visible.Select(chunk => chunk.ParentKey).ToHashSet();
        Assert.All(hidden, chunk => Assert.Contains(chunk.ParentKey, visibleKeys));
        // 隐藏父行不进入 embedding：调用次数 = 可见子块数 + 1 次文件名加权向量。
        await _embeddingClient.Received(visible.Length + 1).EmbedAsync(ModelKey,
            Arg.Is<IReadOnlyList<string>>(texts => texts.Count == 1), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 知识库级父子开关应覆盖全局配置并计入索引()
    {
        _knowledge.ChangeParentChild(true);
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });
        var rag = new AiRagOptions
        {
            ParentChildEnabled = false,
            ChunkTargetChars = 100,
            ChunkOverlapChars = 0,
            ParentChunkTargetChars = 300,
            EmbeddingBatchSize = 1
        };

        Assert.True(await CreateIndexer(rag: rag).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Contains(completed.Chunks, chunk => !chunk.IsVisible);
    }

    [Fact]
    public async Task 知识库级分块覆盖应改变实际分段粒度()
    {
        // 全局目标 100 → 150 字正文切 2 段；知识库覆盖为 300 后整篇只应切 1 段。
        _knowledge.ChangeChunkSizing(300, 0);
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer().IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Equal([1], completed.Chunks.Select(chunk => chunk.ChunkNo).ToArray());
    }

    [Fact]
    public async Task 知识库级分块覆盖非法时应把文档标记为失败()
    {
        _knowledge.ChangeChunkSizing(200, 200);

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.Received(1).Send(Arg.Is<FailAiKnowledgeDocumentCommand>(command =>
            command.Error.Contains("分块重叠字符数")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 分块增强结果应落到索引分段与文档注记()
    {
        var enhancer = Substitute.For<IAiKnowledgeChunkEnhancer>();
        enhancer.EnhanceAsync(Arg.Any<AiKnowledgeChunkEnhanceRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeChunkEnhanceResult(
            [
                new AiKnowledgeChunkEnhancement("关键词A", "问题1\n问题2"),
                new AiKnowledgeChunkEnhancement(null, null)
            ], "部分分块增强失败"));
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(enhancer: enhancer).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Equal("关键词A", completed.Chunks[0].Keywords);
        Assert.Equal("问题1\n问题2", completed.Chunks[0].Questions);
        Assert.Null(completed.Chunks[1].Keywords);
        Assert.Equal("部分分块增强失败", completed.EnhanceNote);
    }

    [Fact]
    public async Task 分块增强异常不应击穿索引()
    {
        var enhancer = Substitute.For<IAiKnowledgeChunkEnhancer>();
        enhancer.EnhanceAsync(Arg.Any<AiKnowledgeChunkEnhanceRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AiKnowledgeChunkEnhanceResult>(
                new InvalidOperationException("增强服务不可用")));
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(enhancer: enhancer).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Contains("分块增强异常", completed.EnhanceNote);
        Assert.All(completed.Chunks, chunk => Assert.Null(chunk.Keywords));
    }

    [Fact]
    public async Task 成功索引应把OCR诊断写进完成命令()
    {
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok(new string('文', 150))
                with { OcrPages = [2, 5], UnreadablePages = [3] });
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer().IndexAsync(DocumentId));

        Assert.NotNull(completed?.Diagnostics);
        Assert.True(completed!.Diagnostics!.OcrApplied);
        Assert.Equal("2,5", completed.Diagnostics.OcrPages);
        Assert.Equal("3", completed.Diagnostics.UnreadablePages);
    }

    [Fact]
    public async Task 增强识别模式应按更高OCR预算解析()
    {
        _document.Reprocess(Now, AiKnowledgeOcrMode.Enhanced);
        DocumentExtractionLimits? captured = null;
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<DocumentExtractionLimits>();
                return Task.FromResult(DocumentTextResult.Ok(new string('文', 150)));
            });

        Assert.True(await CreateIndexer(rag: new AiRagOptions
        {
            MaxPdfPages = 500,
            PdfOcrMaxPages = 30,
            PdfOcrBudgetSeconds = 20,
            ChunkTargetChars = 100,
            ChunkOverlapChars = 20,
            EmbeddingBatchSize = 1
        }).IndexAsync(DocumentId));

        Assert.NotNull(captured);
        Assert.Equal(300, captured!.MaxOcrPages);
        Assert.Equal(300, captured.OcrBudgetSeconds);
        Assert.Equal(300, captured.RenderDpi);
    }

    [Fact]
    public async Task 增强识别的页数预算不应超过PDF解析页数()
    {
        _document.Reprocess(Now, AiKnowledgeOcrMode.Enhanced);
        DocumentExtractionLimits? captured = null;
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<DocumentExtractionLimits>();
                return Task.FromResult(DocumentTextResult.Ok(new string('文', 150)));
            });

        Assert.True(await CreateIndexer(rag: new AiRagOptions
        {
            MaxPdfPages = 50,
            ChunkTargetChars = 100,
            ChunkOverlapChars = 20,
            EmbeddingBatchSize = 1
        }).IndexAsync(DocumentId));

        Assert.Equal(50, captured!.MaxOcrPages);
    }

    [Fact]
    public async Task 引擎不可用失败应追加检查模型指引()
    {
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Fail("该 PDF 未包含可提取的文本（可能是扫描件或截图）")
                with { OcrFailureKind = DocumentOcrFailureKind.EngineUnavailable });

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.Received(1).Send(Arg.Is<FailAiKnowledgeDocumentCommand>(command =>
            command.Error.Contains("OCR 模型")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 识别无产出失败应提示增强识别重跑()
    {
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "文件.txt",
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Fail("该 PDF 未包含可提取的文本（可能是扫描件或截图）")
                with { OcrFailureKind = DocumentOcrFailureKind.NoTextFound });

        Assert.False(await CreateIndexer().IndexAsync(DocumentId));

        await _mediator.Received(1).Send(Arg.Is<FailAiKnowledgeDocumentCommand>(command =>
            command.Error.Contains("「增强」后重跑")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 视觉档应对不可读页调用视觉转录并写回分段()
    {
        var lease = UseVisionLease();
        _document.Reprocess(Now, AiKnowledgeOcrMode.Vision);
        _knowledge.ChangeVisualModel("qwen-vl");
        var renderer = Substitute.For<IDocumentPageRenderer>();
        renderer.RenderAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<IReadOnlyList<int>>(), 150,
                Arg.Any<CancellationToken>())
            .Returns([new DocumentPageImage(2, "image/png", [1, 2, 3])]);
        var transcriber = Substitute.For<IAiKnowledgeVisionTranscriber>();
        transcriber.TranscribeAsync(Arg.Any<long>(), "qwen-vl", lease.FileName,
                Arg.Any<IReadOnlyList<DocumentPageImage>>(), Arg.Any<CancellationToken>())
            .Returns(new AiVisionTranscriptionResult("第二页转录文本", null));
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("第一页正文", [new DocumentSection("第一页正文", Page: 1)])
                with { UnreadablePages = [2] });
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(rag: VisionRag(), visionTranscriber: transcriber, pageRenderer: renderer)
            .IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Contains(completed!.Chunks, chunk => chunk.Content.Contains("第二页转录文本"));
        // 已渲染页从不可读诊断移除，避免列表继续误报。
        Assert.Null(completed.Diagnostics!.UnreadablePages);
    }

    [Fact]
    public async Task 视觉转录总开关关闭时应保留不可读页且不调用转录()
    {
        UseVisionLease();
        _document.Reprocess(Now, AiKnowledgeOcrMode.Vision);
        var renderer = Substitute.For<IDocumentPageRenderer>();
        var transcriber = Substitute.For<IAiKnowledgeVisionTranscriber>();
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("第一页正文", [new DocumentSection("第一页正文", Page: 1)])
                with { UnreadablePages = [2] });
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(rag: VisionRag(enabled: false), visionTranscriber: transcriber,
            pageRenderer: renderer).IndexAsync(DocumentId));

        await renderer.DidNotReceive().RenderAsync(Arg.Any<ReadOnlyMemory<byte>>(),
            Arg.Any<IReadOnlyList<int>>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await transcriber.DidNotReceive().TranscribeAsync(Arg.Any<long>(), Arg.Any<string?>(),
            Arg.Any<string>(), Arg.Any<IReadOnlyList<DocumentPageImage>>(), Arg.Any<CancellationToken>());
        Assert.NotNull(completed);
        Assert.Equal("2", completed!.Diagnostics!.UnreadablePages);
        Assert.Contains("视觉转录总开关已关闭", completed.EnhanceNote);
    }

    [Fact]
    public async Task 视觉转录失败应降级为保留不可读页()
    {
        UseVisionLease();
        _document.Reprocess(Now, AiKnowledgeOcrMode.Vision);
        var renderer = Substitute.For<IDocumentPageRenderer>();
        renderer.RenderAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<IReadOnlyList<int>>(), 150,
                Arg.Any<CancellationToken>())
            .Returns([new DocumentPageImage(2, "image/png", [1, 2, 3])]);
        var transcriber = Substitute.For<IAiKnowledgeVisionTranscriber>();
        transcriber.TranscribeAsync(Arg.Any<long>(), Arg.Any<string?>(), Arg.Any<string>(),
                Arg.Any<IReadOnlyList<DocumentPageImage>>(), Arg.Any<CancellationToken>())
            .Returns(AiVisionTranscriptionResult.Fail("视觉模型额度不足"));
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("第一页正文", [new DocumentSection("第一页正文", Page: 1)])
                with { UnreadablePages = [2] });
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(rag: VisionRag(), visionTranscriber: transcriber, pageRenderer: renderer)
            .IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Equal("2", completed!.Diagnostics!.UnreadablePages);
        Assert.Contains("视觉模型额度不足", completed.EnhanceNote);
    }

    [Fact]
    public async Task 视觉档非PDF文件应跳过转录()
    {
        _document.Reprocess(Now, AiKnowledgeOcrMode.Vision);
        var renderer = Substitute.For<IDocumentPageRenderer>();
        var transcriber = Substitute.For<IAiKnowledgeVisionTranscriber>();
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("第一页正文", [new DocumentSection("第一页正文", Page: 1)])
                with { UnreadablePages = [2] });
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(rag: VisionRag(), visionTranscriber: transcriber, pageRenderer: renderer)
            .IndexAsync(DocumentId));

        await renderer.DidNotReceive().RenderAsync(Arg.Any<ReadOnlyMemory<byte>>(),
            Arg.Any<IReadOnlyList<int>>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Assert.NotNull(completed);
        Assert.Contains("仅 PDF 支持视觉转录", completed!.EnhanceNote);
    }

    [Fact]
    public async Task 演示预设单页超软上限应写入文档注记()
    {
        _knowledge.ChangeChunkingPreset("presentation");
        var pageText = new string('文', 150);
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok(pageText, [new DocumentSection(pageText, Page: 1)]));
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });
        var rag = new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 0,
            EmbeddingBatchSize = 1,
            PageChunkSoftLimit = 50
        };

        Assert.True(await CreateIndexer(rag: rag).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Contains("第 1 页", completed!.EnhanceNote);
        Assert.Contains("单页软上限 50", completed.EnhanceNote);
    }

    [Fact]
    public async Task qa预设应写入真实问题并关闭假设问题生成()
    {
        _knowledge.ChangeChunkingPreset("qa");
        _knowledge.AutoQuestions = true;
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("问题甲\t答案甲\n问题乙\t答案乙"));
        var enhancer = Substitute.For<IAiKnowledgeChunkEnhancer>();
        AiKnowledgeChunkEnhanceRequest? captured = null;
        enhancer.EnhanceAsync(Arg.Do<AiKnowledgeChunkEnhanceRequest>(request => captured = request),
                Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeChunkEnhanceResult(Array.Empty<AiKnowledgeChunkEnhancement>()));
        CompleteAiKnowledgeDocumentCommand? completed = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                completed = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        Assert.True(await CreateIndexer(enhancer: enhancer).IndexAsync(DocumentId));

        Assert.NotNull(completed);
        Assert.Equal(2, completed!.Chunks.Count);
        Assert.Equal("问题甲", completed.Chunks[0].Questions);
        Assert.NotNull(captured);
        Assert.False(captured!.AutoQuestions);
        Assert.All(captured.Contents, content => Assert.StartsWith("问题：", content, StringComparison.Ordinal));
    }

    /// <summary>视觉档测试用 PDF 租约：Vision 只对 .pdf 生效，默认租约的文件名是 .txt。</summary>
    private AiKnowledgeIndexLease UseVisionLease()
    {
        var lease = new AiKnowledgeIndexLease(DocumentId, KnowledgeId, 300, "文件.pdf",
            "application/pdf", 150, 1, 1, Now.AddMinutes(5), "run-1");
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiKnowledgeIndexLease?>(lease));
        return lease;
    }

    private static AiRagOptions VisionRag(bool enabled = true) => new()
    {
        ChunkTargetChars = 100,
        ChunkOverlapChars = 20,
        EmbeddingBatchSize = 1,
        VisionTranscriptionEnabled = enabled,
        VisionBudgetSeconds = 0
    };

    private AiKnowledgeIndexer CreateIndexer(string provider = AiVectorStoreOptions.BuiltIn, AiRagOptions? rag = null,
        IAiKnowledgeChunkEnhancer? enhancer = null, IAiKnowledgeVisionTranscriber? visionTranscriber = null,
        IDocumentPageRenderer? pageRenderer = null)
    {
        rag ??= new AiRagOptions
        {
            ChunkTargetChars = 100,
            ChunkOverlapChars = 20,
            EmbeddingBatchSize = 1
        };
        var options = Options.Create(rag);
        return AiKnowledgeComposition.CreateIndexer(_store, _documentStore, _leaseStore, _fileReader,
            _textExtractor, _embeddingClient, _modelCatalog, _mediator, _idGenerator,
            new MudAdmin.Modules.AiKnowledge.Application.Chunking.KnowledgeChunker(options), options,
            Options.Create(new AiVectorStoreOptions { Provider = provider }),
            chunkEnhancer: enhancer, visionTranscriber: visionTranscriber, pageRenderer: pageRenderer);
    }
}
