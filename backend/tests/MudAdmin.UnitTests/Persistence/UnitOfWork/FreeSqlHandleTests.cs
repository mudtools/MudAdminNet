using System.Runtime.CompilerServices;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Caching.Redis;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Persistence.UnitOfWork;

/// <summary>
/// FreeSql 句柄（安装完成后免重启生效的关键）：
/// 1) 未配置连接串时抛中文异常，且异常不被 DI 缓存（装前被 /health/ready 提前命中也只失败当次）；
/// 2) 尚未构建实例时，配置变为安装写入值后首次解析即为新连接（首次安装的主路径）；
/// 3) 已按旧连接构建过实例时不做替换，Reload 明确返回"需重启"，不假装已生效。
/// 配置源 → IOptionsMonitor 的联动由 <see cref="ConfigFileExtensionsTests"/> 覆盖。
/// </summary>
public sealed class FreeSqlHandleTests
{
    [Fact]
    public void 未配置连接串时应抛出中文提示且每次解析都失败()
    {
        var (monitor, _) = CreateMonitor(new FreeSqlOptions());
        using var provider = BuildProvider(monitor);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var scope = provider.CreateScope();
            var exception = Assert.Throws<InvalidOperationException>(() =>
                scope.ServiceProvider.GetRequiredService<IFreeSql>());
            Assert.Contains("尚未配置数据库连接", exception.Message, StringComparison.Ordinal);
        }

