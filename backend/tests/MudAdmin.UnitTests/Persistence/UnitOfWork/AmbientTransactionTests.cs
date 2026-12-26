using FreeSql;

using Mediator;

using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;


using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.UnitOfWork;

/// <summary>
/// 环境化事务传播测试（docs/需求说明-01-系统基础设施.md，Sqlite 本地库）：
/// 经真实 AddMudAdminFreeSql 装配（keyed 原始单例 + Scoped UnitOfWorkManager + Scoped IFreeSql 代理），
/// 不经任何仓储，证明管道→代理链路对任意 CRUD 生效。
/// </summary>
public sealed class AmbientTransactionTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ambient_{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 事务内写入应同事务可见且回滚后无痕迹()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var uowm = scope.ServiceProvider.GetRequiredService<UnitOfWorkManager>();

        await uow.BeginAsync();
        Assert.NotNull(uowm.Current!.GetOrBeginTransaction(false));

        fsql.Insert(new TxRow { Id = 1 }).ExecuteAffrows();

        // 同事务读侧可见未提交写入；keyed 原始实例（独立连接）不可见
        Assert.Equal(1, fsql.Select<TxRow>().Count());
        Assert.Equal(0, RawCount(provider));

        await uow.RollbackAsync();
        Assert.Null(uowm.Current);
        Assert.Equal(0, RawCount(provider));
    }

    [Fact]
    public async Task 事务内写入应在提交后落地()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var uowm = scope.ServiceProvider.GetRequiredService<UnitOfWorkManager>();

        await uow.BeginAsync();
        fsql.Insert(new TxRow { Id = 1 }).ExecuteAffrows();
        Assert.Equal(0, RawCount(provider));

        await uow.CommitAsync();
        Assert.Null(uowm.Current);
        Assert.Equal(1, RawCount(provider));
    }

    [Fact]
    public void 无事务作用域写入应即落地()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var uowm = scope.ServiceProvider.GetRequiredService<UnitOfWorkManager>();

        Assert.Null(uowm.Current);
        fsql.Insert(new TxRow { Id = 1 }).ExecuteAffrows();

        Assert.Equal(1, RawCount(provider));
    }

    [Fact]
    public async Task 提交后同作用域再写入应走默认连接()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var uowm = scope.ServiceProvider.GetRequiredService<UnitOfWorkManager>();

        await uow.BeginAsync();
        fsql.Insert(new TxRow { Id = 1 }).ExecuteAffrows();
        await uow.CommitAsync();

        // 通知消费者场景：提交后同作用域继续写入，无需再开事务即落地
        fsql.Insert(new TxRow { Id = 2 }).ExecuteAffrows();
        Assert.Null(uowm.Current);
        Assert.Equal(2, RawCount(provider));
    }

    /// <summary>
    /// 并行分支必须各自创建独立作用域：不同 Scope 的 UoW 经 AsyncLocal 互不串扰，
    /// 并发提交互不污染（Sqlite 单写者由连接 busy timeout 串行化）。
    /// </summary>
    [Fact]
    public async Task 不同作用域并行事务应互不干扰()
    {
        using var provider = BuildProvider();

        var first = Task.Run(async () =>
        {
            using var scope = provider.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
            var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
            await uow.BeginAsync();
            fsql.Insert(new TxRow { Id = 1 }).ExecuteAffrows();
            await uow.CommitAsync();
        });
        var second = Task.Run(async () =>
        {
            using var scope = provider.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
            var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
            await uow.BeginAsync();
            fsql.Insert(new TxRow { Id = 2 }).ExecuteAffrows();
            await uow.CommitAsync();
        });

        await Task.WhenAll(first, second);
        Assert.Equal(2, RawCount(provider));
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminFreeSql(o =>
        {
            o.Provider = "sqlite";
            o.ConnectionString = $"Data Source={_dbPath}";
        });
        services.AddScoped<MudAdmin.Api.Contracts.Persistence.IUnitOfWork, FreeSqlUnitOfWork>();
        services.AddSingleton(Substitute.For<IPublisher>());
        var provider = services.BuildServiceProvider();

        // 装配关闭自动建表（DbFirst 语义）：探针表显式同步
        provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey)
            .CodeFirst.SyncStructure<TxRow>();
        return provider;
    }

    private static long RawCount(ServiceProvider provider)
        => provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey).Select<TxRow>().Count();
}