using System.Runtime.CompilerServices;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Caching.Redis;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Persistence.Events;

public sealed class DomainEventOutboxRelayTests
{
    [Fact]
    public async Task 数据库目标需重启时不得继续派发()
    {
        var currentPath = TempDbPath();
        var nextPath = TempDbPath();
        var (monitor, apply) = CreateMonitor(Options(currentPath));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FreeSql:ConnectionString"] = $"Data Source={currentPath}"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(monitor);
        services.AddMudAdminFreeSql();
        using var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        }

        apply(Options(nextPath));

        Assert.False(await DomainEventOutboxRelay.IsDatabaseReadyAsync(provider, CancellationToken.None));
        Assert.False(File.Exists(nextPath));
    }

    [Fact]
    public async Task 未配置数据库时应跳过()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        using var provider = services.BuildServiceProvider();

        Assert.False(await DomainEventOutboxRelay.IsDatabaseReadyAsync(provider, CancellationToken.None));
    }

    [Fact]
    public async Task 安装标记未完成时应跳过()
    {
        var (monitor, _) = CreateMonitor(Options(TempDbPath()));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FreeSql:ConnectionString"] = "Data Source=:memory:"
        }).Build();
        var reader = Substitute.For<IInstallStateReader>();
        reader.IsInstalledAsync(Arg.Any<CancellationToken>()).Returns(false);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(monitor);
        services.AddSingleton(reader);
        services.AddMudAdminFreeSql();
        using var provider = services.BuildServiceProvider();

        Assert.False(await DomainEventOutboxRelay.IsDatabaseReadyAsync(provider, CancellationToken.None));

        reader.IsInstalledAsync(Arg.Any<CancellationToken>()).Returns(true);
        Assert.True(await DomainEventOutboxRelay.IsDatabaseReadyAsync(provider, CancellationToken.None));
    }

    private static FreeSqlOptions Options(string database) => new()
    {
        Provider = "sqlite",
        ConnectionString = $"Data Source={database}",
        AutoSyncStructure = false
    };

    private static (IOptionsMonitor<FreeSqlOptions> Monitor, Action<FreeSqlOptions> Apply) CreateMonitor(
        FreeSqlOptions initial)
    {
        var box = new StrongBox<FreeSqlOptions>(initial);
        var monitor = Substitute.For<IOptionsMonitor<FreeSqlOptions>>();
        monitor.CurrentValue.Returns(_ => box.Value);
        return (monitor, value => box.Value = value);
    }

    private static string TempDbPath()
        => Path.Combine(Path.GetTempPath(), $"mudadmin-outbox-{Guid.NewGuid():N}.db");
}
