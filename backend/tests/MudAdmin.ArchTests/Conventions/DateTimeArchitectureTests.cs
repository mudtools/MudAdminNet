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
    public void 本地时钟判据应命中违规样本且不误伤UTC原语()
    {
        Assert.Matches(LocalClock, "var t = DateTime.Now;");
        Assert.Matches(LocalClock, "var d = DateTime.Today;");
        Assert.Matches(LocalClock, "var o = DateTimeOffset.Now;");
        Assert.DoesNotMatch(LocalClock, "var t = DateTime.UtcNow;");
        Assert.DoesNotMatch(LocalClock, "var t = timeProvider.GetUtcNow();");
    }

    [Fact]
    public void 生产代码不得使用本地时钟原语()
    {
        var offenders = new List<string>();
        var scanned = 0;

        foreach (var directory in SourceDirectories())
        {
            foreach (var file in ArchScan.Snapshots(directory))
            {
                scanned++;
                var lineNumber = 0;
                foreach (var line in file.Lines)
                {
                    lineNumber++;
                    if (IsComment(line))
                    {
                        continue;
                    }

                    if (LocalClock.IsMatch(line))
                    {
                        offenders.Add($"{Path.GetRelativePath(ArchScan.BackendRoot, file.Path)}:{lineNumber} → {line.Trim()}");
                    }
                }
            }
        }

        Assert.True(scanned > 300, $"扫描文件数异常（{scanned}），禁止「扫不到文件 = 通过」。");
        Assert.True(offenders.Count == 0,
            "发现本地时钟原语，请改用 TimeProvider 或 DateTime.UtcNow：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    private static IEnumerable<string> SourceDirectories()
    {
        yield return Path.Combine(ArchScan.BackendRoot, "framework");
        yield return Path.Combine(ArchScan.BackendRoot, "modules");
        foreach (var host in ArchScan.ExecutionHosts)
        {
            yield return ArchScan.HostRoot(host);
        }
    }

    private static bool IsComment(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed is ['/', '/', ..]
            || trimmed.StartsWith('*')
            || trimmed.StartsWith("/*", StringComparison.Ordinal);
    }
}
