using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;

using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Infrastructure.Configuration;

/// <summary>
/// 配置文件加载的单一入口（Api / JobWorker / AiWorker / Worker 四宿主共用，杜绝宿主分叉）：
/// <list type="bullet">
/// <item><c>appsettings.Shared.json</c>：跨宿主公共节（Outbox/Encryption/Display/Observability/Mqtt/Scheduling:Broadcast/Oss/Retention/Outbound/SchedulingSlices），
/// 插入到配置源最底部，宿主自身的 <c>appsettings.json</c> 仍可覆盖；缺失即启动失败（不允许静默退化）；</item>
/// <item><c>appsettings.Shared.{Env}.json</c>：可选的跨宿主环境覆盖（开发密钥 / 本地目录），只在文件存在时插入，
/// 位于共享基线之上、宿主基线之下，发布产物不携带；</item>
/// <item><c>appsettings.Install.json</c>：安装向导写入的连接串，追加在宿主配置之后、环境变量之前，
/// 保证容器/编排托管的配置始终优先。</item>
/// </list>
/// 公共文件定位优先 <see cref="AppContext.BaseDirectory"/>（dotnet run 与发布产物一致），
/// 其次内容根（容器挂载场景）与当前目录，最大回溯 6 层以兼容从仓库根启动的调试方式。
/// 安装期文件不同：**写入方与读取方必须是同一路径**，固定取内容根下的绝对路径
/// （见 <see cref="ResolveInstallConfigPath"/>），否则会出现"写 A 文件、监听 B 文件"的静默失效。
/// </summary>
public static class ConfigFileExtensions
{
    /// <summary>跨宿主公共配置文件名</summary>
    public const string SharedFileName = "appsettings.Shared.json";

    /// <summary>跨宿主公共配置文件名主干（环境覆盖文件 = 主干.{Env}.json）</summary>
    public const string SharedFileBaseName = "appsettings.Shared";

    /// <summary>开发态共享覆盖的环境名（<c>Local</c> 与它等价，见 <see cref="HostEnvironmentNames"/></summary>
    public const string DevelopmentEnvironmentName = "Development";

    /// <summary>安装向导生成的配置文件名</summary>
    public const string InstallFileName = "appsettings.Install.json";

    /// <summary>安装配置文件路径覆盖键（部署可用它把安装文件放到挂载卷上）</summary>
    public const string InstallConfigFileKey = "Install:ConfigFile";

    /// <summary>
    /// 读取安装配置文件路径覆盖（唯一读取点）：宿主 Program.cs 在装配 DI 之前需要它，
    /// 因此保留一次裸读，但只允许出现在本类（<c>ConfigConsumptionArchitectureTests</c> 白名单）。
    /// </summary>
    public static string? GetInstallConfigFileOverride(this IConfiguration configuration)
        => configuration.GetValue<string>(InstallConfigFileKey);

    /// <summary>插入公共配置（最低优先级，宿主配置可覆盖）；文件缺失时抛异常</summary>
    /// <param name="configuration">配置管理器</param>
    /// <param name="contentRoot">内容根（定位公共文件）</param>
    /// <param name="environmentName">
    /// 环境名：提供时在共享基线之后插入可选的 <c>appsettings.Shared.{Env}.json</c>
    /// （跨宿主共享的开发/测试覆盖，发布产物不携带）。加载顺序固定为
    /// 共享基线 &lt; 共享环境覆盖 &lt; 宿主基线 &lt; 宿主环境覆盖 &lt; 安装文件 &lt; 环境变量。
    /// 开发态别名（<c>Local</c> 与 <c>Development</c> 等价）共用同一份开发覆盖：
    /// 优先 <c>appsettings.Shared.{Env}.json</c>，缺失时回退 <c>appsettings.Shared.Development.json</c>。
    /// </param>
    public static void AddMudAdminSharedConfiguration(this ConfigurationManager configuration,
        string? contentRoot = null, string? environmentName = null)
    {
        var path = ResolveRequired(SharedFileName, contentRoot);
        configuration.Sources.Insert(0, CreateSource(path, optional: false));

        if (string.IsNullOrWhiteSpace(environmentName))
        {
            return;
        }

        // 共享环境覆盖：只在文件存在时插入；缺键不报错（开发/测试专用，生产由环境变量注入）
        var environmentPath = ResolveOptional($"{SharedFileBaseName}.{environmentName}.json", contentRoot);

        // 开发态别名回退：HostEnvironmentNames.IsDevelopmentLike 把 Local 视同 Development
        // （AppHost 的 --LocalDependencies 与人工 `--environment Local` 都走这条），
        // 但开发覆盖只有 appsettings.Shared.Development.json 一份。不回退会让 Local 拿不到
        // Encryption:Password，被 ConfigConsistencyValidator 以"加密已启用但口令为空"拒绝启动。
        if (environmentPath is null
            && HostEnvironmentNames.IsDevelopmentLike(environmentName)
            && !string.Equals(environmentName, DevelopmentEnvironmentName, StringComparison.OrdinalIgnoreCase))
        {
            environmentPath = ResolveOptional(
                $"{SharedFileBaseName}.{DevelopmentEnvironmentName}.json", contentRoot);
        }

        if (environmentPath is not null)
        {
            configuration.Sources.Insert(1, CreateSource(environmentPath, optional: true));
        }
    }

