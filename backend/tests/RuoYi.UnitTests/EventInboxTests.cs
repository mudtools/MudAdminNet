using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using RuoYi.Api.Contracts.Persistence;
using RuoYi.Infrastructure.Persistence;
using RuoYi.Infrastructure.Persistence.EntityMappings;
using RuoYi.Infrastructure.Persistence.Inbox;
using RuoYi.Infrastructure.Persistence.Outbox;
using RuoYi.Infrastructure.Persistence.UnitOfWork;
using RuoYi.SharedKernel.Domain;

using IUnitOfWork = RuoYi.Api.Contracts.Persistence.IUnitOfWork;

namespace RuoYi.UnitTests;

/// <summary>
/// 消费者收件箱（Inbox）幂等测试：
/// 同一消息重复投递只执行一次、无 Outbox 环境值时不去重、失败回滚收件箱、不同 Handler 各自独立。
/// </summary>
public sealed class EventInboxTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ruoyi_inbox_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly EventInbox _inbox;
    private readonly FreeSqlUnitOfWork _uow;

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
        _inbox = new EventInbox(uowm.Orm);
        var options = Options.Create(new DomainEventOutboxOptions());
        _uow = new FreeSqlUnitOfWork(uowm, new AggregateEventRegistry(),
            new DomainEventOutboxWriter(uowm.Orm),
            new DomainEventOutboxDispatcher(uowm.Orm, Substitute.For<IPublisher>(), options,
                NullLogger<DomainEventOutboxDispatcher>.Instance),
            NullLogger<FreeSqlUnitOfWork>.Instance);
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
        var handler = new CountingHandler(_inbox, _uow);

        using (OutboxMessageContext.BeginScope(1001))
        {
            await handler.Handle(new InboxEvent("dup"), CancellationToken.None);
        }
        using (OutboxMessageContext.BeginScope(1001))
        {
            await handler.Handle(new InboxEvent("dup"), CancellationToken.None);
        }

        Assert.Equal(1, handler.Calls);
        Assert.Equal(1, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 无消息环境值时应正常执行且不登记收件箱()
    {
        var handler = new CountingHandler(_inbox, _uow);

        await handler.Handle(new InboxEvent("plain"), CancellationToken.None);
        await handler.Handle(new InboxEvent("plain"), CancellationToken.None);

        Assert.Equal(2, handler.Calls);
        Assert.Equal(0, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 处理器失败应回滚收件箱记录()
    {
        var handler = new FailingHandler(_inbox, _uow);

        using (OutboxMessageContext.BeginScope(1003))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await handler.Handle(new InboxEvent("fail"), CancellationToken.None));
        }

        Assert.Equal(0, _fsql.Select<EventInboxEntry>().Count());
    }

    [Fact]
    public async Task 不同处理器应各自独立去重()
    {
        var first = new CountingHandler(_inbox, _uow);
        var second = new SecondCountingHandler(_inbox, _uow);

        using (OutboxMessageContext.BeginScope(1004))
        {
            await first.Handle(new InboxEvent("multi"), CancellationToken.None);
            await second.Handle(new InboxEvent("multi"), CancellationToken.None);
        }

        Assert.Equal(1, first.Calls);
        Assert.Equal(1, second.Calls);
        Assert.Equal(2, _fsql.Select<EventInboxEntry>().Count());
    }

    private class CountingHandler(EventInbox inbox, IUnitOfWork unitOfWork)
        : IdempotentNotificationHandler<InboxEvent>(inbox, unitOfWork)
    {
        public int Calls { get; private set; }

        protected override ValueTask HandleCore(InboxEvent notification, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SecondCountingHandler(EventInbox inbox, IUnitOfWork unitOfWork)
        : CountingHandler(inbox, unitOfWork);

    private sealed class FailingHandler(EventInbox inbox, IUnitOfWork unitOfWork)
        : IdempotentNotificationHandler<InboxEvent>(inbox, unitOfWork)
    {
        protected override ValueTask HandleCore(InboxEvent notification, CancellationToken cancellationToken)
            => throw new InvalidOperationException("消费失败");
    }

    /// <summary>public 以便 Outbox 反序列化（System.Text.Json 需要可访问的具体类型）</summary>
    public sealed record InboxEvent(string Tag) : DomainEvent;
}
