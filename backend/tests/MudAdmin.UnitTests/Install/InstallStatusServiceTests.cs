using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Install;

using NSubstitute;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 状态组装口径：部署形态判定、环境预检必检项、状态 VO 对部署配置的回显（含向量存储提供方）。
/// </summary>
public sealed class InstallStatusServiceTests
{
    private static readonly string[] DeployModes = ["single", "managed"];

    [Fact]
    public void 配置声明托管模式时应进入托管形态且不写配置()
    {
        var (service, _, _) = CreateService(new Dictionary<string, string?>
        {
            ["Install:ManagedMode"] = "true"
        });

        Assert.True(service.IsManagedMode);
        Assert.Equal("managed", service.Mode);
    }

    [Fact]
    public void 预检应包含部署形态_配置写入能力_数据库驱动_服务时间与令牌项()
    {
        var (service, _, clock) = CreateService();

        var precheck = service.BuildPrecheckVo(localRequest: false);

        // 本机可写时为单机部署；容器环境下由 IsManagedMode 命中托管，二者必居其一
        Assert.Contains(precheck.Mode, DeployModes);
        Assert.Equal(service.Mode, precheck.Mode);
        Assert.True(precheck.TokenRequired);
        Assert.Equal(clock.GetUtcNow(), precheck.ServerTime);
        var keys = precheck.Items.Select(item => item.Key).ToList();
        Assert.Contains("mode", keys);
        Assert.Contains("configWritable", keys);
        Assert.Contains("database", keys);
        Assert.Contains("connection", keys);
        Assert.Contains("clock", keys);
        Assert.Contains("token", keys);
    }

    [Fact]
    public void 未安装状态应回显部署配置的向量存储提供方()
    {
        var (service, _, _) = CreateService(new Dictionary<string, string?>
        {
            ["Ai:VectorStore:Provider"] = "PgVector"
        });
        var state = new InstallState { Status = InstallStatuses.NotInstalled, Steps = InstallSteps.Create() };

        var status = service.BuildStatus(state, token: null, localRequest: false);

        Assert.Equal("PgVector", status.VectorStoreProvider);
    }

    [Fact]
    public void 已安装状态应优先回显安装记录中的向量存储提供方()
    {
        var (service, _, _) = CreateService(new Dictionary<string, string?>
        {
            ["Ai:VectorStore:Provider"] = "PgVector"
        });
        var state = new InstallState
        {
            Status = InstallStatuses.Installed,
            Steps = InstallSteps.Create(),
            VectorStoreProvider = "Qdrant"
        };

        var status = service.BuildStatus(state, token: null, localRequest: false);

        Assert.Equal("Qdrant", status.VectorStoreProvider);
    }

    /// <summary>固定时钟，避免与真实时间竞争。</summary>
    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static (InstallStatusService Service, InstallStateStore Store, TimeProvider Clock) CreateService(
        IDictionary<string, string?>? extra = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"mudadmin-status-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "current.db");
        var values = new Dictionary<string, string?>
        {
            ["FreeSql:Provider"] = "sqlite",
            ["FreeSql:ConnectionString"] = $"Data Source={database}",
            ["Redis:Configuration"] = "localhost:6379",
            ["Redis:Database"] = "0"
        };
        foreach (var pair in extra ?? new Dictionary<string, string?>())
        {
            values[pair.Key] = pair.Value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        // 与装配入口一致：先绑 Install 节，再补部署路径相关字段
        var options = configuration.GetSection("Install").Get<InstallOptions>() ?? new InstallOptions();
        options.ContentRoot = directory;
        options.StateFile = Path.Combine(directory, "install-state.json");
        options.ConfigFile = Path.Combine(directory, "appsettings.Install.json");
        options.LogFile = Path.Combine(directory, "install.log");
        options.ReportFile = Path.Combine(directory, "install-report.json");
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
        var clock = new FakeClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var service = new InstallStatusService(store, wrapped, normalizer, probeService, reloader, clock,
            NullLogger<InstallStatusService>.Instance);
        return (service, store, clock);
    }
}