    private static JsonConfigurationSource CreateSource(string path, bool optional)
    {
        var source = new JsonConfigurationSource
        {
            FileProvider = new PhysicalFileProvider(Path.GetDirectoryName(path)!),
            Path = Path.GetFileName(path),
            Optional = optional,
            ReloadOnChange = false
        };
        source.ResolveFileProvider();
        return source;
    }

    /// <summary>
    /// 追加安装期配置，并把环境变量源重新追加到末尾，
    /// 保证"向导写入的文件 &lt; 容器环境变量"的优先级不因追加顺序而反转。
    /// </summary>
    /// <remarks>
    /// 无论文件当前是否存在都注册该源：安装向导在运行中创建该文件，随后显式 <see cref="TryReload"/>
    /// 即可读到新值（<c>optional: true</c> 只影响首次加载）。注册时必须开启 <c>reloadOnChange</c>，
    /// 否则运行期重载不会重新读盘。
    /// </remarks>
    /// <param name="configFile">可选的自定义安装配置文件路径；相对路径按内容根解析。</param>
    public static void AddMudAdminInstallConfiguration(this ConfigurationManager configuration, string? contentRoot = null,
        string? configFile = null)
    {
        configuration.AddJsonFile(ResolveInstallConfigPath(contentRoot, configFile), optional: true, reloadOnChange: true);
        configuration.AddEnvironmentVariables();
    }

    /// <summary>
    /// 安装期配置文件的唯一路径：未指定时取内容根下的约定文件名，指定时按内容根解析相对路径。
    /// 配置源注册与安装向导写入必须共用它，避免出现"写 A 文件、监听 B 文件"的静默失效。
    /// </summary>
    public static string ResolveInstallConfigPath(string? contentRoot, string? configFile = null)
    {
        var root = string.IsNullOrWhiteSpace(contentRoot) ? AppContext.BaseDirectory : contentRoot;
        if (string.IsNullOrWhiteSpace(configFile))
        {
            return Path.Combine(Path.GetFullPath(root), InstallFileName);
        }

        return Path.GetFullPath(configFile, Path.GetFullPath(root));
    }

    /// <summary>
    /// 显式重载全部配置源（安装向导写入配置文件后调用）。
    /// 不走 <c>reloadOnChange</c> 的文件监听：安装瞬间的写入不保证触发监听，且监听在文件"事后创建"时
    /// 不必然生效；显式重载是热生效的唯一可靠路径。失败只回报错误，由调用方决定降级方式。
    /// </summary>
    public static bool TryReload(this IConfiguration configuration, out Exception? error)
    {
        error = null;
        if (configuration is not IConfigurationRoot root)
        {
            error = new InvalidOperationException("当前配置实现不支持重载");
            return false;
        }

        try
        {
            root.Reload();
            return true;
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
    }

    /// <summary>解析文件路径（找不到返回 null）：AppContext.BaseDirectory → 内容根 → 向上回溯至多 3 层</summary>
    public static string? ResolveOptional(string fileName, string? contentRoot = null)
    {
        foreach (var directory in CandidateDirectories(contentRoot))
        {
            var candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>解析必然存在的文件路径；缺失时抛出带定位提示的异常（由宿主启动期直接暴露）</summary>
    public static string ResolveRequired(string fileName, string? contentRoot = null)
        => ResolveOptional(fileName, contentRoot)
           ?? throw new FileNotFoundException(
               $"缺少必需配置文件 {fileName}：发布产物需包含该文件（随宿主输出目录发布），当前查找位置：" +
               string.Join("；", CandidateDirectories(contentRoot)));

    private static IEnumerable<string> CandidateDirectories(string? contentRoot)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in new[] { AppContext.BaseDirectory, contentRoot, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            var directory = new DirectoryInfo(Path.GetFullPath(start));
            // 回溯 6 层：覆盖 "tests/X.Tests/bin/Debug/net10.0 → backend 根" 这类测试宿主目录深度
            for (var depth = 0; depth < 6 && directory is not null; depth++)
            {
                if (seen.Add(directory.FullName))
                {
                    yield return directory.FullName;
                }

                directory = directory.Parent;
            }
        }
    }
}
