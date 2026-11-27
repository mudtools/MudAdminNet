using System.Runtime.CompilerServices;

using FreeSql;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests;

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
