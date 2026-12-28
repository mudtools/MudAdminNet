using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using FreeSql;
using Mediator;

using MudAdmin.Caching.Redis;
using MudAdmin.Persistence.FreeSql.Persistence;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.Install.Ports;
using MudAdmin.Http.Outbound;
using MudAdmin.Install;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 安装向导装配：DI 注册形态（门面单例、状态读取器同一实现）、步骤 8 项与顺序、构建期校验通过。
/// </summary>
public sealed class InstallExtensionsTests
{
    [Fact]
    public void 装配后应能解析门面_运行编排与步骤目录且步骤顺序固定()
    {
        using var provider = BuildProvider(out var services, out _);

        var first = provider.GetRequiredService<IInstallService>();
        var second = provider.GetRequiredService<IInstallService>();
        Assert.Same(first, second);

        var catalog = provider.GetRequiredService<InstallStepCatalog>();
        Assert.Equal(
        [
            InstallSteps.Validate,
            InstallSteps.Database,
            InstallSteps.VectorStore,
            InstallSteps.Schema,
            InstallSteps.Seed,
            InstallSteps.Admin,
            InstallSteps.Config,
            InstallSteps.Verify
        ], catalog.Ordered.Select(step => step.Key));

        Assert.Equal(8, provider.GetServices<IInstallStep>().Count());
        Assert.NotNull(provider.GetRequiredService<InstallRunner>());
        Assert.NotNull(provider.GetRequiredService<InstallVerifier>());
    }

    [Fact]
    public void 装配后应能解析全部探针与安装协作类()
    {
        using var provider = BuildProvider(out _, out _);

        // ValidateOnBuild/ValidateScopes 已在 BuildProvider 内启用，能解析即说明依赖闭包完整且未捕获 Scoped
        Assert.Equal(5, provider.GetServices<IDatabaseProbe>().Count());
        Assert.NotNull(provider.GetRequiredService<IRedisProbe>());
        Assert.Equal(2, provider.GetServices<IVectorStoreProbe>().Count());

        var collaborators = new[]
        {
            typeof(InstallSpecNormalizer),
            typeof(InstallJournal),
            typeof(InstallAccessGate),
            typeof(InstallStatusService),
            typeof(InstallDatabaseProvisioner),
            typeof(InstallDataSeeder),
            typeof(InstallConfigPublisher),
            typeof(InstallVerifier),
            typeof(InstallRuntimeScope),
            typeof(InstallRunner)
        };
        foreach (var collaborator in collaborators)
        {
            Assert.NotNull(provider.GetRequiredService(collaborator));
        }
    }

    [Fact]
    public void 状态读取器应与唯一状态存储同一实例()
    {
        using var provider = BuildProvider(out _, out _);

        var store = provider.GetRequiredService<InstallStateStore>();
        var reader = provider.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IInstallStateReader>();

        Assert.Same(store, reader);
    }

    private static ServiceProvider BuildProvider(out IServiceCollection services, out string directory)
    {
        directory = Path.Combine(Path.GetTempPath(), $"mudadmin-install-di-{Guid.NewGuid():N}");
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

        services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(NullLoggerProvider.Instance));
        // 组合根（Api 宿主）已提供的基础设施：配置、时钟、密码校验与 ORM 句柄
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(Substitute.For<IPasswordVerifier>());
        // ORM 句柄与连接热替换入口（运行期热加载的真实依赖）
        services.AddMudAdminFreeSql();
        services.AddSingleton(Substitute.For<IRedisConnectionReloader>());
        services.AddSingleton(Substitute.For<IPublisher>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>());
        // 启动数据同步已改为构造注入种子包；测试模拟的宿主基础设施提供空包
        services.AddSingleton(AiAssetSeedBundle.Empty);
        services.AddMudAdminOutboundHttp();
        services.AddMudAdminInstall(configuration, directory);

        var options = new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true };
        return services.BuildServiceProvider(options);
    }
}
