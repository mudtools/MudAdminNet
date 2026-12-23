using System.Reflection;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.ArchTests.Observability;

/// <summary>
/// 可观测注册表门禁（docs/PRD/可观测性-Bug修复与功能完善方案.md WP1/WP6）：
/// 1) 生产源码禁止以字面量直接构造 <c>Meter</c> / <c>ActivitySource</c>，名称必须来自 <see cref="TelemetryNames"/>；
/// 2) 各指标类的 <c>MeterName</c> 只能引用注册表的 Meter 成员，新增指标类无需登记即被覆盖；
/// 3) 注册表取值固定，改名必须同步订阅方与本文档口径；
/// 4) Web 宿主不得使用 UseSerilogRequestLogging / EnrichDiagnosticContext（访问日志由 AccessLogMiddleware 统一输出，TraceId 由全局富化器注入）。
/// </summary>
public sealed class ObservabilityArchitectureTests
{
    private static readonly Regex DirectInstrumentPattern = new(
        "new\\s+(?:Meter|ActivitySource)\\s*\\(\\s*\"(?<name>[^\"]+)\"",
        RegexOptions.Compiled);

    private static readonly Regex MeterNameReferencePattern = new(
        "\\bMeterName\\s*=\\s*(?:[A-Za-z_][\\w.]*\\.)?TelemetryNames\\.(?<member>\\w+)",
        RegexOptions.Compiled);

    private static readonly Regex RequestLogEnrichmentPattern = new(
        "UseSerilogRequestLogging|EnrichDiagnosticContext",
        RegexOptions.Compiled);

    [Fact]
    public void 字面量构造判据应命中典型样本()
    {
        Assert.Matches(DirectInstrumentPattern, "private static readonly Meter Meter = new Meter(\"MudAdmin.Custom\");");
        Assert.Matches(DirectInstrumentPattern, "var source = new ActivitySource(\"MudAdmin.Workflow\");");
        Assert.DoesNotMatch(DirectInstrumentPattern, "private static readonly Meter Meter = new(TelemetryNames.PlatformMeter);");
        Assert.DoesNotMatch(DirectInstrumentPattern, "var source = WorkflowTelemetry.ActivitySource;");
    }

    [Fact]
    public void MeterName引用判据应识别各种限定写法()
    {
        Assert.Matches(MeterNameReferencePattern, "public const string MeterName = TelemetryNames.PlatformMeter;");
        Assert.Matches(MeterNameReferencePattern, "public const string MeterName = Diagnostics.TelemetryNames.PersistenceMeter;");
        Assert.DoesNotMatch(MeterNameReferencePattern, "public const string MeterName = \"MudAdmin.Persistence\";");
    }

    [Fact]
    public void 生产源码不得以字面量构造Meter或ActivitySource()
    {
        var (files, offenders) = Scan(static source =>
            source.Lines.Any(line => !IsComment(line) && DirectInstrumentPattern.IsMatch(line)));

        Assert.True(files > 300, $"扫描文件数异常（{files}），禁止「扫不到文件 = 通过」。");
        Assert.True(offenders.Count == 0,
            "Meter/ActivitySource 名称必须取自 TelemetryNames，禁止在调用点写死字面量：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void MeterName常量只能引用注册表内的Meter()
    {
        var registry = typeof(TelemetryNames)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .ToDictionary(field => field.Name, field => (string?)field.GetValue(null), StringComparer.Ordinal);
        var meterNames = TelemetryNames.Meters.ToHashSet(StringComparer.Ordinal);

        var offenders = new List<string>();
        foreach (var directory in SourceDirectories())
        {
            foreach (var source in ArchScan.Snapshots(directory))
            {
                foreach (var line in source.Lines.Where(line => !IsComment(line)))
                {
                    foreach (Match match in MeterNameReferencePattern.Matches(line))
                    {
                        var member = match.Groups["member"].Value;
                        if (!registry.TryGetValue(member, out var name) || name is null || !meterNames.Contains(name))
                        {
                            offenders.Add($"{RelativePath(source.Path)}：{line.Trim()}");
                        }
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "指标的 MeterName 必须指向 TelemetryNames 中已注册的 Meter，未注册名称不会被订阅：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 注册表取值应与订阅清单一致()
    {
        Assert.Equal(["MudAdmin", "MudAdmin.Persistence", "MudAdmin.Workflow", "MudAdmin.AIKnowledge"],
            TelemetryNames.Meters);
        Assert.Equal(["MudAdmin", "MudAdmin.Workflow"], TelemetryNames.ActivitySources);
    }

    [Fact]
    public void Web宿主不得使用Serilog请求日志中间件()
    {
        var offenders = ArchScan.Snapshots(ArchScan.HostRoot("MudAdmin.Api"))
            .Where(source => source.Lines.Any(RequestLogEnrichmentPattern.IsMatch))
            .Select(source => RelativePath(source.Path))
            .ToList();

        Assert.True(offenders.Count == 0,
            "访问日志统一由 AccessLogMiddleware 输出、TraceId 由全局富化器注入，禁止引入 UseSerilogRequestLogging/EnrichDiagnosticContext：\n  "
            + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 工作流Activity入口必须接入失败标记()
    {
        var offenders = new List<string>();
        foreach (var directory in SourceDirectories())
        {
            foreach (var source in ArchScan.Snapshots(directory))
            {
                var code = source.Lines.Where(line => !IsComment(line)).ToArray();
                if (!code.Any(line => line.Contains("WorkflowTelemetry.StartActivity(", StringComparison.Ordinal)))
                {
                    continue;
                }

                if (!code.Any(line => line.Contains("WorkflowTelemetry.MarkFailed(", StringComparison.Ordinal)))
                {
                    offenders.Add(RelativePath(source.Path));
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "开启工作流 Activity 的入口必须同时接入异常边界，失败链路不允许保持 Unset：\n  "
            + string.Join("\n  ", offenders));
    }

    private static (int Files, List<string> Offenders) Scan(Func<SourceText, bool> isOffender)
    {
        var files = 0;
        var offenders = new List<string>();
        foreach (var directory in SourceDirectories())
        {
            foreach (var source in ArchScan.Snapshots(directory))
            {
                files++;
                if (isOffender(source))
                {
                    offenders.Add(RelativePath(source.Path));
                }
            }
        }

        return (files, offenders);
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

    private static string RelativePath(string path)
        => Path.GetRelativePath(ArchScan.BackendRoot, path).Replace('\\', '/');

    private static bool IsComment(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith('*')
            || trimmed.StartsWith("/*", StringComparison.Ordinal);
    }
}
