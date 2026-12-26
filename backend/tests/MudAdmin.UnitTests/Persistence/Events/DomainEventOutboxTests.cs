using FreeSql;

using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Events;

/// <summary>
/// 发件箱派发测试（docs/需求说明-01-系统基础设施.md Outbox 章，Sqlite 本地库）：
/// 成功标记、失败退避、重试超限死信、并发抢占互斥、不可反序列化死信；
/// 多执行端拆分后新增：本进程无消费者时不得抢占/不得标记已派发（保留 Pending），观察者缺失时不发观察通知。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class DomainEventOutboxTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_outbox_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly IPublisher _publisher = Substitute.For<IPublisher>();

    public DomainEventOutboxTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<DomainEventOutboxEntry>();
        _fsql.CodeFirst.SyncStructure<EventInboxEntry>();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 中继应派发到期行并标记已发布()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxEvent("relay")]);
        var dispatcher = CreateDispatcher();

        await dispatcher.DispatchPendingAsync();

        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(OutboxEvent) && ((OutboxEvent)e).Tag == "relay"),
            Arg.Any<CancellationToken>());
        var row = SingleRow();
        Assert.Equal(DomainEventOutboxEntry.Published, row.Status);
        Assert.NotNull(row.PublishedAt);
        Assert.Null(row.LockOwner);
        Assert.Equal("Tests.OutboxEvent.v1", row.EventType);
        Assert.Equal(1, row.SchemaVersion);
    }

    [Fact]
    public async Task 派发失败应记录重试并延后下次尝试()
    {
        _publisher.When(p => p.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>()).AsTask())
            .Do(_ => throw new InvalidOperationException("消费者不可用"));
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxEvent("retry")]);
        var dispatcher = CreateDispatcher(new DomainEventOutboxOptions
        {
            InitialRetryDelaySeconds = 30,
            MaxRetryDelaySeconds = 300,
            MaxRetryCount = 10
        });

        await dispatcher.DispatchPendingAsync();

        var row = SingleRow();
        Assert.Equal(DomainEventOutboxEntry.Pending, row.Status);
        Assert.Equal(1, row.RetryCount);
        Assert.Contains("消费者不可用", row.LastError);
        Assert.NotNull(row.NextAttemptAtUnixMs);
        Assert.True(row.NextAttemptAtUnixMs > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task 重试超限应置为死信()
    {
        _publisher.When(p => p.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>()).AsTask())
            .Do(_ => throw new InvalidOperationException("持续失败"));
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxEvent("dead")]);
        var dispatcher = CreateDispatcher(new DomainEventOutboxOptions
        {
            InitialRetryDelaySeconds = 0,
            MaxRetryDelaySeconds = 0,
            MaxRetryCount = 2
        });

        await dispatcher.DispatchPendingAsync();
        await dispatcher.DispatchPendingAsync();

        var row = SingleRow();
        Assert.Equal(DomainEventOutboxEntry.Dead, row.Status);
        Assert.Equal(2, row.RetryCount);
    }

    [Fact]
    public async Task 并发派发者只允许一个抢占成功()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxEvent("claim")]);
        var first = CreateDispatcher();
        var second = CreateDispatcher();

        await Task.WhenAll(first.DispatchPendingAsync(), second.DispatchPendingAsync());

        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(OutboxEvent) && ((OutboxEvent)e).Tag == "claim"),
            Arg.Any<CancellationToken>());
        Assert.Equal(DomainEventOutboxEntry.Published, SingleRow().Status);
    }

    [Fact]
    public async Task 故障转移只接管过期租约()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxEvent("failover-fresh"), new OutboxEvent("failover-expired")]);
        var expiredId = _fsql.Select<DomainEventOutboxEntry>().OrderByDescending(a => a.Id).First().Id;
        _fsql.Update<DomainEventOutboxEntry>()
            .Set(a => a.LockOwner, "other-instance")
            .Set(a => a.LockedUntilUnixMs, DateTimeOffset.UtcNow.AddSeconds(-1).ToUnixTimeMilliseconds())
            .Where(a => a.Id == expiredId)
            .ExecuteAffrows();

        var dispatcher = CreateDispatcher(new DomainEventOutboxOptions
        {
            Relay = new OutboxRelayOptions { Mode = OutboxRelayMode.Failover }
        });

        await dispatcher.DispatchPendingAsync();

        // 未持锁的新行留给 Primary，过期租约才被 Failover 接管
        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(OutboxEvent) && ((OutboxEvent)e).Tag == "failover-expired"),
            Arg.Any<CancellationToken>());
        Assert.Equal(DomainEventOutboxEntry.Pending,
            _fsql.Select<DomainEventOutboxEntry>().Where(a => a.Id != expiredId).First().Status);
        Assert.Equal(DomainEventOutboxEntry.Published,
            _fsql.Select<DomainEventOutboxEntry>().Where(a => a.Id == expiredId).First().Status);
    }

    [Fact]
    public async Task 不可反序列化的事件应置为死信()
    {
        var now = DateTime.UtcNow;
        _fsql.Insert(new DomainEventOutboxEntry
        {
            Id = SnowflakeId.NextId(),
            EventType = "Missing.UnknownEvent.v1",
            Payload = "{}",
            OccurredAt = now,
            CreatedAt = now,
            Status = DomainEventOutboxEntry.Pending,
            NextAttemptAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        }).ExecuteAffrows();

        await CreateDispatcher().DispatchPendingAsync();

        var row = SingleRow();
        Assert.Equal(DomainEventOutboxEntry.Dead, row.Status);
        Assert.False(string.IsNullOrWhiteSpace(row.LastError));
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 未到期的待派发行不应被处理()
    {
        var now = DateTime.UtcNow;
        _fsql.Insert(new DomainEventOutboxEntry
        {
            Id = SnowflakeId.NextId(),
            EventType = "Tests.OutboxEvent.v1",
            Payload = "{}",
            OccurredAt = now,
            CreatedAt = now,
            Status = DomainEventOutboxEntry.Pending,
            NextAttemptAtUnixMs = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds()
        }).ExecuteAffrows();

        await CreateDispatcher().DispatchPendingAsync();

        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
        Assert.Equal(DomainEventOutboxEntry.Pending, SingleRow().Status);
    }

    [Fact]
    public async Task 清理应仅删除超过保留期的已发布与死信行()
    {
        var now = DateTime.UtcNow;
        InsertRow(DomainEventOutboxEntry.Published, now.AddDays(-9), now.AddDays(-9));
        InsertRow(DomainEventOutboxEntry.Dead, now.AddDays(-31));
        InsertRow(DomainEventOutboxEntry.Published, now, now); // 保留期内
        InsertRow(DomainEventOutboxEntry.Pending, now,
            nextAttemptMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        await CreateCleaner().CleanupAsync();

        var rows = _fsql.Select<DomainEventOutboxEntry>().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.Status == DomainEventOutboxEntry.Published);
        Assert.Contains(rows, r => r.Status == DomainEventOutboxEntry.Pending);
    }

    [Fact]
    public async Task 收件箱清理应保留死信重放窗口()
    {
        var now = DateTime.UtcNow;
        // 有效保留期 = max(30, max(7, 30) + 7) = 37 天
        _fsql.Insert(new EventInboxEntry { MessageId = 1, HandlerName = "h", ProcessedAt = now.AddDays(-35) })
            .ExecuteAffrows();
        _fsql.Insert(new EventInboxEntry { MessageId = 2, HandlerName = "h", ProcessedAt = now.AddDays(-40) })
            .ExecuteAffrows();

        await CreateCleaner().CleanupAsync();

        var rows = _fsql.Select<EventInboxEntry>().ToList();
        Assert.Single(rows);
        Assert.Equal(1, rows[0].MessageId);
    }

    [Fact]
    public async Task 清理应按批次删除全部过期行()
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < 5; i++)
        {
            InsertRow(DomainEventOutboxEntry.Published, now.AddDays(-9), now.AddDays(-9));
        }

        await CreateCleaner(new DomainEventOutboxOptions { CleanupBatchSize = 2 }).CleanupAsync();

        Assert.Equal(0, _fsql.Select<DomainEventOutboxEntry>().Count());
    }

    [Fact]
    public async Task 本进程无消费者时中继应跳过并保持待派发()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxEvent("no-consumer")]);
        // 不注册任何 INotificationHandler<>：模拟执行端白名单不含该事件消费者
        var dispatcher = CreateDispatcher(withConsumers: false);

        await dispatcher.DispatchPendingAsync();

        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
        var row = SingleRow();
        Assert.Equal(DomainEventOutboxEntry.Pending, row.Status);
        Assert.Null(row.LockOwner);
        Assert.Equal(0, row.RetryCount);
        Assert.Null(row.LastError);
    }

    [Fact]
    public async Task 本进程无消费者时立即派发应释放租约且不记失败()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        var id = writer.Enqueue([new OutboxEvent("immediate-no-consumer")])[0];
        var dispatcher = CreateDispatcher(withConsumers: false);

        await dispatcher.DispatchAsync([id]);

        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
        var row = SingleRow();
        Assert.Equal(DomainEventOutboxEntry.Pending, row.Status);
        Assert.Null(row.LockOwner);
        Assert.Null(row.LockedUntilUnixMs);
        Assert.Equal(0, row.RetryCount);
        Assert.Null(row.LastError);
    }

    [Fact]
    public async Task 观察者不在本进程时不应发布观察通知()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxEvent("no-observer")]);
        // 有事件消费者、无 DomainEventObserved 消费者（执行端白名单场景）
        var dispatcher = CreateDispatcher(withObserver: false);

        await dispatcher.DispatchPendingAsync();

        var received = _publisher.ReceivedCalls()
            .Select(c => c.GetArguments()[0])
            .OfType<IDomainEvent>()
            .ToList();
        Assert.Single(received);
        Assert.IsType<OutboxEvent>(received[0]);
        Assert.Equal(DomainEventOutboxEntry.Published, SingleRow().Status);
    }

    private void InsertRow(int status, DateTime createdAt, DateTime? publishedAt = null, long? nextAttemptMs = null)
        => _fsql.Insert(new DomainEventOutboxEntry
        {
            Id = SnowflakeId.NextId(),
            EventType = "Tests.OutboxEvent.v1",
            Payload = "{}",
            OccurredAt = createdAt,
            CreatedAt = createdAt,
            Status = status,
            PublishedAt = publishedAt,
            NextAttemptAtUnixMs = nextAttemptMs
        }).ExecuteAffrows();

    private OutboxDispatcher CreateDispatcher(
        DomainEventOutboxOptions? options = null, bool withConsumers = true, bool withObserver = true)
    {
        var services = new ServiceCollection();
        if (withConsumers)
        {
            services.AddSingleton(Substitute.For<INotificationHandler<OutboxEvent>>());
        }
        if (withObserver)
        {
            services.AddSingleton(Substitute.For<INotificationHandler<DomainEventObserved>>());
        }

        return new(_fsql, _publisher, Options.Create(options ?? new DomainEventOutboxOptions()),
            NullLogger<OutboxDispatcher>.Instance, services: services.BuildServiceProvider());
    }

    private OutboxCleaner CreateCleaner(DomainEventOutboxOptions? options = null)
        => new(_fsql, Options.Create(options ?? new DomainEventOutboxOptions()),
            NullLogger<OutboxCleaner>.Instance);

    private DomainEventOutboxEntry SingleRow() => _fsql.Select<DomainEventOutboxEntry>().First()!;

    /// <summary>public 以便 Outbox 反序列化（System.Text.Json 需要可访问的具体类型）</summary>
    [EventType("Tests.OutboxEvent.v1")]
    public sealed record OutboxEvent(string Tag) : DomainEvent;
}
