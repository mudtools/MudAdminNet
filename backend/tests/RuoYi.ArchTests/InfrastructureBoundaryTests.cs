using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RuoYi.ArchTests;

/// <summary>
/// 基础设施拆分后的程序集/包边界门禁（docs/infrastructure-decomposition-plan.md §8.1）：
/// 1) 模块只引用白名单程序集；2) 适配器按矩阵互相隔离（仅 Ai/Platform 允许依赖 Persistence.FreeSql）；
/// 3) 核心程序集与模块不得反向引用适配器；4) 厂商包只出现在唯一宿主；5) 模块源码不得引用组合根命名空间。
/// 程序集级用 GetReferencedAssemblies，包级读取 csproj，两者互补：前者防编译依赖，后者防"加了包没用上"的漂移。
/// </summary>
public sealed class InfrastructureBoundaryTests
{
    private const string Abstractions = "RuoYi.Infrastructure.Abstractions";
    private const string Persistence = "RuoYi.Persistence.FreeSql";
    private const string Caching = "RuoYi.Caching.Redis";
    private const string Documents = "RuoYi.Documents";
    private const string Identity = "RuoYi.Identity";
    private const string Ai = "RuoYi.Ai";
    private const string Platform = "RuoYi.Platform";
    private const string CompositionRoot = "RuoYi.Infrastructure";

    private static readonly string[] Adapters =
        [Persistence, Caching, Documents, Identity, Ai, Platform];

    private static readonly Assembly SharedKernel = typeof(RuoYi.SharedKernel.Domain.R<>).Assembly;
    private static readonly Assembly Contracts = typeof(RuoYi.Api.Contracts.Dtos.LoginVo).Assembly;
    private static readonly Assembly Domain = typeof(RuoYi.Domain.System.SysUser).Assembly;
    private static readonly Assembly Application = typeof(RuoYi.Application.ApplicationExtensions).Assembly;

    /// <summary>§7.1 适配器依赖矩阵：键为程序集名，值为允许直接引用的 RuoYi 程序集</summary>
    private static readonly Dictionary<string, string[]> AdapterReferences = new(StringComparer.Ordinal)
    {
        [Persistence] = [Abstractions, "RuoYi.Domain", "RuoYi.Application", "RuoYi.SharedKernel", "RuoYi.Api.Contracts"],
        [Caching] = ["RuoYi.SharedKernel", "RuoYi.Api.Contracts"],
        [Documents] = ["RuoYi.SharedKernel", "RuoYi.Api.Contracts"],
        [Identity] = ["RuoYi.SharedKernel", "RuoYi.Api.Contracts", "RuoYi.Domain", "RuoYi.Application"],
        [Ai] = ["RuoYi.SharedKernel", "RuoYi.Api.Contracts", "RuoYi.Domain", "RuoYi.Application", Persistence],
        [Platform] = ["RuoYi.SharedKernel", "RuoYi.Api.Contracts", "RuoYi.Domain", "RuoYi.Application", Abstractions, Persistence],
    };

    private static readonly Assembly[] AdapterAssemblies =
    [
        typeof(RuoYi.Persistence.FreeSql.Persistence.FreeSqlConfigurator).Assembly,
        typeof(RuoYi.Caching.Redis.RedisService).Assembly,
        typeof(RuoYi.Documents.Excel.ExcelExporter).Assembly,
        typeof(RuoYi.Identity.TokenService).Assembly,
        typeof(RuoYi.Ai.AiModelRegistry).Assembly,
        typeof(RuoYi.Platform.Serialization.Translation.TranslationService).Assembly,
    ];

