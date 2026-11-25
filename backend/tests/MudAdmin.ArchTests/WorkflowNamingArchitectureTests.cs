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
        var root = LocateBackendRoot();
        var moduleRoot = Path.Combine(root, "modules", "MudAdmin.Modules.Workflow");
        var hostRoot = Path.Combine(root, "hosts", "MudAdmin.Api", "OpenApi");
        var offenders = new List<string>();

        foreach (var directory in new[] { moduleRoot, hostRoot }.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (IsBuildOutput(file))
                {
                    continue;
                }

                ScanFile(file, root, offenders, stripComments: true);
            }
        }

        Assert.True(offenders.Count == 0,
            "工作流生产代码不得使用 WarmFlow* 标识、/warm-flow* 路由或 SPRING_BOOT：\n"
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 工作流前端源码不得残留旧路由或运行时框架值()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(LocateBackendRoot(), ".."));
        var frontendRoot = Path.Combine(repoRoot, "frontend", "admin", "src");
        var offenders = new List<string>();

        if (Directory.Exists(frontendRoot))
        {
            foreach (var file in Directory.EnumerateFiles(frontendRoot, "*", SearchOption.AllDirectories))
            {
                if (IsBuildOutput(file) || Path.GetExtension(file) is not (".ts" or ".tsx" or ".vue"
                    or ".js" or ".jsx" or ".mts" or ".cts" or ".mjs" or ".cjs"))
                {
                    continue;
                }

                ScanFile(file, repoRoot, offenders, stripComments: true);
            }
        }

        Assert.True(offenders.Count == 0,
            "工作流前端源码不得使用 /warm-flow* 路由、WarmFlow* 标识或 SPRING_BOOT：\n"
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 工作流模块文件名不得保留上游项目名()
    {
        var moduleRoot = Path.Combine(LocateBackendRoot(), "modules", "MudAdmin.Modules.Workflow");
        var offenders = Directory.EnumerateFiles(moduleRoot, "*", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file)
                           && Path.GetFileName(file).Contains("WarmFlow", StringComparison.OrdinalIgnoreCase))
            .Select(file => Path.GetRelativePath(LocateBackendRoot(), file))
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

    private static void ScanFile(string file, string root, List<string> offenders, bool stripComments)
    {
        var lineNumber = 0;
        foreach (var line in File.ReadLines(file))
        {
            lineNumber++;
            var content = stripComments ? StripComments(line) : line;
            if (LegacyIdentifier.IsMatch(content) || LegacyRoute.IsMatch(content))
            {
                offenders.Add($"{Path.GetRelativePath(root, file).Replace('\\', '/')}:{lineNumber} → {line.Trim()}");
            }
        }
    }

    private static string StripComments(string line)
    {
        var index = line.IndexOf("//", StringComparison.Ordinal);
        return index >= 0 ? line[..index] : line;
    }

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
               || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
               || normalized.Contains("/node_modules/", StringComparison.OrdinalIgnoreCase);
    }

    private static string LocateBackendRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
