using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Install;
using MudAdmin.Seeding;

using NSubstitute;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 安装状态安全边界：已安装标记与部署事实的双向校正、待重启不得被旧运行配置否定、
/// 报告写入失败不得反向改写状态。全部经真实协作类组装，不使用 <c>null!</c> 冒充依赖。
/// </summary>
public sealed class InstallServiceStateTests
{
    [Fact]
    public async Task 部署库切换到另一个库后已安装状态应回到未安装()
    {
        var (service, _, store, gate, directory) = CreateService();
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
            Cleanup(store, gate, directory);
        }
    }

    [Fact]
    public async Task 部署库未变化时应保持已安装状态()
    {
        var (service, _, store, gate, directory) = CreateService();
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
            Cleanup(store, gate, directory);
        }
    }

    [Fact]
    public async Task 待重启时旧运行配置不应否定已写入的安装目标()
    {
        var (service, _, store, gate, directory) = CreateService();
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
            Cleanup(store, gate, directory);
        }
    }

    [Fact]
    public async Task 报告文件写入失败不得改写已安装状态()
    {
        var (_, journal, store, gate, directory) = CreateService(reportFileName: "blocked/report.json");
        try
        {
            var blocker = Path.Combine(directory, "blocked");
            await File.WriteAllTextAsync(blocker, "not a directory");
            var state = InstalledState(Path.Combine(directory, "current.db"));

            await journal.WriteReportAsync(state, mode: "single", configWritable: true, CancellationToken.None);

            Assert.Equal(InstallStatuses.Installed, state.Status);
        }
        finally
        {
            Cleanup(store, gate, directory);
        }
    }

    private static (InstallService Service, InstallJournal Journal, InstallStateStore Store, InstallAccessGate Gate,
        string Directory) CreateService(string reportFileName = "install-report.json")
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
        var wrapped = Options.Create(options);
        var store = new InstallStateStore(wrapped);
        var normalizer = new InstallSpecNormalizer(wrapped, configuration);
        var databaseProbe = Substitute.For<IDatabaseProbe>();
        databaseProbe.Provider.Returns("sqlite");
        var vectorProbe = Substitute.For<IVectorStoreProbe>();
        vectorProbe.Provider.Returns("builtin");
        var probeService = new InstallProbeService([databaseProbe], Substitute.For<IRedisProbe>(), [vectorProbe],
            NullLogger<InstallProbeService>.Instance);
        var reloader = Substitute.For<IRuntimeConfigurationReloader>();
        var journal = new InstallJournal(store, wrapped, TimeProvider.System, NullLogger<InstallJournal>.Instance);
        var gate = new InstallAccessGate(store, wrapped, journal, TimeProvider.System);
        var statusService = new InstallStatusService(store, wrapped, normalizer, probeService, reloader,
            TimeProvider.System, NullLogger<InstallStatusService>.Instance);
        var provisioner = new InstallDatabaseProvisioner(wrapped, configuration,
            NullLogger<InstallDatabaseProvisioner>.Instance);
        var catalog = new InstallStepCatalog(StubSteps());
        var runner = new InstallRunner(gate, catalog, journal, provisioner, NullLogger<InstallRunner>.Instance);
        var service = new InstallService(gate, statusService, probeService, normalizer, runner, journal);
        return (service, journal, store, gate, directory);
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

    private static IInstallStep[] StubSteps()
        =>
        [
            new StubStep(InstallSteps.Validate),
            new StubStep(InstallSteps.Database),
            new StubStep(InstallSteps.VectorStore),
            new StubStep(InstallSteps.Schema),
            new StubStep(InstallSteps.Seed),
            new StubStep(InstallSteps.Admin),
            new StubStep(InstallSteps.Config),
            new StubStep(InstallSteps.Verify)
        ];

    private static void Cleanup(InstallStateStore store, InstallAccessGate gate, string directory)
    {
        gate.Dispose();
        store.Dispose();
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>仅供装配校验使用的步骤占位（不执行任何动作）。</summary>
    private sealed class StubStep(string key) : IInstallStep
    {
        public string Key { get; } = key;

        public bool ForceRunOnRetry => false;

        public Task<string> ExecuteAsync(InstallRunContext context, CancellationToken cancellationToken)
            => Task.FromResult(string.Empty);
    }
}
