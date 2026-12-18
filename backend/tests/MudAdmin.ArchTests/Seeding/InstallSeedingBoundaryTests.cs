using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MudAdmin.ArchTests;

/// <summary>
/// 安装与种子程序集拆分后的边界门禁（docs/PRD/安装与种子程序集拆分方案.md G1–G10）：
/// 守住「Seeding/Install 依赖面收窄」「安装能力仅 Web 宿主可达」「口令哈希走端口」「无旧程序集复活」
/// 「Web 装配单一来源」「内部可见性不外溢」这些拆分收益，防止后续演进静默退化。
/// </summary>
public sealed class InstallSeedingBoundaryTests
{
    private const string Seeding = "MudAdmin.Seeding";
    private const string Install = "MudAdmin.Install";
    private const string Hosting = "MudAdmin.Hosting";

    private static readonly Assembly SeedingAssembly = typeof(MudAdmin.Seeding.InstallSeedCatalog).Assembly;
    private static readonly Assembly InstallAssembly = typeof(MudAdmin.Install.InstallExtensions).Assembly;

    private static readonly string[] InstallInternalsVisibleTo = ["MudAdmin.UnitTests"];

    /// <summary>G1：MudAdmin.Install 只允许被 hosts/MudAdmin.Api 与测试工程引用；执行端/其它宿主引用即失败。</summary>
    [Fact]
    public void G1_安装能力只允许Web宿主与测试引用()
    {
        var offenders = new List<string>();
        foreach (var csproj in AllCsproj())
        {
            var project = Path.GetFileNameWithoutExtension(csproj);
            var normalized = csproj.Replace('\\', '/');
            var isApiHost = normalized.Contains("/hosts/MudAdmin.Api/", StringComparison.OrdinalIgnoreCase);
            var isTest = normalized.Contains("/tests/", StringComparison.OrdinalIgnoreCase);
            foreach (var reference in ProjectReferences(csproj))
            {
                if (Path.GetFileNameWithoutExtension(reference) != Install || project == Install)
                {
                    continue;
                }

                if (!isApiHost && !isTest)
                {
                    offenders.Add($"{project} → {Install}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "MudAdmin.Install 只允许被 hosts/MudAdmin.Api 或测试引用（执行端获得安装能力会创建安装状态/写配置）：\n  "
            + string.Join("\n  ", offenders));
    }

    /// <summary>G2：Install / Seeding 不得引用 Api、Modules.*，也不得引用 ASP.NET Core MVC/Builder。</summary>
    [Fact]
    public void G2_新程序集不得反向依赖宿主或模块()
    {
        var offenders = new List<string>();
        foreach (var project in new[] { Seeding, Install })
        {
            var csproj = Path.Combine(BackendRoot(), "framework", project, project + ".csproj");
            foreach (var reference in ProjectReferences(csproj))
            {
                var name = Path.GetFileNameWithoutExtension(reference);
                if (name == "MudAdmin.Api" || name.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal))
                {
                    offenders.Add($"{project} → {name}");
                }
            }
        }

        foreach (var assembly in new[] { SeedingAssembly, InstallAssembly })
        {
            foreach (var reference in assembly.GetReferencedAssemblies().Select(r => r.Name!))
            {
                if (reference.StartsWith("Microsoft.AspNetCore.Mvc", StringComparison.Ordinal)
                    || reference.StartsWith("Microsoft.AspNetCore.Builder", StringComparison.Ordinal))
                {
                    offenders.Add($"{assembly.GetName().Name} → {reference}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Seeding/Install 不得依赖 Api/模块/ASP.NET Core MVC：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>G3：Seeding 的 MudAdmin 引用集合必须是 7.1 矩阵内（不得出现 Caching/Identity/Platform）。</summary>
    [Fact]
    public void G3_种子引擎依赖面必须收窄()
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "MudAdmin.SharedKernel", "MudAdmin.Api.Contracts", "MudAdmin.Domain",
            "MudAdmin.Application", "MudAdmin.Infrastructure.Abstractions", "MudAdmin.Persistence.FreeSql",
        };
        var csproj = Path.Combine(BackendRoot(), "framework", Seeding, Seeding + ".csproj");
        var offenders = ProjectReferences(csproj)
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name is not null && name.StartsWith("MudAdmin.", StringComparison.Ordinal))
            .Where(name => !allowed.Contains(name!))
            .Select(name => $"{Seeding} → {name}")
            .ToList();

        Assert.True(offenders.Count == 0, "Seeding 只能引用 7.1 矩阵内程序集：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>G4：Seeding / Install 源码不得直接调用 BCrypt（口令哈希必须经 IPasswordVerifier 端口）。</summary>
    [Fact]
    public void G4_口令哈希必须走端口()
    {
        var pattern = new Regex(@"BCrypt\.Net|using BCrypt", RegexOptions.Compiled);
        var offenders = new List<string>();
        foreach (var project in new[] { Seeding, Install })
        {
            var root = Path.Combine(BackendRoot(), "framework", project);
            foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).Where(path => !IsBuildOutput(path)))
            {
                if (pattern.IsMatch(File.ReadAllText(file)))
                {
                    offenders.Add(file.Replace(BackendRoot(), string.Empty).TrimStart('\\', '/'));
                }
            }
        }

        Assert.True(offenders.Count == 0, "Seeding/Install 不得直调 BCrypt（须经 IPasswordVerifier）：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>G5：旧程序集不得复活（目录与 slnx 条目都不能重新出现）。</summary>
    [Fact]
    public void G5_旧程序集不得复活()
    {
        var dir = Path.Combine(BackendRoot(), "framework", "MudAdmin.Infrastructure");
        Assert.False(Directory.Exists(dir), $"旧的 framework/MudAdmin.Infrastructure 目录不应存在：{dir}");
        var slnx = File.ReadAllText(Path.Combine(BackendRoot(), "MudAdmin.slnx"));
        Assert.DoesNotContain("MudAdmin.Infrastructure/MudAdmin.Infrastructure.csproj", slnx);
    }

    /// <summary>G6：新项目 RootNamespace 与程序集名一致，且源码命名空间必须归属本项目（仅加密子域豁免）。</summary>
    [Fact]
    public void G6_名称与内容不得再次分离()
    {
        foreach (var project in new[] { Seeding, Install, Hosting })
        {
            var directory = Path.Combine(BackendRoot(), "framework", project);
            var csproj = Path.Combine(directory, project + ".csproj");
            var rootNs = XDocument.Load(csproj).Descendants("RootNamespace").Select(e => e.Value).FirstOrDefault();
            Assert.Equal(project, rootNs);

            // 组合根内部不得再出现其它程序集的命名空间；下沉的字段加密实现保留原命名空间，明确豁免
            var encryptionDirectory = $"{Path.DirectorySeparatorChar}Serialization{Path.DirectorySeparatorChar}Encryption{Path.DirectorySeparatorChar}";
            var offenders = Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories)
                .Where(path => !IsBuildOutput(path))
                .Where(path => !path.Contains(encryptionDirectory, StringComparison.Ordinal))
                .Select(path => (Path: path, Declaration: Regex.Match(File.ReadAllText(path), @"^\s*namespace\s+([\w.]+)\s*;", RegexOptions.Multiline)))
                .Where(item => item.Declaration.Success)
                .Where(item => item.Declaration.Groups[1].Value != project
                            && !item.Declaration.Groups[1].Value.StartsWith(project + ".", StringComparison.Ordinal))
                .Select(item => item.Path.Replace(BackendRoot(), string.Empty).TrimStart('\\', '/'))
                .ToList();
            Assert.True(offenders.Count == 0,
                $"{project} 源码命名空间须为 {project} 或 {project}.*（加密子域豁免）：\n  " + string.Join("\n  ", offenders));
        }
    }

    /// <summary>G7：种子工具 SeedDiff/SeedSmoke 只引用 Seeding + Persistence.FreeSql；任何工具都不得引用 Install。</summary>
    [Fact]
    public void G7_工具不得具备向导能力()
    {
        var seedTools = new HashSet<string>(StringComparer.Ordinal) { "SeedDiff", "SeedSmoke" };
        var seedAllowed = new HashSet<string>(StringComparer.Ordinal) { Seeding, "MudAdmin.Persistence.FreeSql" };
        var offenders = new List<string>();
        foreach (var csproj in Directory.GetFiles(Path.Combine(BackendRoot(), "tools"), "*.csproj", SearchOption.AllDirectories))
        {
            var project = Path.GetFileNameWithoutExtension(csproj);
            foreach (var reference in ProjectReferences(csproj))
            {
                var name = Path.GetFileNameWithoutExtension(reference);
                if (name is null || !name.StartsWith("MudAdmin.", StringComparison.Ordinal))
                {
                    continue;
                }

                if (name == Install)
                {
                    offenders.Add($"{project} → {name}（工具不得具备向导能力）");
                }
                else if (seedTools.Contains(project) && !seedAllowed.Contains(name))
                {
                    offenders.Add($"{project} → {name}（种子工具只允许 Seeding + Persistence.FreeSql）");
                }
            }
        }

        Assert.True(offenders.Count == 0, "工具引用违规：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>G8：Web 装配 AddMudAdminInfrastructure 定义唯一存在于 hosts/MudAdmin.Api。</summary>
    [Fact]
    public void G8_Web装配单一来源()
    {
        var pattern = new Regex(@"IServiceCollection\s+AddMudAdminInfrastructure\s*\(", RegexOptions.Compiled);
        var offenders = new List<string>();
        var definitions = 0;
        foreach (var file in Directory.GetFiles(BackendRoot(), "*.cs", SearchOption.AllDirectories).Where(path => !IsBuildOutput(path)))
        {
            var normalized = file.Replace('\\', '/');
            if (!normalized.Contains("/backend/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (pattern.IsMatch(File.ReadAllText(file)))
            {
                definitions++;
                if (!normalized.Contains("/hosts/MudAdmin.Api/", StringComparison.OrdinalIgnoreCase))
                {
                    offenders.Add(file.Replace(BackendRoot(), string.Empty).TrimStart('\\', '/'));
                }
            }
        }

        Assert.True(definitions == 1 && offenders.Count == 0,
            "AddMudAdminInfrastructure 定义必须唯一且只在 hosts/MudAdmin.Api：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>G9：InternalsVisibleTo 边界收敛——Seeding ⊆ 白名单（含 Install/测试），Install 仅 UnitTests。</summary>
    [Fact]
    public void G9_内部可见性边界收敛()
    {
        var seedingAllowed = new HashSet<string>(StringComparer.Ordinal)
        {
            Install, "MudAdmin.UnitTests", "MudAdmin.ContractTests", "MudAdmin.IntegrationTests",
            "MudAdmin.Modules.Workflow.Tests", "MudAdmin.Modules.DocumentLibrary.Tests",
        };
        var seedingCfg = InternalsVisibleTo(Path.Combine(BackendRoot(), "framework", Seeding, Seeding + ".csproj"));
        var badSeeding = seedingCfg.Where(name => !seedingAllowed.Contains(name!)).Select(n => $"{Seeding} → {n}").ToList();
        Assert.True(badSeeding.Count == 0, "Seeding InternalsVisibleTo 超出白名单：\n  " + string.Join("\n  ", badSeeding));
        Assert.DoesNotContain("MudAdmin.Modules.Demo.Tests", seedingCfg);

        var installCfg = InternalsVisibleTo(Path.Combine(BackendRoot(), "framework", Install, Install + ".csproj"));
        Assert.Equal(InstallInternalsVisibleTo, installCfg.Where(n => n is not null).ToArray()!);
    }

    /// <summary>G10：Install 程序集（含传递）不得引用 MudAdmin.Identity 与主 MudAdmin.Platform。</summary>
    [Fact]
    public void G10_安装向导不得拖入认证与平台()
    {
        var forbidden = new[] { "MudAdmin.Identity", "MudAdmin.Platform" };
        var offenders = InstallAssembly.GetReferencedAssemblies()
            .Select(r => r.Name!)
            .Where(name => forbidden.Contains(name, StringComparer.Ordinal))
            .Select(name => $"{Install} → {name}")
            .ToList();

        Assert.True(offenders.Count == 0, "Install 不得引用认证/平台能力：\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>G11：3 个测试工程内手工拼装的 Web 装配，必须与 Api 的 AddMudAdminInfrastructure 保持同一调用序列（宿主装配变动未同步即红）。</summary>
    [Fact]
    public void G11_测试内Web装配与Api保持一致()
    {
        var apiFile = Path.Combine(BackendRoot(), "hosts", "MudAdmin.Api", "Composition", "WebInfrastructureExtensions.cs");
        Assert.True(File.Exists(apiFile), $"未找到 Api Web 装配文件：{apiFile}");
        var apiCalls = ExtractAssemblyCalls(apiFile);
        Assert.True(apiCalls.Count >= 6, $"Api 装配调用数量异常（{apiCalls.Count}）：{apiFile}");

        var helpers = new[]
        {
            Path.Combine(BackendRoot(), "tests", "MudAdmin.UnitTests", "WebHostTestComposition.cs"),
            Path.Combine(BackendRoot(), "tests", "MudAdmin.Modules.Demo.Tests", "WebHostTestComposition.cs"),
            Path.Combine(BackendRoot(), "tests", "MudAdmin.Modules.Workflow.Tests", "Infrastructure", "WebHostTestComposition.cs"),
        };
        var offenders = new List<string>();
        foreach (var helper in helpers)
        {
            if (!File.Exists(helper))
            {
                offenders.Add($"缺少测试 helper：{helper.Replace(BackendRoot(), string.Empty).TrimStart('\\', '/')}");
                continue;
            }

            var calls = ExtractAssemblyCalls(helper);
            if (!calls.SequenceEqual(apiCalls, StringComparer.Ordinal))
            {
                offenders.Add($"{Path.GetFileName(helper)} 的装配序列与 Api 不一致（Api {apiCalls.Count} 项 vs helper {calls.Count} 项）");
            }
        }

        Assert.True(offenders.Count == 0,
            "测试内手工拼装的 Web 装配必须与 Api WebInfrastructureExtensions 一致（同步修改两者）：\n  " + string.Join("\n  ", offenders));
    }

    private static List<string> ExtractAssemblyCalls(string file)
    {
        var text = Regex.Replace(File.ReadAllText(file), @"\s+", string.Empty);
        var calls = new List<string>();
        foreach (Match match in Regex.Matches(text, @"services\.[A-Za-z0-9_]+(?:<[^;()]*?>)?\([^;]*?\);"))
        {
            calls.Add(Regex.Replace(match.Value, @"registerOutboxRelay:[A-Za-z]+", "registerOutboxRelay:*"));
        }

        return calls;
    }

    private static IEnumerable<string> InternalsVisibleTo(string csproj)
        => XDocument.Load(csproj).Descendants("InternalsVisibleTo")
            .Select(e => e.Attribute("Include")?.Value)
            .Where(v => v is not null)
            .Select(v => v!);

    private static IEnumerable<string> AllCsproj()
    {
        var root = BackendRoot();
        foreach (var top in new[] { "framework", "modules", "hosts", "tools", "tests" })
        {
            var dir = Path.Combine(root, top);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var csproj in Directory.GetFiles(dir, "*.csproj", SearchOption.AllDirectories).Where(path => !IsBuildOutput(path)))
            {
                yield return csproj;
            }
        }
    }

    private static IEnumerable<string> ProjectReferences(string csproj)
        => XDocument.Load(csproj).Descendants("ProjectReference")
            .Select(e => e.Attribute("Include")?.Value)
            .Where(v => v is not null)
            .Select(v => v!);

    private static bool IsBuildOutput(string path)
        => path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
           || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}");

    private static string BackendRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return Path.Combine(directory.FullName, "backend");
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位 backend/MudAdmin.slnx");
    }
}