using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using Quartz;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Jobs;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.Jobs;

public sealed class AiKnowledgeIndexJobTests : IDisposable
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
    private readonly IJobRetryPolicy _retryPolicy = Substitute.For<IJobRetryPolicy>();
    private readonly IJobLogWriter _jobLogWriter = Substitute.For<IJobLogWriter>();
    private readonly IOptions<AiRagOptions> _options = Options.Create(new AiRagOptions());
    private ServiceProvider? _provider;

    public AiKnowledgeIndexJobTests()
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
        _retryPolicy.ExecuteAsync(Arg.Any<Func<CancellationToken, Task<JobExecutionResult>>>(),
                Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<JobExecutionResult>>>()(
                call.Arg<CancellationToken>()));
    }

    [Fact]
    public async Task 批次应隔离单文档失败并继续处理后续文档()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<GetPendingAiKnowledgeDocumentIdsQuery>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<IReadOnlyList<long>>(new long[] { 100, 101 }));
        _fileReader.ReadAsync(200, Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent(new byte[10], "text/plain", "文件100.txt", 1));
        _fileReader.ReadAsync(201, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<StoredFileContent?>(new ServiceException("知识文档原文件不存在")));
        JobLogEntry? log = null;
        _jobLogWriter.WriteAsync(Arg.Any<JobLogEntry>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            log = call.Arg<JobLogEntry>();
            return Task.CompletedTask;
        });

        await CreateJob().Execute(CreateContext());

        Assert.NotNull(log);
        Assert.Equal("0", log.Status);
        Assert.Contains("扫描 2 篇文档，成功索引 1 篇", log.Message);
        await _mediator.Received(2).Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Is<CompleteAiKnowledgeDocumentCommand>(command =>
            command.Lease.DocumentId == 100), Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Is<FailAiKnowledgeDocumentCommand>(command =>
            command.Lease.DocumentId == 101), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 抢占阶段异常也应隔离并继续后续文档()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<GetPendingAiKnowledgeDocumentIdsQuery>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<IReadOnlyList<long>>(new long[] { 100, 101 }));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(
                Arg.Is<ClaimAiKnowledgeDocumentCommand>(command => command.DocumentId == 100),
                Arg.Any<CancellationToken>()),
            _ => ValueTask.FromException<AiKnowledgeIndexLease?>(new ServiceException("抢占失败")));
        _fileReader.ReadAsync(201, Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent(new byte[10], "text/plain", "文件101.txt", 1));
        JobLogEntry? log = null;
        _jobLogWriter.WriteAsync(Arg.Any<JobLogEntry>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            log = call.Arg<JobLogEntry>();
            return Task.CompletedTask;
        });

        await CreateJob().Execute(CreateContext());

        Assert.NotNull(log);
        Assert.Equal("0", log.Status);
        Assert.Contains("成功索引 1 篇，失败 1 篇", log.Message);
        await _mediator.Received(1).Send(Arg.Is<CompleteAiKnowledgeDocumentCommand>(command =>
            command.Lease.DocumentId == 101), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 已取消任务不应抢占任何文档()
    {
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<GetPendingAiKnowledgeDocumentIdsQuery>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<IReadOnlyList<long>>(new long[] { 100 }));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<JobExecutionException>(async () =>
            await CreateJob().Execute(CreateContext(), cancellation.Token));

        await _mediator.DidNotReceive().Send(Arg.Any<ClaimAiKnowledgeDocumentCommand>(),
            Arg.Any<CancellationToken>());
    }

    private AiKnowledgeIndexJob CreateJob()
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
        return new AiKnowledgeIndexJob(NullLogger<AiKnowledgeIndexJob>.Instance, _retryPolicy,
            _jobLogWriter, scopeFactory, new AiKnowledgeIndexRunner(scopeFactory), _options);
    }

    public void Dispose() => _provider?.Dispose();

    private static IJobExecutionContext CreateContext()
    {
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<AiKnowledgeIndexJob>()
            .WithIdentity("aiKnowledgeIndex", "mudadmin").Build());
        context.MergedJobDataMap.Returns(new JobDataMap());
        return context;
    }

    private sealed class TestScopeFactory(IServiceProvider provider) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => provider.CreateScope();

        public AsyncServiceScope CreateAsyncScope() => new(CreateScope());
    }
}
