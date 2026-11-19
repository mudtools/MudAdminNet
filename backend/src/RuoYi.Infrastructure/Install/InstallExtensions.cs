using System.Reflection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using RuoYi.Application.Install;

namespace RuoYi.Infrastructure.Install;

/// <summary>安装向导装配入口（仅 Api 宿主调用，避免 JobWorker 等进程误创建安装状态）。</summary>
public static class InstallExtensions
{
    /// <summary>
    /// 注册安装向导服务。状态文件默认落在部署目录；目录只读时降级到系统临时目录，
    /// 同时由 <see cref="InstallService.IsConfigWritable"/> 判定为托管模式。
    /// </summary>
    public static IServiceCollection AddRuoYiInstall(this IServiceCollection services, IConfiguration configuration,
        string contentRoot, Assembly[]? moduleAssemblies = null)
    {
        var writable = ProbeWritable(contentRoot);
        var stateRoot = writable ? contentRoot : Path.Combine(Path.GetTempPath(), "ruoyi-net-install");

        services.Configure<InstallOptions>(options =>
        {
            configuration.GetSection("Install").Bind(options);
            options.ContentRoot = contentRoot;

            if (string.IsNullOrWhiteSpace(options.StateFile))
            {
                options.StateFile = Path.Combine(stateRoot, "install-state.json");
            }
            if (string.IsNullOrWhiteSpace(options.ConfigFile))
            {
                options.ConfigFile = Path.Combine(contentRoot, "appsettings.Install.json");
            }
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

        services.AddSingleton<InstallStateStore>();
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
public sealed class InstallStateInitializer : IHostedService
{
    private readonly InstallStateStore _store;
    private readonly ILogger<InstallStateInitializer> _logger;

    public InstallStateInitializer(InstallStateStore store, ILogger<InstallStateInitializer> logger)
    {
        _store = store;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var state = await _store.EnsureAsync(cancellationToken);
            if (state.Status == InstallStatuses.Installed)
            {
                _logger.LogInformation("系统已完成安装，安装入口已关闭");
                return;
            }

            _logger.LogWarning("首次安装向导已就绪。安装令牌：{Token}（服务器本机访问安装页面可免令牌）", state.Token);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "初始化安装状态失败，请检查部署目录写入权限");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
