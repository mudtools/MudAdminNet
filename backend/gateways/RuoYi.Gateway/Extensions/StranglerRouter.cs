using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace RuoYi.Gateway;

/// <summary>
/// 配置驱动的分流路由实现：
/// 主配置 + 可选外部覆盖文件（reloadOnChange），文件变更时重建快照并触发 YARP 重载。
/// </summary>
public sealed class StranglerRouter : IStranglerRouter, IDisposable
{
    private readonly IConfigurationRoot _root;
    private readonly IDisposable _reloadRegistration;
    private StranglerSnapshot _current;

    public StranglerRouter(IConfiguration configuration)
        : this(configuration, AppContext.BaseDirectory)
    {
    }

    /// <summary>允许指定覆盖文件的基准目录（默认进程输出目录；测试可注入临时目录）</summary>
    public StranglerRouter(IConfiguration configuration, string basePath)
    {
        var overrideFile = configuration.GetValue<string>("Strangler:OverrideFile");
        var builder = new ConfigurationBuilder()
            .SetBasePath(basePath)
            .AddConfiguration(configuration);
        if (!string.IsNullOrWhiteSpace(overrideFile))
        {
            // 相对路径按基准目录解析，确保 FileSystemWatcher 监听到变更
            var fullPath = Path.IsPathRooted(overrideFile)
                ? overrideFile
                : Path.Combine(basePath, overrideFile);
            if (File.Exists(fullPath))
            {
                builder.AddJsonFile(fullPath, optional: true, reloadOnChange: true);
            }
        }
        _root = builder.Build();
        _current = Build(_root);
        _reloadRegistration = ChangeToken.OnChange(_root.GetReloadToken, () => _current = Build(_root));
    }

    public StranglerSnapshot Current => _current;

    public IChangeToken GetReloadToken() => _root.GetReloadToken();

    private static StranglerSnapshot Build(IConfiguration configuration)
    {
        var section = configuration.GetSection("Strangler");
        var options = section.Get<StranglerOptions>() ?? new StranglerOptions();

        var modules = new Dictionary<string, TargetStack>(StringComparer.OrdinalIgnoreCase);
        foreach (var (prefix, stack) in options.Modules)
        {
            modules[StranglerSnapshot.Normalize(prefix)] = stack;
        }

        return new StranglerSnapshot(
            options.KillSwitch,
            options.DotNetEnabled,
            options.JavaCluster,
            options.DotNetCluster,
            options.OverrideFile,
            modules,
            section.GetReloadToken());
    }

    public void Dispose()
    {
        _reloadRegistration.Dispose();
        if (_root is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
