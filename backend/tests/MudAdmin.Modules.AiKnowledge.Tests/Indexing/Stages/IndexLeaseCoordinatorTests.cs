using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexLeaseCoordinatorTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";
    private static readonly DateTime Now = new(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);

    private readonly IAiKnowledgeStore _store = Substitute.For<IAiKnowledgeStore>();
    private readonly IAiKnowledgeDocumentStore _documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly AiKnowledgeBase _knowledge;
    private readonly AiKnowledgeDocument _document;
    private readonly AiKnowledgeIndexLease _lease;

    public IndexLeaseCoordinatorTests()
    {
        _knowledge = AiKnowledgeBase.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        _knowledge.Id = KnowledgeId;
        _document = AiKnowledgeDocument.Create(KnowledgeId, 300, "文件.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        _document.Id = DocumentId;
        _lease = new AiKnowledgeIndexLease(DocumentId, KnowledgeId, 300, "文件.txt", "text/plain", 10, 1, 1,
            Now.AddMinutes(5), "run-1");
        _store.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(_knowledge);
        _documentStore.GetDocumentAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(_document);
    }

    [Fact]
    public async Task 抢占失败且文档已失败时应返回重试耗尽通知()
    {
        _document.Status = AiKnowledgeDocumentStatus.Failed;
        _document.LastError = "已达最大重试次数";
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiKnowledgeIndexLease?>(null));

        var coordinator = CreateCoordinator();
        var outcome = await coordinator.LoadAndClaimAsync(DocumentId, CancellationToken.None);

        Assert.False(outcome.Claimed);
        Assert.NotNull(outcome.FailureNotice);
        Assert.Equal(DocumentId, outcome.FailureNotice!.Document.Id);
        Assert.Equal("已达最大重试次数", outcome.FailureNotice.Reason);
    }

    [Fact]
    public async Task 抢占失败且文档仍处理中时不应误发失败通知()
    {
        _document.Status = AiKnowledgeDocumentStatus.Processing;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiKnowledgeIndexLease?>(null));

        var outcome = await CreateCoordinator().LoadAndClaimAsync(DocumentId, CancellationToken.None);

        Assert.False(outcome.Claimed);
        Assert.Null(outcome.FailureNotice);
    }

    [Fact]
    public async Task 文档或知识库缺失或停用时不应发送抢占命令()
    {
        _documentStore.GetDocumentAsync(DocumentId, Arg.Any<CancellationToken>()).Returns((AiKnowledgeDocument?)null);

        Assert.False((await CreateCoordinator().LoadAndClaimAsync(DocumentId, CancellationToken.None)).Claimed);
        await _mediator.DidNotReceive().Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());

        _documentStore.GetDocumentAsync(DocumentId, Arg.Any<CancellationToken>()).Returns(_document);
        _knowledge.Status = AiKnowledgeStatus.Disabled;
        Assert.False((await CreateCoordinator().LoadAndClaimAsync(DocumentId, CancellationToken.None)).Claimed);
        await _mediator.DidNotReceive().Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 内置向量库完成应发送Complete命令并透传摘要诊断()
    {
        var chunks = SampleChunks();
        var target = Target(AiVectorStoreOptions.BuiltIn);
        var diagnostics = AiKnowledgeExtractionDiagnostics.FromPages([], []);
        CompleteAiKnowledgeDocumentCommand? captured = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                captured = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        var completed = await CreateCoordinator().CompleteAsync(_lease, chunks, target, "注记", "{}",
            null, "digest", diagnostics, baseline: null, ct: CancellationToken.None);

        Assert.True(completed);
        Assert.NotNull(captured);
        Assert.Equal(_lease, captured!.Lease);
        Assert.Equal("注记", captured.EnhanceNote);
        Assert.Equal("{}", captured.MetaFieldsJson);
        Assert.Equal("digest", captured.IndexDigest);
        Assert.Equal(diagnostics, captured.Diagnostics);
        await _mediator.DidNotReceive().Send(Arg.Any<PrepareExternalAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 外部向量库完成应发送Prepare命令()
    {
        var target = Target(AiVectorStoreOptions.PgVector);
        PrepareExternalAiKnowledgeDocumentCommand? captured = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<PrepareExternalAiKnowledgeDocumentCommand>(),
                Arg.Any<CancellationToken>()),
            call =>
            {
                captured = call.Arg<PrepareExternalAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(1L);
            });

        var completed = await CreateCoordinator().CompleteAsync(_lease, SampleChunks(), target, null, null,
            null, "digest", null!, baseline: null, ct: CancellationToken.None);

        Assert.True(completed);
        Assert.NotNull(captured);
        Assert.Equal("digest", captured!.IndexDigest);
    }

    [Fact]
    public async Task 失败命令应带错误文案与OCR失败分类()
    {
        FailAiKnowledgeDocumentCommand? captured = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                captured = call.Arg<FailAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });

        await CreateCoordinator().FailAsync(_lease, "抽取失败", DocumentOcrFailureKind.NoTextFound,
            CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Equal("抽取失败", captured!.Error);
        Assert.Equal(DocumentOcrFailureKind.NoTextFound, captured.OcrFailureKind);
    }

    [Fact]
    public async Task 取消收口遇并发冲突应吞掉不再抛出()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CancelAiKnowledgeIndexCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromException<bool>(new ConcurrencyConflictException("已被其他路径收口")));

        await CreateCoordinator().CancelAsync(_lease, CancellationToken.None);
    }

    private IndexLeaseCoordinator CreateCoordinator()
        => new(_documentStore, _store, Substitute.For<IAiKnowledgeChunkPipelineStore>(), _mediator,
            NullLogger<IndexLeaseCoordinator>.Instance);

    private static AiKnowledgeIndexChunk[] SampleChunks() =>
        [new AiKnowledgeIndexChunk(1, "内容", 2, new ReadOnlyMemory<float>(new float[] { 1, 0 }))];

    private static AiVectorTargetSnapshot Target(string provider)
        => new(900, KnowledgeId, DocumentId, 1, 1, provider, "collection", 2, ModelKey);
}
