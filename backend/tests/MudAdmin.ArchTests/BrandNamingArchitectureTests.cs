using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 品牌命名门禁（docs/需求说明-01-系统基础设施.md）：
/// 自有代码（生产目录 + tests/tools）与前端源码不得再出现旧品牌 <c>RuoYi</c>（含 ruoyi/RUOYI 等大小写变体）/ <c>若依</c>。
/// 例外仅限上游专名（<c>RuoYi-Vue-Plus</c> 等）与指向上游仓库的 URL；版权与许可声明统一登记在
/// 仓库根 <c>THIRD-PARTY-NOTICES</c> 与各 README 的致谢章节。门禁自身文本不可避免引用旧品牌，扫描时跳过。
/// </summary>
public class BrandNamingArchitectureTests
{
    private static readonly Regex LegacyBrand = new(@"RuoYi|若依", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex UpstreamProperName = new(
        @"RuoYi-Vue-Plus|RuoYi-Cloud-Plus|RuoYi-Vue", RegexOptions.Compiled);

    /// <summary>后端构建产物/运行时目录：枚举时直接剪枝，避免整树遍历（原为枚举后过滤，仍会遍历全部文件）。</summary>
    private static readonly ISet<string> BackendScanIgnoreDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "artifacts", "publish", ".git",
    };

    /// <summary>前端依赖/构建目录：<c>node_modules</c> 体量巨大，必须枚举期剪枝而非枚举后过滤。</summary>
    private static readonly ISet<string> FrontendScanIgnoreDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "dist", ".git", ".turbo", ".vite", ".stylelintcache",
    };

    [Fact]
    public void 生产代码不得残留旧品牌()
    {
        var root = LocateBackendRoot();
        var offenders = new ConcurrentBag<string>();

        foreach (var projectRoot in new[] { "framework", "modules", "hosts", "tests", "tools" })
        {
            var directory = Path.Combine(root, projectRoot);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in EnumerateSourceFiles(directory, BackendScanIgnoreDirs))
            {
                if (!IsScannedExtension(file) || IsBuildOutput(file) || IsRuntimeArtifact(file) || IsSelf(file))
                {
                    continue;
                }

                ScanFile(file, root, offenders);
            }
        }

        Assert.True(offenders.IsEmpty,
            "自有代码不得保留旧品牌 RuoYi（含 ruoyi/RUOYI 变体）/若依（上游专名与上游 URL 除外），违规清单：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 前端源码不得残留旧品牌()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(LocateBackendRoot(), ".."));
        var frontendRoot = Path.Combine(repoRoot, "frontend", "admin");
        var offenders = new ConcurrentBag<string>();

        if (!Directory.Exists(frontendRoot))
        {
            return;
        }

        foreach (var file in EnumerateSourceFiles(frontendRoot, FrontendScanIgnoreDirs))
        {
            if (IsBuildOutput(file) || !IsScannedExtension(file))
            {
                continue;
            }

            ScanFile(file, repoRoot, offenders);
        }

        Assert.True(offenders.IsEmpty,
            "前端源码不得保留旧品牌 RuoYi（含 ruoyi/RUOYI 变体）/若依（上游专名与上游 URL 除外），违规清单：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 解决方案与工程文件名应为MudAdmin前缀()
    {
        var root = LocateBackendRoot();

        Assert.True(File.Exists(Path.Combine(root, "MudAdmin.slnx")),
            "解决方案文件应命名为 MudAdmin.slnx。");
        Assert.False(File.Exists(Path.Combine(root, "RuoYi.Net.slnx")),
            "旧解决方案文件 RuoYi.Net.slnx 不应存在。");

        var legacyProjects = Directory
            .EnumerateFiles(Path.Combine(root, "framework"), "RuoYi.*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "modules"), "RuoYi.*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "hosts"), "RuoYi.*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "tests"), "RuoYi.*.csproj", SearchOption.AllDirectories))
            .ToList();

        Assert.True(legacyProjects.Count == 0,
            "工程文件应统一 MudAdmin.* 前缀，违规：" + Environment.NewLine
            + string.Join(Environment.NewLine, legacyProjects));
    }

    /// <summary>
    /// 深度优先生成源码文件，遇到 <paramref name="ignoredDirNames"/> 中的目录直接不入栈。
    /// 相比 <see cref="Directory.EnumerateFiles(string,string,SearchOption)"/>，不会遍历 node_modules/bin/obj 这类巨量目录。
    /// </summary>
    private static IEnumerable<string> EnumerateSourceFiles(string root, ISet<string> ignoredDirNames)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            string[] files;
            try
            {
                files = Directory.GetFiles(directory);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }

            string[] subDirectories;
            try
            {
                subDirectories = Directory.GetDirectories(directory);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var subDirectory in subDirectories)
            {
                if (!ignoredDirNames.Contains(Path.GetFileName(subDirectory)))
                {
                    pending.Push(subDirectory);
                }
            }
        }
    }

    private static void ScanFile(string file, string root, ConcurrentBag<string> offenders)
    {
        var lineNumber = 0;
        foreach (var line in File.ReadLines(file))
        {
            lineNumber++;
            if (!LegacyBrand.IsMatch(line) || IsUpstreamReference(line))
            {
                continue;
            }

            offenders.Add($"{Path.GetRelativePath(root, file)}:{lineNumber} → {line.Trim()}");
        }
    }

    /// <summary>上游专名与指向上游仓库的链接属于署名义务，不视为违规。</summary>
    private static bool IsUpstreamReference(string line)
    {
        if (UpstreamProperName.IsMatch(line))
        {
            return true;
        }

        return line.Contains("gitee.com/", StringComparison.OrdinalIgnoreCase)
            || line.Contains("github.com/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsScannedExtension(string path)
    {
        var fileName = Path.GetFileName(path);
        if (fileName.StartsWith(".env", StringComparison.Ordinal)
            || fileName is "Dockerfile" or ".gitignore" or ".gitattributes" or ".dockerignore" or ".editorconfig")
        {
            return true;
        }

        var extension = Path.GetExtension(path);
        return extension is ".cs" or ".csproj" or ".slnx" or ".json" or ".props" or ".bat" or ".ps1"
            or ".http" or ".xml" or ".yml" or ".yaml" or ".ts" or ".vue" or ".js" or ".mjs"
            or ".css" or ".scss" or ".html" or ".conf" or ".sh" or ".sql" or ".txt" or ".env" or ".md";
    }

    /// <summary>门禁文件自身必须书写旧品牌做匹配与提示，扫描时跳过</summary>
    private static bool IsSelf(string path)
        => string.Equals(Path.GetFileName(path), "BrandNamingArchitectureTests.cs", StringComparison.OrdinalIgnoreCase);

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/artifacts/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/publish/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>运行时产物（日志、本地上传目录、安装状态）可能记录部署绝对路径，不参与品牌扫描。</summary>
    private static bool IsRuntimeArtifact(string path)
    {
        var normalized = path.Replace('\\', '/');
        var fileName = Path.GetFileName(path);
        var inHostRuntimeDirectory = normalized.Contains("/hosts/", StringComparison.OrdinalIgnoreCase)
                                     && (normalized.Contains("/logs/", StringComparison.OrdinalIgnoreCase)
                                         || normalized.Contains("/upload/", StringComparison.OrdinalIgnoreCase));
        return inHostRuntimeDirectory
            || string.Equals(fileName, "install-state.json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "appsettings.Install.json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "install-report.json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>bin/Debug/net10.0/ 向上 5 级 = backend/（与 DependencyTests 保持一致）</summary>
    private static string LocateBackendRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
