using System.Threading;

using Mediator;

using Microsoft.Extensions.DependencyInjection;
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
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.Modules.AiKnowledge.Jobs;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
namespace MudAdmin.Modules.AiKnowledge.Tests.Jobs;

public sealed class AiKnowledgeIndexDispatcherTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const string ModelKey = "embedding";
    private static readonly DateTime Now = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    private readonly IAiKnowledgeStore _store = Substitute.For<IAiKnowledgeStore>();
    private readonly IAiKnowledgeDocumentStore _documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
    private readonly IAiKnowledgeIndexLeaseStore _leaseStore = Substitute.For<IAiKnowledgeIndexLeaseStore>();
    private readonly IStoredFileReader _fileReader = Substitute.For<IStoredFileReader>();
    private readonly IDocumentTextExtractor _textExtractor = Substitute.For<IDocumentTextExtractor>();
    private readonly IEmbeddingClient _embeddingClient = Substitute.For<IEmbeddingClient>();
    private readonly IAiModelCatalog _modelCatalog = Substitute.For<IAiModelCatalog>();
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IOptions<AiRagOptions> _options = Options.Create(new AiRagOptions());
    private ServiceProvider? _provider;

    public AiKnowledgeIndexDispatcherTests()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        _store.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(knowledge);
        _documentStore.GetDocumentAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var documentId = call.Arg<long>();
            var document = AiKnowledgeDocument.Create(KnowledgeId, documentId + 100, $"文件{documentId}.txt",
                "text/plain", 10, 1, $"T{Guid.NewGuid():N}");
            document.Id = documentId;
            return document;
        });
        _modelCatalog.FindAsync(ModelKey, Arg.Any<CancellationToken>()).Returns(
            new AiModelCatalogItem(1, ModelKey, "Embedding", AiModelTypes.Embedding, false, true, 60, 2));
        _textExtractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("有效知识文本"));
        ReadOnlyMemory<float> vector = new float[] { 1, 0 };
        _embeddingClient.EmbedAsync(ModelKey, Arg.Any<IReadOnlyList<string>>(), Arg.Any<AiUsageContext?>(),
            Arg.Any<CancellationToken>())
            .Returns(new AiEmbeddingResult(ModelKey, 2, [vector]));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            call =>
            {
                var documentId = call.Arg<ClaimAiKnowledgeDocumentCommand>().DocumentId;
                var lease = new AiKnowledgeIndexLease(documentId, KnowledgeId, documentId + 100,
                    $"文件{documentId}.txt", "text/plain", 10, 1, 1, Now.AddMinutes(5), $"run-{documentId}");
                return ValueTask.FromResult<AiKnowledgeIndexLease?>(lease);
            });
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailAiKnowledgeDocumentCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _fileReader.ReadAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent(new byte[10], "text/plain", "文件.txt", 1));
    }

    [Fact]
    public async Task 派发应按队列顺序逐篇执行索引()
    {
        var channel = new AiKnowledgeIndexRequestChannel();
        var dispatcher = CreateDispatcher(channel);
        using var stopping = new CancellationTokenSource();

        await dispatcher.StartAsync(stopping.Token);
        await channel.EnqueueAsync(100);
        await channel.EnqueueAsync(101);
        await WaitUntilAsync(() => CompletedCount() == 2);
        await dispatcher.StopAsync(CancellationToken.None);
        await DrainAsync(dispatcher);

        await _mediator.Received(1).Send(Arg.Is<ClaimAiKnowledgeDocumentCommand>(command =>
            command.DocumentId == 100), Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Is<ClaimAiKnowledgeDocumentCommand>(command =>
            command.DocumentId == 101), Arg.Any<CancellationToken>());
        await _mediator.Received(2).Send(Arg.Any<CompleteAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
        // 单读者串行消费：先入队者先被抢占，不允许并发交错。
        var claimedOrder = _mediator.ReceivedCalls()
            .Select(call => call.GetArguments()[0])
            .OfType<ClaimAiKnowledgeDocumentCommand>()
            .Select(command => command.DocumentId)
            .ToArray();
        Assert.Equal([100L, 101L], claimedOrder);
    }

    [Fact]
    public async Task 派发单篇索引应抢占租约并完成()
    {
        var dispatcher = CreateDispatcher(new AiKnowledgeIndexRequestChannel());

        await dispatcher.DispatchAsync(100, CancellationToken.None);

        await _mediator.Received(1).Send(Arg.Is<ClaimAiKnowledgeDocumentCommand>(command =>
            command.DocumentId == 100), Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Is<CompleteAiKnowledgeDocumentCommand>(command =>
            command.Lease.DocumentId == 100), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 派发遇到执行入口故障应隔离异常且不向调用方抛出()
    {
        // 作用域内没有注册索引器：执行入口解析失败，派发侧必须吞掉以免中断整个后台消费循环。
        var services = new ServiceCollection();
        _provider = services.BuildServiceProvider();
        var dispatcher = new AiKnowledgeIndexDispatcher(new AiKnowledgeIndexRunner(new TestScopeFactory(_provider)),
            new AiKnowledgeIndexRequestChannel(), NullLogger<AiKnowledgeIndexDispatcher>.Instance);

        var exception = await Record.ExceptionAsync(() => dispatcher.DispatchAsync(100, CancellationToken.None));

        Assert.Null(exception);
    }

    private int CompletedCount() => _mediator.ReceivedCalls()
        .Count(call => call.GetMethodInfo().Name == nameof(IMediator.Send)
            && call.GetArguments()[0] is CompleteAiKnowledgeDocumentCommand);

    private AiKnowledgeIndexDispatcher CreateDispatcher(AiKnowledgeIndexRequestChannel channel)
    {
        var indexer = AiKnowledgeComposition.CreateIndexer(_store, _documentStore, _leaseStore, _fileReader,
            _textExtractor, _embeddingClient, _modelCatalog, _mediator, Substitute.For<IIdGenerator>(),
            new KnowledgeChunker(_options), _options,
            Options.Create(new AiVectorStoreOptions()));
        var services = new ServiceCollection();
        services.AddSingleton(_mediator);
        services.AddSingleton(indexer);
        _provider = services.BuildServiceProvider();
        var scopeFactory = new TestScopeFactory(_provider);
        return new AiKnowledgeIndexDispatcher(new AiKnowledgeIndexRunner(scopeFactory), channel,
            NullLogger<AiKnowledgeIndexDispatcher>.Instance);
    }

    private static async Task DrainAsync(AiKnowledgeIndexDispatcher dispatcher)
    {
        if (dispatcher.ExecuteTask is { IsCompleted: false } task)
        {
            try
            {
                await task;
            }
            catch (OperationCanceledException)
            {
                // 宿主停止语义：后台循环随停止令牌以取消结束，属预期。
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 10_000)
    {
        var deadline = Environment.TickCount64 + timeoutMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                throw new TimeoutException("等待派发完成超时");
            }
            await Task.Delay(50);
        }
    }

    public void Dispose() => _provider?.Dispose();

    private sealed class TestScopeFactory(IServiceProvider provider) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => provider.CreateScope();

        public AsyncServiceScope CreateAsyncScope() => new(CreateScope());
    }
}
