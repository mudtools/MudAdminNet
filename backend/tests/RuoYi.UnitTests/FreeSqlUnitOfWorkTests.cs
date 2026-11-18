using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using RuoYi.Infrastructure.Persistence.UnitOfWork;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.UnitTests;

/// <summary>
/// 工作单元适配器测试（transaction-refactor-plan §4.2，Sqlite 本地库）：
/// 嵌套深度计数/回滚/事件尽力而为/Dispose 兜底（阻断 UnitOfWorkManager 自动提交）。
/// 写入一律经 uowm.Orm（即 Scoped IFreeSql 的等价物），验证环境化传播链路。
/// </summary>
public sealed class FreeSqlUnitOfWorkTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ruoyi_tx_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly UnitOfWorkManager _uowm;
    private readonly AggregateEventRegistry _registry = new();
    private readonly IPublisher _publisher = Substitute.For<IPublisher>();
    private readonly FreeSqlUnitOfWork _uow;

    public FreeSqlUnitOfWorkTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        // 探针表先于任何事务建好（生产 DbFirst 语义：表已存在；事务内 DDL 会锁库）
        _fsql.CodeFirst.SyncStructure<TxRow>();
        _uowm = new UnitOfWorkManager(_fsql);
        _uow = new FreeSqlUnitOfWork(_uowm, _registry, _publisher, NullLogger<FreeSqlUnitOfWork>.Instance);
    }

    public void Dispose()
    {
        _uow.Dispose();
        _uowm.Dispose();
        _fsql.Dispose();
        System.Data.SQLite.SQLiteConnection.ClearAllPools();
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
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());

        await _uow.CommitAsync(); // 根提交：一次性落地 + 派发

        Assert.Equal(2, RawCount());
        await _publisher.Received(1).Publish(domainEvent, Arg.Any<CancellationToken>());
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
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());

        // 引擎可复用：回滚后新事务正常提交
        await _uow.BeginAsync();
        InsertViaOrm(2);
        await _uow.CommitAsync();
        Assert.Equal(1, RawCount());
    }

    [Fact]
    public async Task 事件派发失败不应影响已提交数据()
    {
        _publisher.When(p => p.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>()))
            .Do(_ => throw new InvalidOperationException("派发失败"));

        await _uow.BeginAsync();
        InsertViaOrm(1);
        var aggregate = new TxAggregate();
        aggregate.Raise(new TxEvent("best-effort"));
        _uow.Track(aggregate);

        await _uow.CommitAsync();

        Assert.Equal(1, RawCount());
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
        await _publisher.DidNotReceive().Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>());

        await _uow.BeginAsync();
        InsertViaOrm(2);
        IDomainEvent domainEvent = new TxEvent("dedup");
        aggregate.Raise(domainEvent);
        _uow.Track(aggregate);
        _uow.Track(aggregate); // 去重：同一聚合只派发一次
        await _uow.CommitAsync();

        Assert.Equal(1, RawCount());
        await _publisher.Received(1).Publish(domainEvent, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 未Begin直接Commit应为安全空操作()
    {
        await _uow.CommitAsync();
        Assert.Equal(0, RawCount());
    }

    /// <summary>Begin 抛异常（连接失败）时深度不得泄漏：后续 Commit/Rollback 仍为安全空操作</summary>
    [Fact]
    public async Task 开事务失败不应残留深度与事务状态()
    {
        // 坏引擎：数据源指向目录，Sqlite 连接必然失败
        var badPath = Path.Combine(Path.GetTempPath(), $"ruoyi_tx_bad_{Guid.NewGuid():N}");
        Directory.CreateDirectory(badPath);
        try
        {
            using var badFsql = new FreeSqlBuilder()
                .UseConnectionString(DataType.Sqlite, $"Data Source={badPath}")
                .UseAutoSyncStructure(false)
                .Build();
            using var badUowm = new UnitOfWorkManager(badFsql);
            using var badUow = new FreeSqlUnitOfWork(badUowm, new AggregateEventRegistry(), _publisher,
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

    private void InsertViaOrm(long id) => _uowm.Orm.Insert(new TxRow { Id = id }).ExecuteAffrows();

    private sealed class TxAggregate : EntityBase, IAggregateRoot
    {
        public void Raise(IDomainEvent domainEvent) => RaiseDomainEvent(domainEvent);
    }

    private sealed record TxEvent(string Tag) : DomainEvent;
}