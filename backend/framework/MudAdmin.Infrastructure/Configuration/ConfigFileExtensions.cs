using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.FileProviders;

namespace MudAdmin.Infrastructure.Configuration;

/// <summary>
/// 配置文件加载的单一入口（Api 与 JobWorker 共用，杜绝双宿主分叉）：
/// <list type="bullet">
/// <item><c>appsettings.Shared.json</c>：跨宿主公共节（Outbox/Encryption/Display/Observability/Mqtt/Scheduling:Broadcast），插入到配置源最底部，
/// 宿主自身的 <c>appsettings.json</c> 仍可覆盖；缺失即启动失败（不允许静默退化）；</item>
/// <item><c>appsettings.Install.json</c>：安装向导写入的连接串，追加在宿主配置之后、环境变量之前，
/// 保证容器/编排托管的配置始终优先。</item>
/// </list>
/// 文件定位优先 <see cref="AppContext.BaseDirectory"/>（dotnet run 与发布产物一致），
/// 其次内容根（容器挂载场景）与当前目录，最大回溯 6 层以兼容从仓库根启动的调试方式。
/// </summary>
public static class ConfigFileExtensions
{
    /// <summary>跨宿主公共配置文件名</summary>
    public const string SharedFileName = "appsettings.Shared.json";

    /// <summary>安装向导生成的配置文件名</summary>
    public const string InstallFileName = "appsettings.Install.json";

    /// <summary>插入公共配置（最低优先级，宿主配置可覆盖）；文件缺失时抛异常</summary>
    public static void AddMudAdminSharedConfiguration(this ConfigurationManager configuration, string? contentRoot = null)
    {
        var path = ResolveRequired(SharedFileName, contentRoot);
        var source = new JsonConfigurationSource
        {
            FileProvider = new PhysicalFileProvider(Path.GetDirectoryName(path)!),
            Path = Path.GetFileName(path),
            Optional = false,
            ReloadOnChange = false
        };
        source.ResolveFileProvider();
        configuration.Sources.Insert(0, source);
    }

    /// <summary>
    /// 追加安装期配置（存在才加载），并把环境变量源重新追加到末尾，
    /// 保证"向导写入的文件 &lt; 容器环境变量"的优先级不因追加顺序而反转。
    /// </summary>
    public static void AddMudAdminInstallConfiguration(this ConfigurationManager configuration, string? contentRoot = null)
    {
        // 文件不存在（尚未安装）时跳过加载：AddJsonFile 要求非空路径，直接传 null 会在启动期抛异常
        var path = ResolveOptional(InstallFileName, contentRoot);
        if (path is not null)
        {
            configuration.AddJsonFile(path, optional: true, reloadOnChange: false);
        }

        configuration.AddEnvironmentVariables();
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
