using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MudAdmin.ArchTests;

/// <summary>
/// 基础设施拆分后的程序集/包边界门禁（docs/需求说明-01-系统基础设施.md）：
/// 1) 模块只引用白名单程序集；2) 适配器按矩阵互相隔离（仅 Platform 允许依赖 Persistence.FreeSql）；
/// 3) 核心程序集与模块不得反向引用适配器；4) 厂商包只出现在唯一宿主且模块引用的包必须全部登记；5) 模块源码不得引用组合根命名空间。
/// 程序集级用 GetReferencedAssemblies，包级读取 csproj，两者互补：前者防编译依赖，后者防"加了包没用上"的漂移。
/// </summary>
public sealed class InfrastructureBoundaryTests
{
    private const string Abstractions = "MudAdmin.Infrastructure.Abstractions";
    private const string Persistence = "MudAdmin.Persistence.FreeSql";
    private const string Caching = "MudAdmin.Caching.Redis";
    private const string Documents = "MudAdmin.Documents";
    private const string Identity = "MudAdmin.Identity";
    private const string Ai = "MudAdmin.Ai";
    private const string Platform = "MudAdmin.Platform";
    private const string Seeding = "MudAdmin.Seeding";
    private const string Install = "MudAdmin.Install";

    private static readonly string[] Adapters =
        [Persistence, Caching, Documents, Identity, Ai, Platform];

    private static readonly Assembly SharedKernel = typeof(MudAdmin.SharedKernel.Domain.R<>).Assembly;
    private static readonly Assembly Contracts = typeof(MudAdmin.Api.Contracts.Dtos.Auth.LoginVo).Assembly;
    private static readonly Assembly Domain = typeof(MudAdmin.Domain.System.SysUser).Assembly;
    private static readonly Assembly Application = typeof(MudAdmin.Application.ApplicationExtensions).Assembly;

    /// <summary> 适配器依赖矩阵：键为程序集名，值为允许直接引用的 MudAdmin 程序集</summary>
    private static readonly Dictionary<string, string[]> AdapterReferences = new(StringComparer.Ordinal)
    {
        [Persistence] = [Abstractions, "MudAdmin.Domain", "MudAdmin.Application", "MudAdmin.SharedKernel", "MudAdmin.Api.Contracts"],
        [Caching] = ["MudAdmin.SharedKernel", "MudAdmin.Api.Contracts"],
        [Documents] = ["MudAdmin.SharedKernel", "MudAdmin.Api.Contracts"],
        // Identity 经 Application.ISysConfigRepository 读取锁定参数，Domain 引用属真实依赖
        [Identity] = ["MudAdmin.SharedKernel", "MudAdmin.Api.Contracts", "MudAdmin.Domain", "MudAdmin.Application"],
        // Ai 经 Abstractions 共用 token 计数口径（ADR-1：用量估算与知识分块必须同一实现）
        [Ai] = ["MudAdmin.SharedKernel", "MudAdmin.Api.Contracts", "MudAdmin.Domain", "MudAdmin.Application", Abstractions],
        [Platform] = ["MudAdmin.SharedKernel", "MudAdmin.Api.Contracts", "MudAdmin.Domain", "MudAdmin.Application", Abstractions],
    };

    private static readonly string[] ProductionDirectories = ["framework", "modules", "hosts"];

