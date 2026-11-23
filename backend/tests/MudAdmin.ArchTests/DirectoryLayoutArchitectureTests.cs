using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 目录布局门禁（docs/framework-directory-rename-plan.md）：
/// 框架与适配器程序集统一位于 backend/framework，禁止回退到 backend/src 的半改名状态。
/// </summary>
public class DirectoryLayoutArchitectureTests
{
    private static readonly Regex LegacyProjectPath = new(@"(^|[\\/])src[\\/]MudAdmin\.", RegexOptions.Compiled);

    [Fact]
    public void 框架目录应为framework且不得残留src()
    {
        var backend = LocateBackendRoot();

        Assert.True(Directory.Exists(Path.Combine(backend, "framework")), "缺少 backend/framework 目录。");
        Assert.False(Directory.Exists(Path.Combine(backend, "src")), "backend/src 已更名为 backend/framework，不得保留。");
    }

    [Fact]
    public void 解决方案与项目文件不得引用src路径()
    {
        var backend = LocateBackendRoot();
        var offenders = new List<string>();

        var files = Directory.EnumerateFiles(backend, "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(backend, "*.slnx", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(backend, "*.props", SearchOption.AllDirectories));

        foreach (var file in files)
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            if (LegacyProjectPath.IsMatch(File.ReadAllText(file)))
            {
                offenders.Add(Path.GetRelativePath(backend, file));
            }
        }

        Assert.True(offenders.Count == 0,
            "以下文件仍引用 src/MudAdmin.* 项目路径，请改为 framework/MudAdmin.*：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 代码生成模板不得再生成src引用()
    {
        var template = Path.Combine(LocateBackendRoot(), "framework", "MudAdmin.Application", "Tool", "Templates", "GenTemplates.cs");
        Assert.True(File.Exists(template), $"缺少代码生成模板：{template}");

        var text = File.ReadAllText(template);
        Assert.DoesNotContain("../../src/", text);
    }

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
