using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Install;
using MudAdmin.Seeding;

using NSubstitute;

namespace MudAdmin.UnitTests.Install;

public sealed class InstallServiceStateTests
{
    [Fact]
    public async Task 部署库切换到另一个库后已安装状态应回到未安装()
    {
        var (service, store, directory) = CreateService();
        try
        {
            var oldDatabase = Path.Combine(directory, "old.db");
            var currentDatabase = Path.Combine(directory, "current.db");
            await File.WriteAllTextAsync(oldDatabase, string.Empty);
            await File.WriteAllTextAsync(currentDatabase, string.Empty);
            await store.WriteAsync(InstalledState(oldDatabase));

            var status = await service.GetStatusAsync(null, localRequest: true);

            Assert.Equal(InstallStatuses.NotInstalled, status.Status);
        }
        finally
        {
            Cleanup(service, store, directory);
        }
    }

    [Fact]
    public async Task 部署库未变化时应保持已安装状态()
    {
        var (service, store, directory) = CreateService();
        try
        {
            var database = Path.Combine(directory, "current.db");
            await File.WriteAllTextAsync(database, string.Empty);
            await store.WriteAsync(InstalledState(database));

            var status = await service.GetStatusAsync(null, localRequest: true);

            Assert.Equal(InstallStatuses.Installed, status.Status);
        }
        finally
        {
            Cleanup(service, store, directory);
        }
    }

    [Fact]
    public async Task 待重启时旧运行配置不应否定已写入的安装目标()
    {
        var (service, store, directory) = CreateService();
        try
        {
            var oldDatabase = Path.Combine(directory, "current.db");
            var installedDatabase = Path.Combine(directory, "installed.db");
            await File.WriteAllTextAsync(oldDatabase, string.Empty);
            await File.WriteAllTextAsync(installedDatabase, string.Empty);
            var state = InstalledState(installedDatabase);
            state.RequiresRestart = true;
            state.RestartHint = "请重启服务";
            await store.WriteAsync(state);

            var status = await service.GetStatusAsync(null, localRequest: true);

            Assert.Equal(InstallStatuses.Installed, status.Status);
            Assert.True(status.RequiresRestart);
        }
        finally
        {
            Cleanup(service, store, directory);
        }
    }

    [Fact]
    public async Task 报告文件写入失败不得改写已安装状态()
    {
        var (service, store, directory) = CreateService(reportFileName: "blocked/report.json");
        try
        {
            var blocker = Path.Combine(directory, "blocked");
            await File.WriteAllTextAsync(blocker, "not a directory");
            var state = InstalledState(Path.Combine(directory, "current.db"));
            state.Status = InstallStatuses.Installed;

            await service.WriteReportAsync(state, CancellationToken.None);

            Assert.Equal(InstallStatuses.Installed, state.Status);
        }
        finally
        {
            Cleanup(service, store, directory);
        }
    }

    private static (InstallService Service, InstallStateStore Store, string Directory) CreateService(
        string reportFileName = "install-report.json")
    {
        var directory = Path.Combine(Path.GetTempPath(), $"mudadmin-install-state-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "current.db");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={database}",
                ["Redis:Configuration"] = "localhost:6379",
                ["Redis:Database"] = "0"
            })
            .Build();
        var options = new InstallOptions
        {
            ContentRoot = directory,
            StateFile = Path.Combine(directory, "install-state.json"),
            ConfigFile = Path.Combine(directory, "appsettings.Install.json"),
            LogFile = Path.Combine(directory, "install.log"),
            ReportFile = Path.Combine(directory, reportFileName),
            AllowLocalTokenBypass = true
        };
        var store = new InstallStateStore(options);
        var reloader = Substitute.For<IRuntimeConfigurationReloader>();
        var service = new InstallService(
            Options.Create(options),
            store,
            configuration,
            NullLogger<InstallService>.Instance,
            seedSynchronizer: null!,
            demoSeeder: null!,
            passwordVerifier: Substitute.For<MudAdmin.Api.Contracts.Security.IPasswordVerifier>(),
            scopeFactory: null!,
            reloader,
            startupSynchronizer: null!);
        return (service, store, directory);
    }

    private static InstallState InstalledState(string database) => new()
    {
        Status = InstallStatuses.Installed,
        Steps = InstallSteps.Create(),
        CompletedAt = DateTimeOffset.UtcNow,
        LastConfig = new InstallConnectionState
        {
            DatabaseProvider = "sqlite",
            DatabaseHost = string.Empty,
            DatabaseName = database,
            DatabaseUserName = string.Empty,
            RedisHost = "localhost",
            RedisPort = 6379,
            RedisDatabase = 0
        }
    };

    private static void Cleanup(InstallService service, InstallStateStore store, string directory)
    {
        service.Dispose();
        store.Dispose();
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}