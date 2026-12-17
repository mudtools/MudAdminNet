using System.Reflection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Application.Install;
using MudAdmin.Hosting.Configuration;

namespace MudAdmin.Install;

/// <summary>安装向导装配入口（仅 Api 宿主调用，避免 JobWorker 等进程误创建安装状态）。</summary>
public static class InstallExtensions
{
    /// <summary>
    /// 注册安装向导服务。状态文件默认落在部署目录；目录只读时降级到系统临时目录，
    /// 同时由 <see cref="InstallService.IsConfigWritable"/> 判定为托管模式。
    /// </summary>
    public static IServiceCollection AddMudAdminInstall(this IServiceCollection services, IConfiguration configuration,
        string contentRoot, Assembly[]? moduleAssemblies = null)
    {
        var writable = ProbeWritable(contentRoot);
        var stateRoot = writable ? contentRoot : Path.Combine(Path.GetTempPath(), "mudadmin-net-install");

        services.Configure<InstallOptions>(options =>
        {
            configuration.GetSection("Install").Bind(options);
            options.ContentRoot = contentRoot;

            if (string.IsNullOrWhiteSpace(options.StateFile))
            {
                options.StateFile = Path.Combine(stateRoot, "install-state.json");
            }
            options.ConfigFile = ConfigFileExtensions.ResolveInstallConfigPath(contentRoot, options.ConfigFile);
            if (string.IsNullOrWhiteSpace(options.LogFile))
            {
                options.LogFile = Path.Combine(stateRoot, "logs", "install.log");
            }
            if (string.IsNullOrWhiteSpace(options.ReportFile))
            {
                options.ReportFile = Path.Combine(stateRoot, "logs", "install-report.json");
            }

            options.ModuleAssemblies = moduleAssemblies ?? [];
        });

        // 种子引擎（同步/演示/启动补种）由 Seeding 统一装配
        services.AddMudAdminSeeding(moduleAssemblies);

        // InstallStateStore 直接注入 InstallOptions（非 IOptions），需显式提供解析后的实例
        services.AddSingleton<InstallOptions>(sp => sp.GetRequiredService<IOptions<InstallOptions>>().Value);
        services.AddSingleton<InstallStateStore>();
        services.AddSingleton<MudAdmin.Api.Contracts.Persistence.IInstallStateReader>(sp => sp.GetRequiredService<InstallStateStore>());
        // 运行期配置热加载：配置源 → 数据库连接 → 缓存连接
        services.AddSingleton<IRuntimeConfigurationReloader, RuntimeConfigurationReloader>();

        // 状态/闸门/日志
        services.AddSingleton<InstallAccessGate>();
        services.AddSingleton<InstallJournal>();

        // 规范化与探测（策略注册，探针按 Provider 选择）
        services.AddSingleton<InstallSpecNormalizer>();
        services.AddSingleton<InstallProbeService>();
        services.AddSingleton<IDatabaseProbe, SqliteDatabaseProbe>();
        services.AddSingleton<IDatabaseProbe, MySqlDatabaseProbe>();
        services.AddSingleton<IDatabaseProbe, SqlServerDatabaseProbe>();
        services.AddSingleton<IDatabaseProbe, PostgreSqlDatabaseProbe>();
        services.AddSingleton<IDatabaseProbe, OracleDatabaseProbe>();
        services.AddSingleton<IRedisProbe, RedisProbe>();
        services.AddSingleton<IVectorStoreProbe, PgVectorProbe>();
        services.AddSingleton<IVectorStoreProbe, QdrantProbe>();

        // 执行层
        services.AddSingleton<InstallDatabaseProvisioner>();
        services.AddSingleton<InstallDataSeeder>();
        services.AddSingleton<InstallConfigPublisher>();
        services.AddSingleton<InstallVerifier>();
        services.AddSingleton<InstallRuntimeScope>();
        services.AddSingleton<IInstallStep, ValidateConfigStep>();
        services.AddSingleton<IInstallStep, CreateDatabaseStep>();
        services.AddSingleton<IInstallStep, ValidateVectorStoreStep>();
        services.AddSingleton<IInstallStep, SynchronizeSchemaStep>();
        services.AddSingleton<IInstallStep, SeedBaseDataStep>();
        services.AddSingleton<IInstallStep, SeedAdminStep>();
        services.AddSingleton<IInstallStep, PublishConfigStep>();
        services.AddSingleton<IInstallStep, VerifyInstallStep>();
        services.AddSingleton<InstallStepCatalog>();
        services.AddSingleton<InstallRunner>();

        // 状态校正与门面
        services.AddSingleton<InstallStatusService>();
        services.AddHttpClient();
        services.AddSingleton<InstallService>();
        services.AddSingleton<IInstallService>(sp => sp.GetRequiredService<InstallService>());
        services.AddHostedService<InstallStateInitializer>();
        return services;
    }

    private static bool ProbeWritable(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".install-probe-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// 启动时确保安装状态文件存在，并把一次性安装令牌输出到服务端日志（PRD FR-08）。
/// 已安装部署只记录入口已关闭，不再输出令牌。
/// </summary>
public sealed partial class InstallStateInitializer : IHostedService
{
    private readonly InstallService _installService;
    private readonly InstallStateStore _store;
    private readonly ILogger<InstallStateInitializer> _logger;

    public InstallStateInitializer(InstallService installService, InstallStateStore store,
        ILogger<InstallStateInitializer> logger)
    {
        _installService = installService;
        _store = store;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            // 与 /install/status 共用同一套状态校正：连接配置缺失时自动重开安装入口
            var state = await _installService.EnsureStateAsync(cancellationToken);
            if (state.Status == InstallStatuses.Installed)
            {
                // EnsureStateAsync 只有在当前配置目标与数据库完整性都核验通过后才清除重启提示。
                Log.LogInformation1(_logger);
                return;
            }

            // 进程在安装过程中停止会残留 installing 状态，启动时重置为可重试，已成功步骤仍会跳过
            if (state.Status == InstallStatuses.Installing)
            {
                foreach (var step in state.Steps.Where(s => s.Status == InstallStepStatuses.Running))
                {
                    step.Status = InstallStepStatuses.Failed;
                    step.Message = "安装被中断";
                }

                state.Status = InstallStatuses.Failed;
                state.ErrorStepKey = state.Steps.FirstOrDefault(s => s.Status == InstallStepStatuses.Failed)?.Key;
                state.ErrorCategory = "internal";
                state.ErrorMessage = "上次安装未完成（服务在安装过程中停止）";
                state.ErrorAdvice = "请重新执行安装，已完成的步骤会自动跳过。";
                state.CompletedAt = null;
                await _store.WriteAsync(state, cancellationToken);
                Log.LogWarning2(_logger);
            }

            Log.LogWarning3(_logger, state.Token);
        }
        catch (Exception ex)
        {
            Log.LogError4(_logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "系统已完成安装，安装入口已关闭")]
        public static partial void LogInformation1(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "检测到未完成的安装任务，已重置为可重试状态")]
        public static partial void LogWarning2(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "首次安装向导已就绪。安装令牌：{Token}（服务器本机访问安装页面可免令牌）")]
        public static partial void LogWarning3(ILogger logger, string token);

        [LoggerMessage(Level = LogLevel.Error, Message = "初始化安装状态失败，请检查部署目录写入权限")]
        public static partial void LogError4(ILogger logger, Exception exception);

    }
}
