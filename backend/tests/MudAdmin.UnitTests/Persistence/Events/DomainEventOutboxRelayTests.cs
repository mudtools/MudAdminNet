using System.Runtime.CompilerServices;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Caching.Redis;
using MudAdmin.Hosting.Composition;
using MudAdmin.Persistence.FreeSql;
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

    [Fact]
    public async Task 应用进入停止状态后未等StopAsync中继也应退出轮询()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FreeSql:ConnectionString"] = "Data Source=:memory:"
        }).Build();
        var (monitor, _) = CreateMonitor(Options(TempDbPath()));
        var firstCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Substitute.For<IInstallStateReader>();
        reader.IsInstalledAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            firstCheck.TrySetResult();
            return Task.FromResult(false);
        });
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(monitor);
        services.AddSingleton(reader);
        services.AddMudAdminFreeSql();
        using var provider = services.BuildServiceProvider();

        using var appStoppingCts = new CancellationTokenSource();
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStarted.Returns(CancellationToken.None);
        lifetime.ApplicationStopped.Returns(CancellationToken.None);
        lifetime.ApplicationStopping.Returns(_ => appStoppingCts.Token);
        lifetime.When(x => x.StopApplication()).Do(_ => appStoppingCts.Cancel());

        using var relay = new DomainEventOutboxRelay(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new DomainEventOutboxOptions { PollIntervalSeconds = 10 }),
            lifetime,
            NullLogger<DomainEventOutboxRelay>.Instance);

        await relay.StartAsync(CancellationToken.None);
        await firstCheck.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // 模拟优雅停机已开始但逆序 StopAsync 尚未轮到本中继
        lifetime.StopApplication();

        await relay.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void 中继角色应按配置解析为三态()
    {
        Assert.Equal(OutboxRelayMode.Primary,
            PersistenceServiceCollectionExtensions.ResolveOutboxRelayMode(
                new ConfigurationBuilder().Build()));
        Assert.Equal(OutboxRelayMode.Failover,
            PersistenceServiceCollectionExtensions.ResolveOutboxRelayMode(
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Outbox:Relay:Mode"] = "Failover"
                }).Build()));
        Assert.Equal(OutboxRelayMode.Disabled,
            PersistenceServiceCollectionExtensions.ResolveOutboxRelayMode(
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Outbox:Relay:Mode"] = "Disabled"
                }).Build()));
    }

    [Fact]
    public void 非法中继角色应被启动自检拒绝()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Outbox:Relay:Mode"] = "Bogus"
        }).Build();

        Assert.Throws<InvalidOperationException>(() => configuration.ValidateOutboxRelayMode());

        configuration["Outbox:Relay:Mode"] = "primary";
        configuration.ValidateOutboxRelayMode();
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
