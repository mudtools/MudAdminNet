using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>工作流自有标识不得回退到上游项目名；溯源注释与上游署名不受此门禁约束。</summary>
public sealed class WorkflowNamingArchitectureTests
{
    private static readonly Regex LegacyIdentifier = new(
        @"\bWarmFlow[A-Za-z0-9_]*\b|\bSPRING_BOOT\b", RegexOptions.Compiled);

    private static readonly Regex LegacyRoute = new(
        """(?:/warm-flow(?:-ui)?(?:/|$)|["']warm-flow(?:-ui)?["'])""", RegexOptions.Compiled);

    [Fact]
    public void 工作流生产代码不得残留上游自有标识()
    {
        var moduleRoot = Path.Combine(ArchScan.BackendRoot, "modules", "Workflow");
        var hostRoot = Path.Combine(ArchScan.BackendRoot, "hosts", "MudAdmin.Api", "OpenApi");
        var offenders = new List<string>();

        foreach (var directory in new[] { moduleRoot, hostRoot }.Where(Directory.Exists))
        {
            foreach (var source in ArchScan.Snapshots(directory))
            {
                ScanFile(source, ArchScan.BackendRoot, offenders);
            }
        }

        Assert.True(offenders.Count == 0,
            "工作流生产代码不得使用 WarmFlow* 标识、/warm-flow* 路由或 SPRING_BOOT：\n"
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 工作流前端源码不得残留旧路由或运行时框架值()
    {
        var frontendRoot = Path.Combine(ArchScan.RepositoryRoot, "frontend", "admin", "src");
        Assert.True(Directory.Exists(frontendRoot), $"前端源码目录不存在，仓库根锚点断裂（{frontendRoot}）");
        var offenders = new List<string>();

        foreach (var source in ArchScan.Snapshots(frontendRoot))
        {
            if (Path.GetExtension(source.Path) is not (".ts" or ".tsx" or ".vue"
                or ".js" or ".jsx" or ".mts" or ".cts" or ".mjs" or ".cjs"))
            {
                continue;
            }

            ScanFile(source, ArchScan.RepositoryRoot, offenders);
        }

        Assert.True(offenders.Count == 0,
            "工作流前端源码不得使用 /warm-flow* 路由、WarmFlow* 标识或 SPRING_BOOT：\n"
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 工作流模块文件名不得保留上游项目名()
    {
        var moduleRoot = Path.Combine(ArchScan.BackendRoot, "modules", "Workflow");
        var offenders = ArchScan.Files(moduleRoot)
            .Where(file => Path.GetFileName(file).Contains("WarmFlow", StringComparison.OrdinalIgnoreCase))
            .Select(file => Path.GetRelativePath(ArchScan.BackendRoot, file))
            .ToList();

        Assert.True(offenders.Count == 0,
            "工作流模块文件名不得保留 WarmFlow：\n" + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 命名判据应命中旧标识并允许溯源注释()
    {
        Assert.Matches(LegacyIdentifier, "public sealed class WarmFlowEngine");
        Assert.Matches(LegacyIdentifier, "\"WarmFlow:TokenName\"");
        Assert.Matches(LegacyIdentifier, "\"SPRING_BOOT\"");
        Assert.Matches(LegacyRoute, "\"/warm-flow/save-json\"");
        Assert.Matches(LegacyRoute, "\"/warm-flow-ui/config\"");
        Assert.Matches(LegacyRoute, "[Route(\"warm-flow\")]");
        Assert.DoesNotMatch(LegacyIdentifier, StripComments("// 对应源 WarmFlowController"));
        Assert.DoesNotMatch(LegacyRoute, StripComments("// 源 /warm-flow/save-json"));
        Assert.DoesNotMatch(LegacyRoute, "warm-flow 上游");
    }

    private static void ScanFile(SourceText source, string root, List<string> offenders)
    {
        var lineNumber = 0;
        foreach (var line in source.Lines)
        {
            lineNumber++;
            var content = StripComments(line);
            if (LegacyIdentifier.IsMatch(content) || LegacyRoute.IsMatch(content))
            {
                offenders.Add($"{Path.GetRelativePath(root, source.Path).Replace('\\', '/')}:{lineNumber} → {line.Trim()}");
            }
        }
    }

    private static string StripComments(string line)
    {
        var index = line.IndexOf("//", StringComparison.Ordinal);
        return index >= 0 ? line[..index] : line;
    }
}