    private static readonly Assembly[] AdapterAssemblies =
    [
        typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator).Assembly,
        typeof(MudAdmin.Caching.Redis.RedisService).Assembly,
        typeof(MudAdmin.Documents.Excel.ExcelExporter).Assembly,
        typeof(MudAdmin.Identity.TokenService).Assembly,
        typeof(MudAdmin.Ai.AiModelRegistry).Assembly,
        typeof(MudAdmin.Platform.Serialization.Translation.TranslationService).Assembly,
    ];

    /// <summary> 第三方包唯一宿主（前缀匹配；空数组表示该家族禁止出现）</summary>
    private static readonly (string Prefix, string[] Owners)[] PackageFamilies =
    [
        // FreeSql：Persistence 主体；Abstractions 仅数据权限扩展；组合根与 Hosting 用于加密 AOP；
        // Platform.Scheduling 用于 Quartz AdoJobStore 建表自愈。系统表读写一律走 Persistence 端口
        ("FreeSql", [Persistence, Abstractions, Seeding, Install, "MudAdmin.Hosting", "MudAdmin.Platform.Scheduling"]),
        ("StackExchange.Redis", [Caching]),
        ("DistributedLock", [Caching]),
        ("NPOI", [Documents]),
        ("PDFsharp", [Documents]),
        ("BCrypt", [Identity]),
        ("System.IdentityModel.Tokens.Jwt", [Identity]),
        ("IdGen", [Persistence]),
        ("Microsoft.Agents.AI", [Ai]),
        ("Microsoft.Extensions.AI", [Ai, "MudAdmin.Api"]),
        ("OpenAI", [Ai]),
        ("ModelContextProtocol", [Ai, "MudAdmin.Api"]),
        // Quartz / AdoJobStore 方言驱动 / MQ 广播已下沉 Platform.Scheduling
        ("Quartz", ["MudAdmin.Platform.Scheduling", Abstractions, "MudAdmin.JobWorker", "MudAdmin.AiWorker", "MudAdmin.Worker"]),
        ("Microsoft.Data.Sqlite", ["MudAdmin.Platform.Scheduling"]),
        ("RabbitMQ.Client", ["MudAdmin.Platform.Scheduling"]),
        ("MQTTnet", [Platform]),
        ("IP2Region.Net", [Platform]),
        ("AlibabaCloud.OpenApiUtil", [Platform]),
        ("AWSSDK.S3", ["MudAdmin.Platform.Storage"]),
        // 字段加密（BCrypt 除外）随加密能力下沉 Hosting
        ("BouncyCastle", ["MudAdmin.Hosting"]),
        ("Microsoft.Extensions.Http", [Identity, Platform, Ai, "MudAdmin.Modules.Workflow.Core", "MudAdmin.Modules.AiKnowledge.Core", "MudAdmin.Modules.OrgSync.Core", Install]),
        // Platform 保留 MqttHealthCheck；RabbitMqHealthCheck 随调度下沉到 Platform.Scheduling
        ("Microsoft.Extensions.Diagnostics.HealthChecks", [Persistence, Caching, Platform, "MudAdmin.Platform.Scheduling", "MudAdmin.Modules.AiKnowledge.Core"]),
        ("OpenTelemetry", ["MudAdmin.Api", "MudAdmin.JobWorker", "MudAdmin.AiWorker", "MudAdmin.Hosting"]),
        ("Serilog", ["MudAdmin.Api", "MudAdmin.JobWorker", "MudAdmin.AiWorker", "MudAdmin.Hosting", "MudAdmin.Worker"]),
        ("Elastic.Clients.Elasticsearch", []),
        ("Microsoft.IO.RecyclableMemoryStream", []),
        ("DotNetCore.CAP", []),
        // token 计数唯一实现（模块与 AI 适配器共用），只允许落在抽象程序集
        ("Microsoft.ML.Tokenizers", [Abstractions]),
        // PgVector 直连驱动属知识库向量切片（端口在 Api.Contracts，实现依赖模块实体与 AiVectorCodec）
        ("Npgsql", ["MudAdmin.Modules.AiKnowledge.Core"]),
    ];

    /// <summary>：模块程序集只允许引用白名单（出现适配器或组合根即失败）</summary>
    [Fact]
    public void 模块只能引用批准的程序集()
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "MudAdmin.SharedKernel", "MudAdmin.Api.Contracts", Abstractions,
        };
        var offenders = new List<string>();

        foreach (var csproj in ModuleProjectFiles())
        {
            var family = ModuleFamily(Path.GetFileNameWithoutExtension(csproj));
            foreach (var reference in ProjectReferences(csproj))
            {
                var name = Path.GetFileNameWithoutExtension(reference);
                if (!name.StartsWith("MudAdmin.", StringComparison.Ordinal))
                {
                    continue;
                }

                // 三拆后同模块 Core/Api/Jobs 互引合法；其余仍只允许三个基础程序集
                if (allowed.Contains(name) || ModuleFamily(name).Equals(family, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                offenders.Add($"{Path.GetFileName(csproj)} → {name}");
            }
        }

        Assert.NotEmpty(ModuleProjectFiles());
        Assert.True(offenders.Count == 0, "模块只能引用批准的程序集：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>：适配器依赖矩阵（MudAdmin 程序集层 + Web 宿主边界）</summary>
    [Fact]
    public void 适配器依赖矩阵()
    {
        string[] forbiddenAspNetCore = ["Microsoft.AspNetCore.Mvc", "Microsoft.AspNetCore.Builder"];
        var offenders = new List<string>();
        foreach (var (name, allowed) in AdapterReferences)
        {
            var assembly = AdapterAssemblies.Single(a => a.GetName().Name == name);
            foreach (var referenced in MudAdminReferences(assembly))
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

    /// <summary>b：适配器 csproj 的项目引用不得超出矩阵（防止矩阵宽于真实依赖，导致回退不可见）</summary>
    [Fact]
    public void 适配器项目引用不得超出矩阵()
    {
        var backend = Path.Combine(RepositoryRoot(), "backend");
        var offenders = new List<string>();
        foreach (var (name, allowed) in AdapterReferences)
        {
            var csproj = Path.Combine(backend, "framework", name, name + ".csproj");
            Assert.True(File.Exists(csproj), $"未找到适配器项目：{csproj}");
            foreach (var reference in ProjectReferences(csproj))
            {
                var referenced = Path.GetFileNameWithoutExtension(reference);
                if (referenced.StartsWith("MudAdmin.", StringComparison.Ordinal)
                    && !allowed.Contains(referenced, StringComparer.Ordinal))
                {
                    offenders.Add($"{name} → {referenced}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "适配器项目引用超出依赖矩阵：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>：Infrastructure.Abstractions 仅 DataPermissionExtensions 允许引用 ORM 类型</summary>
    [Fact]
    public void 抽象层只允许数据权限扩展引用ORM()
    {
        var root = Path.Combine(RepositoryRoot(), "backend", "framework", Abstractions);
        var pattern = new Regex(@"\bIFreeSql\b|\bISelect<|\busing FreeSql\b", RegexOptions.Compiled);
        var offenders = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Where(path => Path.GetFileName(path) != "DataPermissionExtensions.cs")
            .Where(path => pattern.IsMatch(File.ReadAllText(path)))
            .Select(path => path.Replace(RepositoryRoot(), string.Empty).TrimStart('\\', '/'))
            .ToList();

        Assert.True(offenders.Count == 0, "Infrastructure.Abstractions 仅 DataPermissionExtensions 可引用 ORM：\n  "
                                          + string.Join("\n  ", offenders));
    }

    /// <summary>：宿主程序集不得直接持有 IFreeSql（ORM 只在适配器/种子/安装件内部使用）</summary>
    [Fact]
    public void 宿主不得直接使用IFreeSql()
    {
        var root = Path.Combine(RepositoryRoot(), "backend", "hosts");
        var pattern = new Regex(@"\bIFreeSql\b|\bfsql\.", RegexOptions.Compiled);
        var offenders = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Where(path => pattern.IsMatch(StripLineComments(File.ReadAllText(path))))
            .Select(path => path.Replace(RepositoryRoot(), string.Empty).TrimStart('\\', '/'))
            .ToList();

        Assert.True(offenders.Count == 0, "宿主不得直接使用 IFreeSql（查询/写入走 Command/Query）：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>：核心程序集与模块不得反向引用适配器</summary>
    [Fact]
    public void 核心程序集与模块不得引用适配器()
    {
        var assemblies = new[] { SharedKernel, Contracts, Domain, Application }.Concat(ModuleAssemblies()).ToList();
        var offenders = assemblies
            .SelectMany(assembly => MudAdminReferences(assembly)
                .Where(referenced => Adapters.Contains(referenced, StringComparer.Ordinal))
                .Select(referenced => $"{assembly.GetName().Name} → {referenced}"))
            .ToList();

        Assert.True(offenders.Count == 0, "核心程序集与模块不得引用适配器：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>：厂商包族只能出现在唯一宿主；死包不得出现</summary>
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

    /// <summary>：模块工程引用的每个包都必须登记于 PackageFamilies，未知前缀不得静默放过</summary>
    [Fact]
    public void 模块引用的包必须全部登记()
    {
        var offenders = new List<string>();
        foreach (var csproj in ModuleProjectFiles())
        {
            var project = Path.GetFileNameWithoutExtension(csproj);
            foreach (var package in PackageReferences(csproj))
            {
                if (!IsKnownPackageFamily(package))
                {
                    offenders.Add($"{project} → {package}");
                }
            }
        }

        Assert.NotEmpty(ModuleProjectFiles());
        Assert.True(offenders.Count == 0, "模块引用的包必须登记到 PackageFamilies（新增包需先声明宿主）：\n  "
                                          + string.Join("\n  ", offenders));
        // 金丝雀：证明判据自身能命中未登记包，避免规则退化为空跑
        Assert.False(IsKnownPackageFamily("MudAdmin.NotRegistered.Package"));
    }

    private static bool IsKnownPackageFamily(string package)
        => PackageFamilies.Any(family => package.StartsWith(family.Prefix, StringComparison.Ordinal));

    /// <summary>：模块源码不得引用组合根命名空间（只允许 Infrastructure.Abstractions；Hosting 与 Seeding/Install 同属组合根）</summary>
    [Fact]
    public void 模块源码不得引用组合根命名空间()
    {
        var pattern = new Regex(@"MudAdmin\.(?:Infrastructure|Install|Seeding|Hosting)\b(?!\.Abstractions\b)", RegexOptions.Compiled);
        var offenders = new List<string>();
        foreach (var file in ModuleSourceFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match match in pattern.Matches(text))
            {
                offenders.Add($"{file.Replace(RepositoryRoot(), string.Empty).TrimStart('\\', '/')} → {match.Value}");
            }
        }

        Assert.True(offenders.Count == 0, "模块源码只允许引用 MudAdmin.Infrastructure.Abstractions：\n  "
                                          + string.Join("\n  ", offenders.Distinct()));
    }

    private static string StripLineComments(string text)
        => Regex.Replace(text, @"//.*$", string.Empty, RegexOptions.Multiline);

    private static bool IsBuildOutput(string path)
        => path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
           || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}");

    private static IEnumerable<string> MudAdminReferences(Assembly assembly)
        => assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name.StartsWith("MudAdmin.", StringComparison.Ordinal))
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
        => Directory.GetDirectories(Path.Combine(RepositoryRoot(), "backend", "modules"), "*",
                SearchOption.TopDirectoryOnly)
            // 模块目录已简化为 modules/{Module}；排除历史残留的 MudAdmin.Modules.* 空壳
            .Where(dir => !Path.GetFileName(dir).StartsWith("MudAdmin.Modules.", StringComparison.Ordinal))
            .SelectMany(dir => Directory.GetFiles(dir, "*.csproj", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                           && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    /// <summary>取模块根名（去掉三拆后缀 <c>.Core</c> / <c>.Api</c> / <c>.Jobs</c>）。</summary>
    private static string ModuleFamily(string projectName)
    {
        foreach (var suffix in new[] {".Core", ".Api", ".Jobs"})
        {
            if (projectName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return projectName[..^suffix.Length];
            }
        }

        return projectName;
    }

    private static IEnumerable<string> ModuleSourceFiles()
        => Directory.GetDirectories(Path.Combine(RepositoryRoot(), "backend", "modules"), "*",
                SearchOption.TopDirectoryOnly)
            .Where(dir => !Path.GetFileName(dir).StartsWith("MudAdmin.Modules.", StringComparison.Ordinal))
            .SelectMany(dir => Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                           && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static IEnumerable<string> ProductionProjectFiles()
    {
        var backend = Path.Combine(RepositoryRoot(), "backend");
        return ProductionDirectories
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
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/MudAdmin.slnx）");
    }
}
