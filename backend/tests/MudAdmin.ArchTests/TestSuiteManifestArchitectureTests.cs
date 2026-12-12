using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MudAdmin.ArchTests;

/// <summary>
/// 测试工程清单门禁（docs/需求说明-01-系统基础设施.md §4.1 / §9.1）：
/// 1) tests/**/*.Tests.csproj 与 MudAdmin.slnx 的 /tests/ 节点必须双向一致，防"建了测试工程却不被门禁执行"；
/// 2) 每个有业务代码的模块必须配套测试工程，防模块无测试；
/// 3) 集成测试类必须声明 Category Trait，防新增用例被 Fast 门禁的分层过滤静默漏跑。
/// </summary>
public class TestSuiteManifestArchitectureTests
{
    private static readonly Regex TestClassPattern = new(@"^public\s+(sealed\s+)?class\s+\w+Tests\b",
        RegexOptions.Compiled | RegexOptions.Multiline);

    [Fact]
    public void 测试工程必须与解决方案tests节点双向一致()
    {
        var backend = LocateBackendRoot();
        var solutionProjects = ReadSolutionProjects(backend)
            .Where(path => path.StartsWith("tests/", StringComparison.OrdinalIgnoreCase))
            .Select(Normalize)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var diskProjects = Directory.EnumerateFiles(Path.Combine(backend, "tests"), "*.csproj",
                SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path) && !IsTestKit(path))
            .Select(path => Normalize(Path.GetRelativePath(backend, path)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missingFromSolution = diskProjects.Except(solutionProjects, StringComparer.OrdinalIgnoreCase).ToArray();
        var missingOnDisk = solutionProjects.Except(diskProjects, StringComparer.OrdinalIgnoreCase).ToArray();

        Assert.True(missingFromSolution.Length == 0 && missingOnDisk.Length == 0,
            "测试工程清单不一致（slnx 与 tests 目录必须双向一致，门禁按目录自动发现）：" + Environment.NewLine
            + (missingFromSolution.Length > 0
                ? "  未登记到 MudAdmin.slnx：" + string.Join("; ", missingFromSolution) + Environment.NewLine
                : string.Empty)
            + (missingOnDisk.Length > 0
                ? "  slnx 登记的工程在磁盘不存在：" + string.Join("; ", missingOnDisk)
                : string.Empty));
    }

    [Fact]
    public void 每个业务模块必须有配套测试工程()
    {
        var backend = LocateBackendRoot();
        // 模块目录已简化为 modules/{Module}；只纳入真实模块（含 csproj），排除历史残留的 MudAdmin.Modules.* 空壳。
        var modules = Directory.EnumerateDirectories(Path.Combine(backend, "modules"))
            .Where(dir => Directory.EnumerateFiles(dir, "*.csproj", SearchOption.AllDirectories).Any())
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();

        var suites = Directory.EnumerateFiles(Path.Combine(backend, "tests"), "*.csproj",
                SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path) && !IsTestKit(path))
            .Select(Path.GetFileNameWithoutExtension)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 测试工程仍以程序集名命名 tests/MudAdmin.Modules.{Module}.Tests（目录名简化为 {Module}）
        var lacking = modules.Where(module => !suites.Contains($"MudAdmin.Modules.{module}.Tests")).ToArray();

        Assert.True(lacking.Length == 0,
            "以下模块缺少配套测试工程（tests/<模块>.Tests）：" + string.Join("; ", lacking));
    }

    [Fact]
    public void 集成测试类必须声明Category标签()
    {
        var backend = LocateBackendRoot();
        var integrationDir = Path.Combine(backend, "tests", "MudAdmin.IntegrationTests");
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(integrationDir, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (!TestClassPattern.IsMatch(text))
            {
                continue;
            }

            // 计划任务分组用 Category=Component|E2E|Performance 执行；无标签的用例会被所有分层过滤漏掉
            if (!text.Contains("[Trait(\"Category\"", StringComparison.Ordinal))
            {
                offenders.Add(Path.GetFileName(file));
            }
        }

        Assert.True(offenders.Count == 0,
            "以下集成测试文件缺少 [Trait(\"Category\", ...)]，会被分层门禁静默漏跑：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    private static IEnumerable<string> ReadSolutionProjects(string backend)
    {
        var solution = Path.Combine(backend, "MudAdmin.slnx");
        Assert.True(File.Exists(solution), $"缺少解决方案文件：{solution}");

        var doc = XDocument.Load(solution);
        return doc.Descendants()
            .Where(element => element.Name.LocalName == "Project")
            .Select(element => element.Attribute("Path")?.Value)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!);
    }

    private static string Normalize(string path) => path.Replace('\\', '/').Trim();

    /// <summary>共享测试基座（TestKit）只被引用，不作为测试工程执行。</summary>
    private static bool IsTestKit(string path)
        => path.Replace('\\', '/').Contains("/TestKit", StringComparison.OrdinalIgnoreCase);

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>bin/Debug/net10.0/ 向上 5 级 = backend/（与 DependencyTests 保持一致）</summary>
    private static string LocateBackendRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
