using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Events;

/// <summary>
/// 聚合事件环境注册表测试（docs/需求说明-01-系统基础设施.md，Sqlite 本地库）：
/// 验证根事务安装/提交后卸载、非事务空操作、提交后消费者写入不登记、回滚丢弃。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AggregateEventRegistryTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_registry_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly UnitOfWorkManager _uowm;
    private readonly AggregateEventRegistry _registry = new();
    private readonly IPublisher _publisher = Substitute.For<IPublisher>();
    private readonly FreeSqlUnitOfWork _uow;

    public AggregateEventRegistryTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        // FreeSql 实体元数据按类型进程级缓存：显式映射一次，保证各测试实例表名一致
        _fsql.ConfigureCoreEntityMappings();
        // 探针表先于任何事务建好（DbFirst 语义；事务内 DDL 会锁库）
        _fsql.CodeFirst.SyncStructure<TxRow>();
        _fsql.CodeFirst.SyncStructure<DomainEventOutboxEntry>();
        _uowm = new UnitOfWorkManager(_fsql);
        _uow = CreateUnitOfWork(_uowm, _registry);
    }

    private FreeSqlUnitOfWork CreateUnitOfWork(UnitOfWorkManager uowm, AggregateEventRegistry registry)
    {
        var options = Options.Create(new DomainEventOutboxOptions());
        return new FreeSqlUnitOfWork(uowm, registry,
            new DomainEventOutboxWriter(uowm.Orm),
            new OutboxDispatcher(uowm.Orm, _publisher, options,
                NullLogger<OutboxDispatcher>.Instance),
            NullLogger<FreeSqlUnitOfWork>.Instance);
    }

    public void Dispose()
    {
        _uow.Dispose();
        _uowm.Dispose();
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 事务内MarkSaved应在根提交后派发且环境已卸载()
    {
        Assert.Null(AggregateEventRegistry.Current);

        await _uow.BeginAsync();
        Assert.Same(_registry, AggregateEventRegistry.Current);

        var aggregate = new RegistryAggregate();
        IDomainEvent domainEvent = new RegistryEvent("ambient");
        aggregate.Raise(domainEvent);
        AggregateEvents.MarkSaved(aggregate);

        await _uow.CommitAsync();

        Assert.Null(AggregateEventRegistry.Current);
        Assert.Empty(aggregate.DomainEvents);
        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(RegistryEvent) && ((RegistryEvent)e).Tag == "ambient"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非事务上下文MarkSaved应为空操作()
    {
        var aggregate = new RegistryAggregate();
        aggregate.Raise(new RegistryEvent("no-transaction"));
        AggregateEvents.MarkSaved(aggregate);

        Assert.Null(AggregateEventRegistry.Current);

        await _uow.BeginAsync();
        await _uow.CommitAsync();

        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 提交后消费者再MarkSaved不得被登记()
    {
        await _uow.BeginAsync();
        var first = new RegistryAggregate();
        IDomainEvent firstEvent = new RegistryEvent("committed");
        first.Raise(firstEvent);
        AggregateEvents.MarkSaved(first);
        await _uow.CommitAsync();

        // 通知消费者场景：环境已卸载，后续登记必须为空操作
        Assert.Null(AggregateEventRegistry.Current);
        var consumerWrite = new RegistryAggregate();
        consumerWrite.Raise(new RegistryEvent("consumer"));
        AggregateEvents.MarkSaved(consumerWrite);

        await _uow.BeginAsync();
        await _uow.CommitAsync();

        await _publisher.Received(1).Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(RegistryEvent) && ((RegistryEvent)e).Tag == "committed"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 回滚应丢弃经环境登记的聚合事件()
    {
        await _uow.BeginAsync();
        var aggregate = new RegistryAggregate();
        aggregate.Raise(new RegistryEvent("rolled-back"));
        AggregateEvents.MarkSaved(aggregate);

        await _uow.RollbackAsync();

        Assert.Null(AggregateEventRegistry.Current);
        Assert.Empty(aggregate.DomainEvents);
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 嵌套工作单元应恢复外层环境()
    {
        var innerPath = Path.Combine(Path.GetTempPath(), $"mudadmin_registry_inner_{Guid.NewGuid():N}.db");
        IFreeSql? innerFsql = null;
        UnitOfWorkManager? innerUowm = null;
        try
        {
            // 独立连接/引擎：避免两个适配器争用同一 Sqlite 事务
            innerFsql = new FreeSqlBuilder()
                .UseConnectionString(DataType.Sqlite, $"Data Source={innerPath}")
                .UseAutoSyncStructure(false)
                .Build();
            innerFsql.ConfigureCoreEntityMappings();
            innerFsql.CodeFirst.SyncStructure<DomainEventOutboxEntry>();
            innerUowm = new UnitOfWorkManager(innerFsql);
            var innerRegistry = new AggregateEventRegistry();
            using var innerUow = CreateUnitOfWork(innerUowm, innerRegistry);

            await _uow.BeginAsync();
            Assert.Same(_registry, AggregateEventRegistry.Current);

            await innerUow.BeginAsync();
            Assert.Same(innerRegistry, AggregateEventRegistry.Current);

            var innerAggregate = new RegistryAggregate();
            IDomainEvent innerEvent = new RegistryEvent("inner");
            innerAggregate.Raise(innerEvent);
            AggregateEvents.MarkSaved(innerAggregate);

            await innerUow.CommitAsync();
            Assert.Same(_registry, AggregateEventRegistry.Current);
            await _publisher.Received(1).Publish(
                Arg.Is<IDomainEvent>(e => e.GetType() == typeof(RegistryEvent) && ((RegistryEvent)e).Tag == "inner"),
                Arg.Any<CancellationToken>());

            var outerAggregate = new RegistryAggregate();
            IDomainEvent outerEvent = new RegistryEvent("outer");
            outerAggregate.Raise(outerEvent);
            AggregateEvents.MarkSaved(outerAggregate);

            await _uow.CommitAsync();

            Assert.Null(AggregateEventRegistry.Current);
            await _publisher.Received(1).Publish(
                Arg.Is<IDomainEvent>(e => e.GetType() == typeof(RegistryEvent) && ((RegistryEvent)e).Tag == "outer"),
                Arg.Any<CancellationToken>());
        }
        finally
        {
            innerUowm?.Dispose();
            innerFsql?.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(innerPath); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task 未提交即Dispose应恢复环境并丢弃登记()
    {
        await _uow.BeginAsync();
        var aggregate = new RegistryAggregate();
        aggregate.Raise(new RegistryEvent("disposed"));
        AggregateEvents.MarkSaved(aggregate);

        _uow.Dispose();

        Assert.Null(AggregateEventRegistry.Current);
        Assert.Empty(aggregate.DomainEvents);
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 嵌套提交应在根提交后一次性派发()
    {
        await _uow.BeginAsync();
        var aggregate = new RegistryAggregate();
        IDomainEvent domainEvent = new RegistryEvent("nested");
        aggregate.Raise(domainEvent);
        AggregateEvents.MarkSaved(aggregate);

        await _uow.BeginAsync();
        await _uow.CommitAsync(); // 内层提交：不派发、环境保持

        Assert.Same(_registry, AggregateEventRegistry.Current);
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());

        await _uow.CommitAsync(); // 根提交：一次性派发

        Assert.Null(AggregateEventRegistry.Current);
        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(RegistryEvent) && ((RegistryEvent)e).Tag == "nested"),
            Arg.Any<CancellationToken>());
    }

    private sealed class RegistryAggregate : EntityBase, IAggregateRoot
    {
        public void Raise(IDomainEvent domainEvent) => RaiseDomainEvent(domainEvent);
    }

    /// <summary>public 以便 Outbox 反序列化（System.Text.Json 需要可访问的具体类型）</summary>
    [EventType("Tests.RegistryEvent.v1")]
    public sealed record RegistryEvent(string Tag) : DomainEvent;
}
