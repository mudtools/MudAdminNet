using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests;

public sealed class AiKnowledgeVectorSynchronizerTests
{
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IAiVectorStoreResolver _resolver = Substitute.For<IAiVectorStoreResolver>();
    private readonly AiKnowledgeVectorSynchronizer _synchronizer;

    public AiKnowledgeVectorSynchronizerTests()
    {
        _synchronizer = new AiKnowledgeVectorSynchronizer(_mediator, _resolver,
            Options.Create(new AiRagOptions { VectorSyncBatchSize = 1 }),
            NullLogger<AiKnowledgeVectorSynchronizer>.Instance);
    }

    [Fact]
    public async Task 已确认远端写入后本地发布不得再解析提供程序()
    {
        var work = Work(false);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiVectorOutboxWork?>(work));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<PublishVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));

        var result = await _synchronizer.SynchronizeBatchAsync();

        Assert.Equal((1, 0), result);
        await _resolver.DidNotReceive().ResolveAsync(Arg.Any<AiVectorTargetSnapshot>(), Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<MarkVectorUpsertedCommand>(), Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Any<PublishVectorOutboxCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 尚未确认远端写入时必须先解析提供程序并完成写入()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()).Returns(work);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<MarkVectorUpsertedCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<PublishVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _resolver.ResolveAsync(work.Target, Arg.Any<CancellationToken>()).Returns(store);

        var result = await _synchronizer.SynchronizeBatchAsync();

        Assert.Equal((1, 0), result);
        await _resolver.Received(1).ResolveAsync(work.Target, Arg.Any<CancellationToken>());
        await store.Received(1).EnsureCollectionAsync(Arg.Any<AiVectorCollectionSpec>(), Arg.Any<CancellationToken>());
        await store.Received(1).UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Any<MarkVectorUpsertedCommand>(), Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Any<PublishVectorOutboxCommand>(), Arg.Any<CancellationToken>());
    }

    private static AiVectorOutboxWork Work(bool requiresUpsert)
    {
        var target = new AiVectorTargetSnapshot(500, 100, 200, 1, 1, "Fake", "collection", 2, "embedding");
        return new AiVectorOutboxWork(500, 1, "owner", DateTime.UnixEpoch, target, [], requiresUpsert);
    }
}
