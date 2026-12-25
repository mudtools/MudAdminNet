using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Messaging;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Events;

/// <summary>
/// 跨进程集成事件传输测试（docs/需求说明-01-系统基础设施.md）：
/// 标记事件经传输层投递、非标记事件不进传输层、传输失败回退发件箱重试、已发布行不重复投递、未注册时零行为变化。
/// 进程内分发的 Inbox 去重由既有 <see cref="EventInboxTests"/> / TransactionEventDispatchTests 覆盖。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class IntegrationEventTransportTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_outbox_transport_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly IPublisher _publisher = Substitute.For<IPublisher>();
    private readonly IIntegrationEventTransport _transport = Substitute.For<IIntegrationEventTransport>();

    public IntegrationEventTransportTests()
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
    public async Task 集成事件应在进程内分发之后投递传输层()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxIntegrationEvent("dispatch")]);
        var row = SingleRow();

        await CreateDispatcher(transport: _transport).DispatchPendingAsync();

        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(OutboxIntegrationEvent)),
            Arg.Any<CancellationToken>());
        await _transport.Received(1).PublishAsync(
            Arg.Is<IntegrationEventEnvelope>(e => e.OutboxId == row.Id
                                                  && e.EventName == nameof(OutboxIntegrationEvent)
                                                  && e.EventType == "Tests.TransportIntegration.v1"
                                                  && e.Payload.Contains("dispatch")
                                                  && e.OccurredOn == row.OccurredAt),
            Arg.Any<CancellationToken>());

        // 顺序契约：先进程内分发，再跨进程投递（失败回退时两者同批重试）
        Received.InOrder(() =>
        {
            _publisher.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>()).AsTask();
            _transport.PublishAsync(Arg.Any<IntegrationEventEnvelope>(), Arg.Any<CancellationToken>());
        });
        Assert.Equal(DomainEventOutboxEntry.Published, SingleRow().Status);
    }

    [Fact]
    public async Task 非集成事件不应进入传输层()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxEvent("local-only")]);

        await CreateDispatcher(transport: _transport).DispatchPendingAsync();

        await _publisher.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
        await _transport.DidNotReceive().PublishAsync(Arg.Any<IntegrationEventEnvelope>(), Arg.Any<CancellationToken>());
        Assert.Equal(DomainEventOutboxEntry.Published, SingleRow().Status);
    }

    [Fact]
    public async Task 传输层失败应保留待重试并记录错误()
    {
        _transport.When(t => t.PublishAsync(Arg.Any<IntegrationEventEnvelope>(), Arg.Any<CancellationToken>()))
            .Do(_ => throw new InvalidOperationException("传输不可用"));

        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxIntegrationEvent("retry")]);

        await CreateDispatcher(transport: _transport).DispatchPendingAsync();

        var row = SingleRow();
        Assert.Equal(DomainEventOutboxEntry.Pending, row.Status);
        Assert.Equal(1, row.RetryCount);
        Assert.Contains("传输不可用", row.LastError);
        Assert.NotNull(row.NextAttemptAtUnixMs);
        // 进程内分发已执行：重试时由 Inbox 按 message_id 幂等，不会重复产生副作用
        await _publisher.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 已发布行不应重复投递传输层()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxIntegrationEvent("once")]);
        var dispatcher = CreateDispatcher(transport: _transport);

        await dispatcher.DispatchPendingAsync();
        await dispatcher.DispatchPendingAsync();

        await _transport.Received(1).PublishAsync(Arg.Any<IntegrationEventEnvelope>(), Arg.Any<CancellationToken>());
        Assert.Equal(DomainEventOutboxEntry.Published, SingleRow().Status);
    }

    [Fact]
    public async Task 未注册传输层时集成事件仅进程内分发()
    {
        var writer = new DomainEventOutboxWriter(_fsql);
        writer.Enqueue([new OutboxIntegrationEvent("no-transport")]);

        await CreateDispatcher().DispatchPendingAsync();

        await _publisher.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
        Assert.Equal(DomainEventOutboxEntry.Published, SingleRow().Status);
    }

    private OutboxDispatcher CreateDispatcher(DomainEventOutboxOptions? options = null,
        IIntegrationEventTransport? transport = null)
        => new(_fsql, _publisher, Options.Create(options ?? new DomainEventOutboxOptions()),
            NullLogger<OutboxDispatcher>.Instance, transport);

    private DomainEventOutboxEntry SingleRow() => _fsql.Select<DomainEventOutboxEntry>().First()!;

    /// <summary>public 以便 Outbox 反序列化（System.Text.Json 需要可访问的具体类型）</summary>
    [EventType("Tests.TransportOutbox.v1")]
    public sealed record OutboxEvent(string Tag) : DomainEvent;

    /// <summary>集成事件样例：除进程内分发外还应经传输层投递</summary>
    [EventType("Tests.TransportIntegration.v1")]
    public sealed record OutboxIntegrationEvent(string Tag) : DomainEvent, IIntegrationEvent;
}
