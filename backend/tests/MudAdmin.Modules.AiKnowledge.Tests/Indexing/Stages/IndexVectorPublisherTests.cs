using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexVectorPublisherTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";
    private static readonly DateTime Now = new(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);

    private readonly IAiKnowledgeStore _store = Substitute.For<IAiKnowledgeStore>();
    private readonly IAiKnowledgeDocumentStore _documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IIdGenerator _idGenerator = Substitute.For<IIdGenerator>();
    private readonly AiKnowledgeIndexLease _lease;
    private readonly AiKnowledgeIndexRunContext _context;

    public IndexVectorPublisherTests()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        var document = AiKnowledgeDocument.Create(KnowledgeId, 300, "文件.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        _lease = new AiKnowledgeIndexLease(DocumentId, KnowledgeId, 300, "文件.txt", "text/plain", 10, 1, 1,
            Now.AddMinutes(5), "run-1");
        _context = new AiKnowledgeIndexRunContext(DocumentId, CancellationToken.None)
        {
            Document = document,
            Knowledge = knowledge,
            Lease = _lease,
            Digest = "digest-1"
        };
        _idGenerator.NextId().Returns(900);
    }

    [Fact]
    public async Task 发布应构造集合与目标快照并走完成命令()
    {
        CompleteAiKnowledgeDocumentCommand? captured = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                captured = call.Arg<CompleteAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(true);
            });
        var publisher = CreatePublisher(AiVectorStoreOptions.BuiltIn);

        var published = await publisher.PublishAsync(_context,
            [new AiKnowledgeIndexChunk(1, "正文", 2, new ReadOnlyMemory<float>(new float[] { 1, 0 }))],
            2, "注记", "{}", null, "digest-1", null!, reused: false, baseline: null, CancellationToken.None);

        Assert.True(published);
        Assert.NotNull(captured);
        Assert.Equal("prefix_knowledge_100", captured!.Target.Collection);
        Assert.Equal(900, captured.Target.TargetId);
        Assert.Equal(2, captured.Target.Dimension);
        Assert.Equal("digest-1", captured.IndexDigest);
        Assert.Equal("注记", captured.EnhanceNote);
        Assert.Equal("{}", captured.MetaFieldsJson);
    }

    [Fact]
    public async Task 外部向量库发布应走Prepare命令且复用分支仍透传原摘要()
    {
        PrepareExternalAiKnowledgeDocumentCommand? captured = null;
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<PrepareExternalAiKnowledgeDocumentCommand>(),
                Arg.Any<CancellationToken>()),
            call =>
            {
                captured = call.Arg<PrepareExternalAiKnowledgeDocumentCommand>();
                return ValueTask.FromResult(1L);
            });
        var publisher = CreatePublisher(AiVectorStoreOptions.Qdrant);

        var published = await publisher.PublishAsync(_context, [], 2, "旧注记", "{}", null, "digest-1",
            null!, reused: true, baseline: null, CancellationToken.None);

        Assert.True(published);
        Assert.NotNull(captured);
        Assert.Equal(AiVectorStoreOptions.Qdrant, captured!.Target.Provider);
        Assert.Equal("digest-1", captured.IndexDigest);
    }

    private IndexVectorPublisher CreatePublisher(string provider)
    {
        var vectorOptions = Options.Create(new AiVectorStoreOptions
        {
            Provider = provider,
            CollectionPrefix = "prefix_"
        });
        var coordinator = new IndexLeaseCoordinator(_documentStore, _store,
            Substitute.For<IAiKnowledgeChunkPipelineStore>(), _mediator,
            NullLogger<IndexLeaseCoordinator>.Instance);
        return new IndexVectorPublisher(coordinator, _idGenerator, vectorOptions,
            NullLogger<IndexVectorPublisher>.Instance);
    }
}