        Assert.Equal(FreeSqlReloadResult.NotConfigured, provider.GetRequiredService<FreeSqlHandle>().Reload());
    }

    [Fact]
    public void 尚未构建实例时配置生效后应连到新库()
    {
        var staleDb = TempDbPath();
        var installedDb = TempDbPath();
        var (monitor, apply) = CreateMonitor(SqliteOptions(staleDb));
        using var provider = BuildProvider(monitor);

        // 模拟安装向导写入 appsettings.Install.json 并重载配置（此处只替换选项快照）
        apply(SqliteOptions(installedDb));
        Assert.Equal(FreeSqlReloadResult.Applied, provider.GetRequiredService<FreeSqlHandle>().Reload());

        using (var scope = provider.CreateScope())
        {
            var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
            Assert.Equal(1L, fsql.Ado.ExecuteScalar("SELECT 1"));
        }

        Assert.True(File.Exists(installedDb));
        Assert.False(File.Exists(staleDb));
    }

    [Fact]
    public void 已按同一配置构建实例时重载应判定无需重启()
    {
        var database = TempDbPath();
        var (monitor, _) = CreateMonitor(SqliteOptions(database));
        using var provider = BuildProvider(monitor);

        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        }

        Assert.Equal(FreeSqlReloadResult.Applied, provider.GetRequiredService<FreeSqlHandle>().Reload());
    }

    [Fact]
    public void 已按旧配置构建实例时重载应降级为需重启()
    {
        var currentDb = TempDbPath();
        var nextDb = TempDbPath();
        var (monitor, apply) = CreateMonitor(SqliteOptions(currentDb));
        using var provider = BuildProvider(monitor);

        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        }

        apply(SqliteOptions(nextDb));

        // keyed 单例已被 DI 缓存：句柄不再替换，明确要求重启，避免"新旧连接混用"的静默分裂
        Assert.Equal(FreeSqlReloadResult.RestartRequired, provider.GetRequiredService<FreeSqlHandle>().Reload());
        Assert.False(File.Exists(nextDb));
    }

    [Fact]
    public void 关闭自动建表后解析实例不得创建业务表()
    {
        var database = TempDbPath();
        var (monitor, _) = CreateMonitor(SqliteOptions(database));
        using var provider = BuildProvider(monitor);

        using var scope = provider.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        var tableCount = fsql.Ado.ExecuteScalar(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'sys_user'");
        Assert.Equal(0L, tableCount);
    }

    [Fact]
    public void 从库尚未解析时允许按新配置启用并切换目标()
    {
        var primaryDb = TempDbPath();
        var firstReplicaDb = TempDbPath();
        var nextReplicaDb = TempDbPath();
        var initial = SqliteOptions(primaryDb);
        initial.SlaveEnabled = true;
        initial.SlaveConnectionString = $"Data Source={firstReplicaDb}";
        var (monitor, apply) = CreateMonitor(initial);
        using var provider = BuildProvider(monitor);

        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        }

        var enabled = SqliteOptions(primaryDb);
        enabled.SlaveEnabled = true;
        enabled.SlaveConnectionString = $"Data Source={firstReplicaDb}";
        apply(enabled);
        Assert.Equal(FreeSqlReloadResult.Applied, provider.GetRequiredService<FreeSqlHandle>().Reload());

        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlSlaveKey);
        }

        enabled.SlaveConnectionString = $"Data Source={nextReplicaDb}";
        Assert.Equal(FreeSqlReloadResult.RestartRequired, provider.GetRequiredService<FreeSqlHandle>().Reload());
        Assert.False(File.Exists(nextReplicaDb));
    }

    [Fact]
    public void 从库已经解析后禁用从库应要求重启()
    {
        var primaryDb = TempDbPath();
        var replicaDb = TempDbPath();
        var initial = SqliteOptions(primaryDb);
        initial.SlaveEnabled = true;
        initial.SlaveConnectionString = $"Data Source={replicaDb}";
        var (monitor, apply) = CreateMonitor(initial);
        using var provider = BuildProvider(monitor);

        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlSlaveKey);
        }

        apply(SqliteOptions(primaryDb));
        Assert.Equal(FreeSqlReloadResult.RestartRequired, provider.GetRequiredService<FreeSqlHandle>().Reload());
    }

    [Fact]
    public void 主库已构建后切换自动建表开关应要求重启()
    {
        var database = TempDbPath();
        var initial = SqliteOptions(database);
        var (monitor, apply) = CreateMonitor(initial);
        using var provider = BuildProvider(monitor);

        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        }

        initial.AutoSyncStructure = true;
        Assert.Equal(FreeSqlReloadResult.RestartRequired, provider.GetRequiredService<FreeSqlHandle>().Reload());
    }

    [Fact]
    public async Task 数据库需要重启时仍应尝试切换缓存()
    {
        var currentDb = TempDbPath();
        var nextDb = TempDbPath();
        var (monitor, apply) = CreateMonitor(SqliteOptions(currentDb));
        var configuration = new ConfigurationBuilder().Build();
        var redis = Substitute.For<IRedisConnectionReloader>();
        redis.ReloadAsync(Arg.Any<CancellationToken>()).Returns(MudAdmin.Caching.Redis.RedisReloadOutcome.Ready);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(monitor);
        services.AddSingleton(redis);
        services.AddMudAdminFreeSql();
        using var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        }

        apply(SqliteOptions(nextDb));
        var reloader = new RuntimeConfigurationReloader(configuration,
            provider.GetRequiredService<FreeSqlHandle>(), redis,
            NullLogger<RuntimeConfigurationReloader>.Instance);

        var result = await reloader.ReloadAsync();

        Assert.False(result.DatabaseReady);
        Assert.True(result.CacheReady);
        Assert.Equal("数据库连接已按旧配置建立", result.Failure);
        await redis.Received(1).ReloadAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 连接池不由系统退出事件提前释放且随容器停机释放()
    {
        var database = TempDbPath();
        var (monitor, _) = CreateMonitor(SqliteOptions(database));
        var provider = BuildProvider(monitor);
        var handle = provider.GetRequiredService<FreeSqlHandle>();
        var primary = handle.Primary;

        Assert.False(primary.Ado.MasterPool.Policy.IsAutoDisposeWithSystem);

        provider.Dispose();

        Assert.Throws<ObjectDisposedException>(() => _ = handle.Primary);
    }

    private static FreeSqlOptions SqliteOptions(string database) => new()
    {
        Provider = "sqlite",
        ConnectionString = $"Data Source={database}",
        AutoSyncStructure = false
    };

    /// <summary>可变选项快照替身：每次读取 CurrentValue 都取最新值（等价于配置重载后的 IOptionsMonitor）</summary>
    private static (IOptionsMonitor<FreeSqlOptions> Monitor, Action<FreeSqlOptions> Apply) CreateMonitor(
        FreeSqlOptions initial)
    {
        var box = new StrongBox<FreeSqlOptions>(initial);
        var monitor = Substitute.For<IOptionsMonitor<FreeSqlOptions>>();
        monitor.CurrentValue.Returns(_ => box.Value);
        return (monitor, value => box.Value = value);
    }

    private static ServiceProvider BuildProvider(IOptionsMonitor<FreeSqlOptions> monitor)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(monitor);
        services.AddMudAdminFreeSql();
        return services.BuildServiceProvider();
    }

    private static string TempDbPath()
        => Path.Combine(Path.GetTempPath(), $"mudadmin-hot-reload-{Guid.NewGuid():N}.db");
}
