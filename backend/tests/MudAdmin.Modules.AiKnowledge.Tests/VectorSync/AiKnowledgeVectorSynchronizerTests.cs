using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.VectorSync;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.VectorSync;

public sealed class AiKnowledgeVectorSynchronizerTests
{
    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IAiVectorStoreResolver _resolver = Substitute.For<IAiVectorStoreResolver>();
    private readonly IAiKnowledgeStore _store = Substitute.For<IAiKnowledgeStore>();
    private readonly AiKnowledgeVectorSynchronizer _synchronizer;

    public AiKnowledgeVectorSynchronizerTests()
    {
        _synchronizer = new AiKnowledgeVectorSynchronizer(_mediator, _resolver, _store, null,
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

    [Fact]
    public async Task 前两次瞬时失败第三次成功时应计入成功且不重复记账()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        var failures = 2;
        store.UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>())
            .Returns(_ => failures-- > 0
                ? Task.FromException(new HttpRequestException("远端 503"))
                : Task.CompletedTask);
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
        await store.Received(3).UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>());
        // 重试不改变 outbox 记账：只发一次 MarkVectorUpserted + 一次 Publish，不发 Fail。
        await _mediator.Received(1).Send(Arg.Any<MarkVectorUpsertedCommand>(), Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Any<PublishVectorOutboxCommand>(), Arg.Any<CancellationToken>());
        await _mediator.DidNotReceive().Send(Arg.Any<FailVectorOutboxCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非瞬时错误应立即失败而不重试()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        store.UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("PgVector 向量维度与目标集合不一致")));
        _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()).Returns(work);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _resolver.ResolveAsync(work.Target, Arg.Any<CancellationToken>()).Returns(store);

        var result = await _synchronizer.SynchronizeBatchAsync();

        Assert.Equal((0, 1), result);
        await store.Received(1).UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>());
        await _mediator.Received(1).Send(Arg.Any<FailVectorOutboxCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 瞬时错误耗尽重试后应记为失败()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        store.UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new HttpRequestException("远端持续 503")));
        _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()).Returns(work);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _resolver.ResolveAsync(work.Target, Arg.Any<CancellationToken>()).Returns(store);

        var result = await _synchronizer.SynchronizeBatchAsync();

        Assert.Equal((0, 1), result);
        await store.Received(VectorSyncRetryPolicy.ResolveMaxAttempts(new AiRagOptions()))
            .UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 调用方取消时应立即终止而不重试()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        using var cts = new CancellationTokenSource();
        store.UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                // 远端调用期间用户中止：瞬时错误判定不得吞掉取消。
                cts.Cancel();
                return Task.FromCanceled(cts.Token);
            });
        _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()).Returns(work);
        _resolver.ResolveAsync(work.Target, Arg.Any<CancellationToken>()).Returns(store);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _synchronizer.SynchronizeBatchAsync(cts.Token));
        await store.Received(1).UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(typeof(HttpRequestException), true)]
    [InlineData(typeof(TimeoutException), true)]
    [InlineData(typeof(InvalidOperationException), false)]
    [InlineData(typeof(ArgumentException), false)]
    public void 瞬时判定应只认网络与超时类错误(Type type, bool expected)
        => Assert.Equal(expected, VectorSyncRetryPolicy.IsTransient((Exception)Activator.CreateInstance(type)!));

    [Fact]
    public void 瞬时判定应沿内部异常链识别被包装的网络错误()
    {
        Assert.True(VectorSyncRetryPolicy.IsTransient(
            new InvalidOperationException("写入 PgVector 向量失败", new HttpRequestException("远端 503"))));
        Assert.False(VectorSyncRetryPolicy.IsTransient(
            new InvalidOperationException("写入 PgVector 向量失败", new ArgumentException("维度不符"))));
        Assert.False(VectorSyncRetryPolicy.IsTransient(null));
    }

    [Fact]
    public void 退避时长应随尝试次数递增且带抖动()
    {
        var first = VectorSyncRetryPolicy.GetDelay(1, 200);
        var second = VectorSyncRetryPolicy.GetDelay(2, 200);
        var third = VectorSyncRetryPolicy.GetDelay(3, 200);

        Assert.InRange(first.TotalMilliseconds, 160, 240);
        Assert.InRange(second.TotalMilliseconds, 640, 960);
        Assert.InRange(third.TotalMilliseconds, 2560, 3840);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(5, 6)]
    public void 总尝试次数应为首次加上配置的重试次数(int maxRetries, int expectedAttempts)
        => Assert.Equal(expectedAttempts,
            VectorSyncRetryPolicy.ResolveMaxAttempts(new AiRagOptions { VectorSyncMaxRetries = maxRetries }));

    [Fact]
    public async Task 重试次数为零时瞬时错误只应尝试一次()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        store.UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new HttpRequestException("远端持续 503")));
        _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()).Returns(work);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _resolver.ResolveAsync(work.Target, Arg.Any<CancellationToken>()).Returns(store);
        var synchronizer = CreateSynchronizer(new AiRagOptions
        {
            VectorSyncBatchSize = 1,
            VectorSyncMaxRetries = 0
        });

        var result = await synchronizer.SynchronizeBatchAsync();

        Assert.Equal((0, 1), result);
        await store.Received(1).UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 重试次数应按配置驱动实际尝试次数()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        store.UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new HttpRequestException("远端持续 503")));
        _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()).Returns(work);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _resolver.ResolveAsync(work.Target, Arg.Any<CancellationToken>()).Returns(store);
        var synchronizer = CreateSynchronizer(new AiRagOptions
        {
            VectorSyncBatchSize = 1,
            VectorSyncMaxRetries = 2,
            VectorSyncRetryBaseMs = 1
        });

        var result = await synchronizer.SynchronizeBatchAsync();

        Assert.Equal((0, 1), result);
        await store.Received(3).UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task upsert成功应记录操作耗时()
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
        using var metrics = new AiKnowledgeMetricsRecorder();

        Assert.Equal((1, 0), await _synchronizer.SynchronizeBatchAsync());

        var duration = Assert.Single(metrics.Histograms, item => item.Instrument == "vector_sync.duration");
        Assert.Contains("operation=upsert", duration.Tags, StringComparison.Ordinal);
        Assert.Contains("result=success", duration.Tags, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 瞬时重试应记录retry计数并最终成功()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        var failures = 2;
        store.UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>())
            .Returns(_ => failures-- > 0
                ? Task.FromException(new HttpRequestException("远端 503"))
                : Task.CompletedTask);
        _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()).Returns(work);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<MarkVectorUpsertedCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<PublishVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _resolver.ResolveAsync(work.Target, Arg.Any<CancellationToken>()).Returns(store);
        using var metrics = new AiKnowledgeMetricsRecorder();

        Assert.Equal((1, 0), await _synchronizer.SynchronizeBatchAsync());

        Assert.Equal(2d, metrics.Counters
            .Where(item => item.Instrument == "vector_sync.retry.count"
                && item.Tags.Contains("operation=upsert", StringComparison.Ordinal))
            .Sum(item => item.Value));
        Assert.DoesNotContain(metrics.Counters, item => item.Instrument == "vector_sync.failed.count");
        Assert.Contains(metrics.Histograms, item =>
            item.Instrument == "vector_sync.duration" && item.Tags.Contains("result=success"));
    }

    [Fact]
    public async Task 永久失败应记录失败原因与耗时()
    {
        var work = Work(true);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        store.UpsertAsync(work.Target.Collection, work.Records, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("PgVector 向量维度与目标集合不一致")));
        _mediator.Send(Arg.Any<ClaimVectorOutboxCommand>(), Arg.Any<CancellationToken>()).Returns(work);
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailVectorOutboxCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _resolver.ResolveAsync(work.Target, Arg.Any<CancellationToken>()).Returns(store);
        using var metrics = new AiKnowledgeMetricsRecorder();

        Assert.Equal((0, 1), await _synchronizer.SynchronizeBatchAsync());

        Assert.Contains(metrics.Counters, item =>
            item.Instrument == "vector_sync.failed.count"
            && item.Tags.Contains("operation=upsert", StringComparison.Ordinal)
            && item.Tags.Contains("reason=permanent", StringComparison.Ordinal));
        var duration = Assert.Single(metrics.Histograms, item => item.Instrument == "vector_sync.duration");
        Assert.Contains("result=failed", duration.Tags, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 删除转死信应记录dead_letter计数()
    {
        var target = new AiVectorTargetSnapshot(500, 100, 200, 1, 1, "Fake", "collection", 2, "embedding");
        var work = new AiVectorDeleteWork(700, 1, "owner", DateTime.UnixEpoch, target, ["v1"]);
        var store = Substitute.For<IVectorStore>();
        store.Provider.Returns("Fake");
        store.DeleteByFilterAsync(Arg.Any<string>(), Arg.Any<AiVectorFilter>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("远端不可用")));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<ClaimVectorDeleteCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult<AiVectorDeleteWork?>(work));
        ValueTaskStub.ReturnsFor(
            () => _mediator.Send(Arg.Any<FailVectorDeleteCommand>(), Arg.Any<CancellationToken>()),
            _ => ValueTask.FromResult(true));
        _resolver.ResolveAsync(target, Arg.Any<CancellationToken>()).Returns(store);
        using var metrics = new AiKnowledgeMetricsRecorder();

        Assert.Equal((0, 1), await _synchronizer.CleanupBatchAsync());

        Assert.Contains(metrics.Counters, item =>
            item.Instrument == "vector_sync.dead_letter.count"
            && item.Tags.Contains("operation=delete", StringComparison.Ordinal)
            && item.Value == 1);
    }

    private AiKnowledgeVectorSynchronizer CreateSynchronizer(AiRagOptions rag)
        => new(_mediator, _resolver, _store, null, Options.Create(rag),
            NullLogger<AiKnowledgeVectorSynchronizer>.Instance);

    private static AiVectorOutboxWork Work(bool requiresUpsert)
    {
        var target = new AiVectorTargetSnapshot(500, 100, 200, 1, 1, "Fake", "collection", 2, "embedding");
        return new AiVectorOutboxWork(500, 1, "owner", DateTime.UnixEpoch, target, [], requiresUpsert);
    }
}