    /// <summary>§7.2 第三方包唯一宿主（前缀匹配；空数组表示该家族禁止出现）</summary>
    private static readonly (string Prefix, string[] Owners)[] PackageFamilies =
    [
        ("FreeSql", [Persistence, Abstractions, CompositionRoot, Identity, Ai, Platform]),
        ("StackExchange.Redis", [Caching, CompositionRoot]),
        ("DistributedLock", [Caching]),
        ("NPOI", [Documents]),
        ("BCrypt", [Identity]),
        ("System.IdentityModel.Tokens.Jwt", [Identity]),
        ("IdGen", [Persistence]),
        ("Microsoft.Agents.AI", [Ai]),
        ("Microsoft.Extensions.AI", [Ai, "RuoYi.Api"]),
        ("OpenAI", [Ai]),
        ("ModelContextProtocol", [Ai, "RuoYi.Api"]),
        ("Quartz", [Platform, Abstractions, "RuoYi.JobWorker"]),
        ("Microsoft.Data.Sqlite", [Platform, CompositionRoot]),
        ("RabbitMQ.Client", [Platform]),
        ("MQTTnet", [Platform]),
        ("IP2Region.Net", [Platform]),
        ("AWSSDK.S3", [Platform]),
        ("BouncyCastle", [Platform]),
        ("Microsoft.Extensions.Http", [Identity, Platform, Ai]),
        ("Microsoft.Extensions.Diagnostics.HealthChecks", [Persistence, Caching, Platform]),
        ("OpenTelemetry", [CompositionRoot, "RuoYi.Api", "RuoYi.JobWorker", "RuoYi.Gateway"]),
        ("Serilog", [CompositionRoot, "RuoYi.Api", "RuoYi.JobWorker", "RuoYi.Gateway"]),
        ("Elastic.Clients.Elasticsearch", []),
        ("Microsoft.IO.RecyclableMemoryStream", []),
        ("DotNetCore.CAP", []),
    ];

