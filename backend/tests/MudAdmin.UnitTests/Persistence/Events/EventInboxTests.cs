using FreeSql;

using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Domain;


using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Events;

/// <summary>
/// 幂等通知发布器测试（Mediator INotificationPublisher）：
/// 同一消息重复投递只执行一次、无 Outbox 环境值时不去重、Handler 失败回滚收件箱、不同 Handler 各自独立。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class EventInboxTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_inbox_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly FreeSqlUnitOfWork _uow;
    private readonly EventInbox _inbox;
    private readonly ServiceProvider _provider;
    private readonly IdempotentNotificationPublisher _publisher;

    public EventInboxTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<EventInboxEntry>();

        var uowm = new UnitOfWorkManager(_fsql);
        _uow = new FreeSqlUnitOfWork(uowm, new AggregateEventRegistry(),
            new DomainEventOutboxWriter(uowm.Orm),
            new OutboxDispatcher(uowm.Orm, Substitute.For<IPublisher>(),
                Options.Create(new DomainEventOutboxOptions()),
                NullLogger<OutboxDispatcher>.Instance),
            NullLogger<FreeSqlUnitOfWork>.Instance);
        _inbox = new EventInbox(uowm.Orm);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_inbox);
        services.AddSingleton<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>(_uow);
        services.AddSingleton<IdempotentNotificationPublisher>();
        _provider = services.BuildServiceProvider();
        _publisher = _provider.GetRequiredService<IdempotentNotificationPublisher>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _uow.Dispose();
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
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

    [Fact]
    public async Task 消费者内部重复发布同类型事件应全部执行且保留外层事务()
    {
        var inner = new CountingInnerHandler();
        var innerHandlers = new NotificationHandlers<InnerEvent>(
            new INotificationHandler<InnerEvent>[] { inner }, isArray: true);
        var outer = new NestedPublishHandler(async () =>
        {
            await _publisher.Publish(innerHandlers, new InnerEvent("a"), CancellationToken.None);
            await _publisher.Publish(innerHandlers, new InnerEvent("b"), CancellationToken.None);
        });
        var outerHandlers = new NotificationHandlers<OuterEvent>(
            new INotificationHandler<OuterEvent>[] { outer }, isArray: true);

        using (OutboxMessageContext.BeginScope(2001))
        {
            await _publisher.Publish(outerHandlers, new OuterEvent("outer"), CancellationToken.None);
        }

        Assert.Equal(1, outer.Calls);
        Assert.Equal(2, inner.Calls);
        // 只有顶层消费者登记收件箱；嵌套直接发布复用外层事务
        Assert.Equal(1, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 同事务内重复登记应以唯一键冲突返回false()
    {
        await _uow.BeginAsync();
        using (OutboxMessageContext.BeginScope(4001))
        {
            Assert.True(await _inbox.TryBeginAsync("dup-handler", CancellationToken.None));
            Assert.False(await _inbox.TryBeginAsync("dup-handler", CancellationToken.None));
        }
        await _uow.RollbackAsync();

        Assert.Equal(0, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 标记跳过收件箱的处理器不应登记且可重复执行()
    {
        var handler = new SkippedHandler();
        var handlers = new NotificationHandlers<InboxEvent>(
            new INotificationHandler<InboxEvent>[] { handler }, isArray: true);

        using (OutboxMessageContext.BeginScope(3001))
        {
            await _publisher.Publish(handlers, new InboxEvent("skip"), CancellationToken.None);
            await _publisher.Publish(handlers, new InboxEvent("skip"), CancellationToken.None);
        }

        Assert.Equal(2, handler.Calls);
        Assert.Equal(0, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 未标注稳定键的处理器应在首次投递时失败()
    {
        var handler = new UnannotatedHandler();
        var handlers = Handlers(handler);

        using (OutboxMessageContext.BeginScope(3002))
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await _publisher.Publish(handlers, new InboxEvent("unannotated"), CancellationToken.None));
            Assert.Contains("未标注 [InboxHandler", exception.Message);
        }

        Assert.Equal(0, handler.Calls);
        Assert.Equal(0, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 去重键应为稳定逻辑键而非类型全名()
    {
        var handler = new CountingHandler();
        var handlers = Handlers(handler);

        using (OutboxMessageContext.BeginScope(3003))
        {
            await _publisher.Publish(handlers, new InboxEvent("stable-key"), CancellationToken.None);
        }

        var row = _fsql.Select<EventInboxEntry>().First();
        Assert.Equal("Tests.Counting.v1", row.HandlerName);
        Assert.DoesNotContain(typeof(CountingHandler).FullName!, row.HandlerName);
    }

    private static NotificationHandlers<InboxEvent> Handlers(params INotificationHandler<InboxEvent>[] handlers)
        => new(handlers, isArray: true);

    [InboxHandler("Tests.Counting.v1")]
    private sealed class CountingHandler : INotificationHandler<InboxEvent>
    {
        public int Calls { get; private set; }

        public ValueTask Handle(InboxEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    [InboxHandler("Tests.SecondCounting.v1")]
    private sealed class SecondCountingHandler : INotificationHandler<InboxEvent>
    {
        public int Calls { get; private set; }

        public ValueTask Handle(InboxEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    [InboxHandler("Tests.Failing.v1")]
    private sealed class FailingHandler : INotificationHandler<InboxEvent>
    {
        public ValueTask Handle(InboxEvent notification, CancellationToken cancellationToken)
            => throw new InvalidOperationException("消费失败");
    }

    /// <summary>故意不标注稳定键：验证首次投递即失败（负向夹具，不参与正常用例）</summary>
    private sealed class UnannotatedHandler : INotificationHandler<InboxEvent>
    {
        public int Calls { get; private set; }

        public ValueTask Handle(InboxEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    [SkipInbox]
    private sealed class SkippedHandler : INotificationHandler<InboxEvent>
    {
        public int Calls { get; private set; }

        public ValueTask Handle(InboxEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    [InboxHandler("Tests.NestedPublish.v1")]
    private sealed class NestedPublishHandler(Func<ValueTask> publishNested) : INotificationHandler<OuterEvent>
    {
        public int Calls { get; private set; }

        public async ValueTask Handle(OuterEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            await publishNested();
        }
    }

    [InboxHandler("Tests.CountingInner.v1")]
    private sealed class CountingInnerHandler : INotificationHandler<InnerEvent>
    {
        public int Calls { get; private set; }

        public ValueTask Handle(InnerEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>public 以便 Outbox 反序列化（System.Text.Json 需要可访问的具体类型）</summary>
    [EventType("Tests.InboxEvent.v1")]
    public sealed record InboxEvent(string Tag) : DomainEvent;

    [EventType("Tests.OuterEvent.v1")]
    public sealed record OuterEvent(string Tag) : DomainEvent;

    [EventType("Tests.InnerEvent.v1")]
    public sealed record InnerEvent(string Tag) : DomainEvent;
}
