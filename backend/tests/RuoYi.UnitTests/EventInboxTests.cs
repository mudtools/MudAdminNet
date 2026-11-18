using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using RuoYi.Infrastructure.Persistence;
using RuoYi.Infrastructure.Persistence.EntityMappings;
using RuoYi.Infrastructure.Persistence.Inbox;
using RuoYi.Infrastructure.Persistence.Outbox;
using RuoYi.Infrastructure.Persistence.UnitOfWork;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.UnitTests;

/// <summary>
/// 幂等通知发布器测试（Mediator INotificationPublisher）：
/// 同一消息重复投递只执行一次、无 Outbox 环境值时不去重、Handler 失败回滚收件箱、不同 Handler 各自独立。
/// </summary>
public sealed class EventInboxTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ruoyi_inbox_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly FreeSqlUnitOfWork _uow;
    private readonly IdempotentNotificationPublisher _publisher;

    public EventInboxTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureEntityMappings();
        _fsql.CodeFirst.SyncStructure<EventInboxEntry>();

        var uowm = new UnitOfWorkManager(_fsql);
        _uow = new FreeSqlUnitOfWork(uowm, new AggregateEventRegistry(),
            new DomainEventOutboxWriter(uowm.Orm),
            new DomainEventOutboxDispatcher(uowm.Orm, Substitute.For<IPublisher>(),
                Options.Create(new DomainEventOutboxOptions()),
                NullLogger<DomainEventOutboxDispatcher>.Instance),
            NullLogger<FreeSqlUnitOfWork>.Instance);
        _publisher = new IdempotentNotificationPublisher(new EventInbox(uowm.Orm), _uow);
    }

    public void Dispose()
    {
        _uow.Dispose();
        _fsql.Dispose();
        System.Data.SQLite.SQLiteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 同一消息重复投递只执行一次()
    {
        var handler = new CountingHandler();
        var handlers = Handlers(handler);

        using (OutboxMessageContext.BeginScope(1001))
        {
            await _publisher.Publish(handlers, new InboxEvent("dup"), CancellationToken.None);
        }
        using (OutboxMessageContext.BeginScope(1001))
        {
            await _publisher.Publish(handlers, new InboxEvent("dup"), CancellationToken.None);
        }

        Assert.Equal(1, handler.Calls);
        Assert.Equal(1, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 无消息环境值时应正常执行且不登记收件箱()
    {
        var handler = new CountingHandler();
        var handlers = Handlers(handler);

        await _publisher.Publish(handlers, new InboxEvent("plain"), CancellationToken.None);
        await _publisher.Publish(handlers, new InboxEvent("plain"), CancellationToken.None);

        Assert.Equal(2, handler.Calls);
        Assert.Equal(0, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 处理器失败应回滚收件箱记录()
    {
        var handlers = Handlers(new FailingHandler());

        using (OutboxMessageContext.BeginScope(1003))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await _publisher.Publish(handlers, new InboxEvent("fail"), CancellationToken.None));
        }

        Assert.Equal(0, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 不同处理器应各自独立去重()
    {
        var first = new CountingHandler();
        var second = new SecondCountingHandler();
        var handlers = Handlers(first, second);

        using (OutboxMessageContext.BeginScope(1004))
        {
            await _publisher.Publish(handlers, new InboxEvent("multi"), CancellationToken.None);
        }

        Assert.Equal(1, first.Calls);
        Assert.Equal(1, second.Calls);
        Assert.Equal(2, _fsql.Select<EventInboxEntry>().Count());
    }

    private static NotificationHandlers<InboxEvent> Handlers(params INotificationHandler<InboxEvent>[] handlers)
        => new(handlers, isArray: true);

    private sealed class CountingHandler : INotificationHandler<InboxEvent>
    {
        public int Calls { get; private set; }

        public ValueTask Handle(InboxEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SecondCountingHandler : INotificationHandler<InboxEvent>
    {
        public int Calls { get; private set; }

        public ValueTask Handle(InboxEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FailingHandler : INotificationHandler<InboxEvent>
    {
        public ValueTask Handle(InboxEvent notification, CancellationToken cancellationToken)
            => throw new InvalidOperationException("消费失败");
    }

    /// <summary>public 以便 Outbox 反序列化（System.Text.Json 需要可访问的具体类型）</summary>
    public sealed record InboxEvent(string Tag) : DomainEvent;
}