    /// <summary>§8.1-1：模块程序集只允许引用白名单（出现适配器或组合根即失败）</summary>
    [Fact]
    public void 模块只能引用批准的程序集()
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "RuoYi.SharedKernel", "RuoYi.Api.Contracts", Abstractions,
        };
        var offenders = new List<string>();

        foreach (var csproj in ModuleProjectFiles())
        {
            foreach (var reference in ProjectReferences(csproj))
            {
                var name = Path.GetFileNameWithoutExtension(reference);
                if (name.StartsWith("RuoYi.", StringComparison.Ordinal) && !allowed.Contains(name))
                {
                    offenders.Add($"{Path.GetFileName(csproj)} → {name}");
                }
            }
        }

        Assert.NotEmpty(ModuleProjectFiles());
        Assert.True(offenders.Count == 0, "模块只能引用批准的程序集：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>§8.1-2：适配器依赖矩阵（RuoYi 程序集层 + Web 宿主边界）</summary>
    [Fact]
    public void 适配器依赖矩阵()
    {
        string[] forbiddenAspNetCore = ["Microsoft.AspNetCore.Mvc", "Microsoft.AspNetCore.Builder"];
        var offenders = new List<string>();
        foreach (var (name, allowed) in AdapterReferences)
        {
            var assembly = AdapterAssemblies.Single(a => a.GetName().Name == name);
            foreach (var referenced in RuoYiReferences(assembly))
            {
                if (!allowed.Contains(referenced, StringComparer.Ordinal))
                {
                    offenders.Add($"{name} → {referenced}");
                }
            }

            foreach (var referenced in assembly.GetReferencedAssemblies().Select(r => r.Name!))
            {
                if (forbiddenAspNetCore.Any(prefix => referenced.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    offenders.Add($"{name} → {referenced}（适配器不得依赖 Web 宿主类型）");
                }
            }
        }

        Assert.True(offenders.Count == 0, "适配器依赖矩阵校验失败：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>§8.1-3：核心程序集与模块不得反向引用适配器</summary>
    [Fact]
    public void 核心程序集与模块不得引用适配器()
    {
        var assemblies = new[] { SharedKernel, Contracts, Domain, Application }.Concat(ModuleAssemblies()).ToList();
        var offenders = assemblies
            .SelectMany(assembly => RuoYiReferences(assembly)
                .Where(referenced => Adapters.Contains(referenced, StringComparer.Ordinal))
                .Select(referenced => $"{assembly.GetName().Name} → {referenced}"))
            .ToList();

        Assert.True(offenders.Count == 0, "核心程序集与模块不得引用适配器：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>§8.1-4：厂商包族只能出现在唯一宿主；死包不得出现</summary>
    [Fact]
    public void 厂商包只能出现在唯一宿主()
    {
        var offenders = new List<string>();
        foreach (var csproj in ProductionProjectFiles())
        {
            var project = Path.GetFileNameWithoutExtension(csproj);
            foreach (var package in PackageReferences(csproj))
            {
                var family = PackageFamilies.FirstOrDefault(f =>
                    package.StartsWith(f.Prefix, StringComparison.Ordinal));
                if (family.Prefix is null)
                {
                    continue;
                }

                if (family.Owners.Length == 0)
                {
                    offenders.Add($"{project} → {package}（死包）");
                }
                else if (!family.Owners.Contains(project, StringComparer.Ordinal))
                {
                    offenders.Add($"{project} → {package}（应只在 {string.Join("/", family.Owners)}）");
                }
            }
        }

        Assert.True(offenders.Count == 0, "厂商包唯一宿主校验失败：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>§8.1-5：模块源码不得引用组合根命名空间（只允许 Infrastructure.Abstractions）</summary>
    [Fact]
    public void 模块源码不得引用组合根命名空间()
    {
        var pattern = new Regex(@"RuoYi\.Infrastructure\b(?!\.Abstractions\b)", RegexOptions.Compiled);
        var offenders = new List<string>();
        foreach (var file in ModuleSourceFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match match in pattern.Matches(text))
            {
                offenders.Add($"{file.Replace(RepositoryRoot(), string.Empty).TrimStart('\\', '/')} → {match.Value}");
            }
        }

        Assert.True(offenders.Count == 0, "模块源码只允许引用 RuoYi.Infrastructure.Abstractions：\n  "
                                          + string.Join("\n  ", offenders.Distinct()));
    }

    private static IEnumerable<string> RuoYiReferences(Assembly assembly)
        => assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name.StartsWith("RuoYi.", StringComparison.Ordinal))
            .Where(name => name != assembly.GetName().Name);

    private static IEnumerable<Assembly> ModuleAssemblies()
    {
        foreach (var csproj in ModuleProjectFiles())
        {
            var name = Path.GetFileNameWithoutExtension(csproj);
            var bin = Path.Combine(Path.GetDirectoryName(csproj)!, "bin");
            if (!Directory.Exists(bin))
            {
                continue;
            }

            var dll = Directory.GetFiles(bin, name + ".dll", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}ref{Path.DirectorySeparatorChar}"))
                .OrderByDescending(path => path.Contains("Release"))
                .FirstOrDefault();
            if (dll is not null)
            {
                yield return Assembly.LoadFrom(dll);
            }
        }
    }

    private static IEnumerable<string> ModuleProjectFiles()
        => Directory.GetDirectories(Path.Combine(RepositoryRoot(), "backend", "modules"), "RuoYi.Modules.*")
            .SelectMany(dir => Directory.GetFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly));

    private static IEnumerable<string> ModuleSourceFiles()
        => Directory.GetDirectories(Path.Combine(RepositoryRoot(), "backend", "modules"), "RuoYi.Modules.*")
            .SelectMany(dir => Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                           && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static IEnumerable<string> ProductionProjectFiles()
    {
        var backend = Path.Combine(RepositoryRoot(), "backend");
        return new[] { "src", "modules", "workers", "gateways", "hosts" }
            .SelectMany(dir => Directory.GetFiles(Path.Combine(backend, dir), "*.csproj", SearchOption.AllDirectories));
    }

    private static IEnumerable<string> ProjectReferences(string csproj)
        => XDocument.Load(csproj).Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => value is not null)
            .Select(value => value!);

    private static IEnumerable<string> PackageReferences(string csproj)
        => XDocument.Load(csproj).Descendants("PackageReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => value is not null)
            .Select(value => value!);

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "RuoYi.Net.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/RuoYi.Net.slnx）");
    }
}
