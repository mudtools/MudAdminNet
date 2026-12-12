using FreeSql;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.UnitTests.Persistence.Schema;

/// <summary>
/// 读写分离路由（docs/需求说明-01-系统基础设施.md / FreeSql:SlaveEnabled）：
/// 无事务读走从库、事务中回退主库（读己之写）；未启用时从库键复用主库原始实例。
/// </summary>
public sealed class ReadOnlyDatabaseTests
{
    private static IFreeSql Sqlite(string name)
        => new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={name};Mode=Memory;Cache=Shared")
            .UseAutoSyncStructure(false)
            .Build();

    [Fact]
    public void 无事务时应走从库_事务中应回退主库()
    {
        var master = Sqlite("master-" + Guid.NewGuid().ToString("N"));
        var slave = Sqlite("slave-" + Guid.NewGuid().ToString("N"));
        var unitOfWork = new UnitOfWorkManager(master);
        var database = new ReadOnlyDatabase(unitOfWork.Orm, slave, unitOfWork);

        Assert.Same(slave, database.Orm);

        using (var scope = unitOfWork.Begin(Propagation.Required))
        {
            Assert.NotNull(unitOfWork.Current);
            Assert.Same(unitOfWork.Orm, database.Orm);
            scope.Commit();
        }

        Assert.Same(slave, database.Orm);
    }

    [Fact]
    public void 未启用读写分离时应复用主库原始实例()
    {
        using var provider = BuildProvider(slaveEnabled: false, slaveConnection: null);
        var raw = provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        var slave = provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlSlaveKey);

        Assert.Same(raw, slave);
    }

    [Fact]
    public void 启用读写分离时应构建独立从库实例()
    {
        using var provider = BuildProvider(slaveEnabled: true,
            slaveConnection: $"Data Source=slave-{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        var raw = provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        var slave = provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlSlaveKey);

        Assert.NotSame(raw, slave);
    }

    [Fact]
    public void 只读入口应在容器中可解析()
    {
        using var provider = BuildProvider(slaveEnabled: false, slaveConnection: null);
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ReadOnlyDatabase>());
    }

    private static ServiceProvider BuildProvider(bool slaveEnabled, string? slaveConnection)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminFreeSql(options =>
        {
            options.Provider = "sqlite";
            options.ConnectionString = $"Data Source=master-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
            options.AutoSyncStructure = false;
            options.SlaveEnabled = slaveEnabled;
            options.SlaveConnectionString = slaveConnection;
        });
        return services.BuildServiceProvider();
    }
}
