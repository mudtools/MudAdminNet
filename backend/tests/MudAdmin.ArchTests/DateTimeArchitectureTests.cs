using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 时间架构门禁（docs/需求说明-01-系统基础设施.md）：
/// 生产代码禁止本地时钟原语 <c>DateTime.Now</c> / <c>DateTime.Today</c> / <c>DateTimeOffset.Now</c>，
/// 业务时刻统一注入 <see cref="TimeProvider"/>；仅允许 UTC 原语（UtcNow / GetUtcNow）。
/// </summary>
public class DateTimeArchitectureTests
{
    private static readonly Regex LocalClock = new(@"\b(DateTime\.(Now|Today)|DateTimeOffset\.Now)\b",
        RegexOptions.Compiled);

    [Fact]
    public void 生产代码不得使用本地时钟原语()
    {
        var root = LocateBackendRoot();
        var offenders = new List<string>();

        foreach (var projectRoot in new[]
                 {
                     "framework", "modules",
                     Path.Combine("hosts", "MudAdmin.Api"),
                     Path.Combine("hosts", "MudAdmin.JobWorker"),
                     Path.Combine("hosts", "MudAdmin.AiWorker")
                 })
        {
            var directory = Path.Combine(root, projectRoot);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (IsBuildOutput(file))
                {
                    continue;
                }

                var lineNumber = 0;
                foreach (var line in File.ReadLines(file))
                {
                    lineNumber++;
                    if (IsComment(line))
                    {
                        continue;
                    }

                    if (LocalClock.IsMatch(line))
                    {
                        offenders.Add($"{Path.GetRelativePath(root, file)}:{lineNumber} → {line.Trim()}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "发现本地时钟原语，请改用 TimeProvider 或 DateTime.UtcNow：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsComment(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed is ['/', '/', ..]
            || trimmed.StartsWith('*')
            || trimmed.StartsWith("/*", StringComparison.Ordinal);
    }

    /// <summary>bin/Debug/net10.0/ 向上 5 级 = backend/（与 DependencyTests 保持一致）</summary>
    private static string LocateBackendRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
