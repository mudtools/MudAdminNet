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
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Transactions;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.UnitOfWork;

/// <summary>
/// 工作单元适配器测试（docs/需求说明-01-系统基础设施.md，Sqlite 本地库）：
/// 嵌套深度计数/回滚/事件尽力而为/Dispose 兜底（阻断 UnitOfWorkManager 自动提交）。
/// 写入一律经 uowm.Orm（即 Scoped IFreeSql 的等价物），验证环境化传播链路。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class FreeSqlUnitOfWorkTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_tx_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly UnitOfWorkManager _uowm;
    private readonly AggregateEventRegistry _registry = new();
    private readonly IPublisher _publisher = Substitute.For<IPublisher>();
    private readonly FreeSqlUnitOfWork _uow;

    public FreeSqlUnitOfWorkTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        // FreeSql 实体元数据按类型进程级缓存：显式映射一次，保证各测试实例表名一致
        _fsql.ConfigureCoreEntityMappings();
        // 探针表先于任何事务建好（生产 DbFirst 语义：表已存在；事务内 DDL 会锁库）
        _fsql.CodeFirst.SyncStructure<TxRow>();
        _fsql.CodeFirst.SyncStructure<DomainEventOutboxEntry>();
        _uowm = new UnitOfWorkManager(_fsql);
        var options = Options.Create(new DomainEventOutboxOptions());
        var outbox = new DomainEventOutboxWriter(_uowm.Orm);
        var dispatcher = new OutboxDispatcher(_uowm.Orm, _publisher, options,
            NullLogger<OutboxDispatcher>.Instance);
        _uow = new FreeSqlUnitOfWork(_uowm, _registry, outbox, dispatcher, NullLogger<FreeSqlUnitOfWork>.Instance);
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
    public async Task 嵌套事务应仅在根提交落地并派发事件()
    {
        await _uow.BeginAsync();
        InsertViaOrm(1);
        var aggregate = new TxAggregate();
        IDomainEvent domainEvent = new TxEvent("root");
        aggregate.Raise(domainEvent);
        _uow.Track(aggregate);

        await _uow.BeginAsync();
        InsertViaOrm(2);
        await _uow.CommitAsync(); // 内层提交：语义空操作

        Assert.Equal(0, RawCount());
        Assert.Equal(0, OutboxCount());
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());

        await _uow.CommitAsync(); // 根提交：一次性落地 + 写发件箱 + 派发

        Assert.Equal(2, RawCount());
        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(TxEvent) && ((TxEvent)e).Tag == "root"),
            Arg.Any<CancellationToken>());
        var row = _fsql.Select<DomainEventOutboxEntry>().First();
        Assert.NotNull(row);
        Assert.Equal(DomainEventOutboxEntry.Published, row!.Status);
        Assert.NotNull(row.PublishedAt);
    }

    [Fact]
    public async Task 回滚应无痕迹且丢弃事件()
    {
        await _uow.BeginAsync();
        InsertViaOrm(1);
        var aggregate = new TxAggregate();
        aggregate.Raise(new TxEvent("rolled-back"));
        _uow.Track(aggregate);

        await _uow.RollbackAsync();

        Assert.Equal(0, RawCount());
        Assert.Equal(0, OutboxCount());
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());

        // 引擎可复用：回滚后新事务正常提交
        await _uow.BeginAsync();
        InsertViaOrm(2);
        await _uow.CommitAsync();
        Assert.Equal(1, RawCount());
        Assert.Equal(0, OutboxCount());
    }

    [Fact]
    public async Task 事件派发失败不应影响已提交数据()
    {
        _publisher.When(p => p.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>()).AsTask())
            .Do(_ => throw new InvalidOperationException("派发失败"));

        await _uow.BeginAsync();
        InsertViaOrm(1);
        var aggregate = new TxAggregate();
        aggregate.Raise(new TxEvent("best-effort"));
        _uow.Track(aggregate);

        await _uow.CommitAsync();

        Assert.Equal(1, RawCount());
        // 业务数据已提交；发件箱保留待派发行（中继可重试）
        var row = _fsql.Select<DomainEventOutboxEntry>().First();
        Assert.NotNull(row);
        Assert.Equal(DomainEventOutboxEntry.Pending, row!.Status);
        Assert.Equal(1, row.RetryCount);
        Assert.NotNull(row.NextAttemptAtUnixMs);
        Assert.True(row.NextAttemptAtUnixMs > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task 未提交即Dispose应回滚而非自动提交()
    {
        await _uow.BeginAsync();
        InsertViaOrm(1);

        _uow.Dispose();

        Assert.Equal(0, RawCount());
    }

    [Fact]
    public async Task 回滚应幂等且Track应去重()
    {
        await _uow.BeginAsync();
        InsertViaOrm(1);
        var aggregate = new TxAggregate();
        aggregate.Raise(new TxEvent("discarded"));
        _uow.Track(aggregate);
        _uow.Track(aggregate);

        await _uow.RollbackAsync();
        await _uow.RollbackAsync(); // 幂等
        await _uow.CommitAsync();   // 深度 0：安全空操作

        Assert.Equal(0, RawCount());
        Assert.Equal(0, OutboxCount());
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());

        await _uow.BeginAsync();
        InsertViaOrm(2);
        IDomainEvent domainEvent = new TxEvent("dedup");
        aggregate.Raise(domainEvent);
        _uow.Track(aggregate);
        _uow.Track(aggregate); // 去重：同一聚合只派发一次
        await _uow.CommitAsync();

        Assert.Equal(1, RawCount());
        Assert.Equal(1, OutboxCount());
        await _publisher.Received(1).Publish(
            Arg.Is<IDomainEvent>(e => e.GetType() == typeof(TxEvent) && ((TxEvent)e).Tag == "dedup"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 未Begin直接Commit应为安全空操作()
    {
        await _uow.CommitAsync();
        Assert.Equal(0, RawCount());
    }

    /// <summary>
    /// rollback-only：内层回滚只标记并保留根事务（可继续写入同一事务），
    /// 根终结提交被拒绝并携带首次业务根因，整库回滚、无发件箱、无派发。
    /// </summary>
    [Fact]
    public async Task 内层回滚应仅标记根事务并由根终结统一回滚()
    {
        var rootCause = new InvalidOperationException("首次业务根因");
        await _uow.BeginAsync();
        InsertViaOrm(1);
        var aggregate = new TxAggregate();
        aggregate.Raise(new TxEvent("aborted"));
        _uow.Track(aggregate);

        await _uow.BeginAsync(); // 模拟嵌套命令进入
        InsertViaOrm(2);
        TransactionFailureContext.Report(rootCause);
        await _uow.RollbackAsync();

        Assert.True(_uow.IsRollbackOnly);
        Assert.Equal(1, _uow.Depth);
        Assert.NotNull(_uowm.Current!.GetOrBeginTransaction(false));
        // 未物理回滚：同一根事务内可读到此前全部写入（读己之写）
        Assert.Equal(2, _uowm.Orm.Select<TxRow>().Count());

        var exception = await Assert.ThrowsAsync<TransactionAbortedException>(() => _uow.CommitAsync());
        Assert.Same(rootCause, exception.InnerException);

        Assert.False(_uow.IsRollbackOnly);
        Assert.Null(_uowm.Current);
        Assert.Equal(0, RawCount());
        Assert.Equal(0, OutboxCount());
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// rollback-only 时内层提交同样被拒（只让出本层、根事务仍占用）；
    /// 根终结提交再次拒绝并物理回滚，根因始终为首个异常。
    /// </summary>
    [Fact]
    public async Task 仅回滚后内层提交应拒绝且根因保持不变()
    {
        var rootCause = new InvalidOperationException("cause-1");
        await _uow.BeginAsync();
        await _uow.BeginAsync();
        await _uow.BeginAsync();
        InsertViaOrm(1);

        TransactionFailureContext.Report(rootCause);
        await _uow.RollbackAsync(); // 深度 3 → 2，标记仅回滚

        var inner = await Assert.ThrowsAsync<TransactionAbortedException>(() => _uow.CommitAsync());
        Assert.Same(rootCause, inner.InnerException);
        Assert.True(_uow.IsRollbackOnly);
        Assert.Equal(1, _uow.Depth);
        Assert.NotNull(_uowm.Current!.GetOrBeginTransaction(false));

        var root = await Assert.ThrowsAsync<TransactionAbortedException>(() => _uow.CommitAsync());
        Assert.Same(rootCause, root.InnerException);
        Assert.Null(_uowm.Current);
        Assert.Equal(0, RawCount());
    }

    /// <summary>
    /// 同一 Scoped UoW 被另一逻辑流占用：并发 Begin 立即拒绝（不产生字段竞态或串事务）；
    /// 占用释放后同一实例可被顺序续作。
    /// </summary>
    [Fact]
    public async Task 同作用域并发占用应被拒绝且释放后可续作()
    {
        using var started = new ManualResetEventSlim(false);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var holder = Task.Run(async () =>
        {
            await _uow.BeginAsync();
            started.Set();
            await release.Task;
            await _uow.CommitAsync();
        });
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));

        Exception? conflict = null;
        try
        {
            await Task.Run(async () => await _uow.BeginAsync());
        }
        catch (Exception exception)
        {
            conflict = exception;
        }

        Assert.IsType<ConcurrentUowUsageException>(conflict);

        release.TrySetResult(true);
        await holder;

        // 占用释放后同一实例顺序续作正常
        await _uow.BeginAsync();
        InsertViaOrm(9);
        await _uow.CommitAsync();
        Assert.Equal(1, RawCount());
    }

    /// <summary>Begin 抛异常（连接失败）时深度不得泄漏：后续 Commit/Rollback 仍为安全空操作</summary>
    [Fact]
    public async Task 开事务失败不应残留深度与事务状态()
    {
        // 坏引擎：数据源指向目录，Sqlite 连接必然失败
        var badPath = Path.Combine(Path.GetTempPath(), $"mudadmin_tx_bad_{Guid.NewGuid():N}");
        Directory.CreateDirectory(badPath);
        try
        {
            using var badFsql = new FreeSqlBuilder()
                .UseConnectionString(DataType.Sqlite, $"Data Source={badPath}")
                .UseAutoSyncStructure(false)
                .Build();
            using var badUowm = new UnitOfWorkManager(badFsql);
            var badOptions = Options.Create(new DomainEventOutboxOptions());
            using var badUow = new FreeSqlUnitOfWork(badUowm, new AggregateEventRegistry(),
                new DomainEventOutboxWriter(badUowm.Orm),
                new OutboxDispatcher(badUowm.Orm, _publisher, badOptions,
                    NullLogger<OutboxDispatcher>.Instance),
                NullLogger<FreeSqlUnitOfWork>.Instance);

            await Assert.ThrowsAnyAsync<Exception>(() => badUow.BeginAsync());
            Assert.Null(badUowm.Current);

            await badUow.CommitAsync();
            await badUow.RollbackAsync();
        }
        finally
        {
            try { Directory.Delete(badPath, recursive: true); } catch (IOException) { }
        }
    }

    private long RawCount() => _fsql.Select<TxRow>().Count();

    private long OutboxCount() => _fsql.Select<DomainEventOutboxEntry>().Count();

    private void InsertViaOrm(long id) => _uowm.Orm.Insert(new TxRow { Id = id }).ExecuteAffrows();

    private sealed class TxAggregate : EntityBase, IAggregateRoot
    {
        public void Raise(IDomainEvent domainEvent) => RaiseDomainEvent(domainEvent);
    }

    /// <summary>public 以便 Outbox 反序列化（System.Text.Json 需要可访问的具体类型）</summary>
    [EventType("Tests.TxEvent.v1")]
    public sealed record TxEvent(string Tag) : DomainEvent;
}