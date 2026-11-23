using RuoYi.Infrastructure.Abstractions.Scheduling;
using System.Reflection;
using System.Text.Json;

using Quartz;

using RuoYi.Modules.Demo;
using RuoYi.Modules.Workflow;
using RuoYi.SharedKernel.Attributes;

namespace RuoYi.ArchTests;

/// <summary>
/// 调度注册配置门禁（docs/config-audit-remediation-plan.md T-03/T-04）：
/// 1) 两宿主 <c>Scheduling:Jobs</c> 的每一项必须指到真实存在的 <c>[JobExecutor]</c>，Cron 必须合法（否则启动期才崩）；
/// 2) Demo 演示执行器不得出现在宿主默认调度清单（生产每 60s 跑一次演示任务并写调度日志）。
/// 合并为一处解析，避免两个测试类各读一遍同一份配置。
/// </summary>
public sealed class SchedulingConfigArchitectureTests
{
    /// <summary>金丝雀自证：执行器名集合与 Cron 判据必须命中/排除典型样本</summary>
    [Fact]
    public void 调度判据应命中典型样本()
    {
        var executors = AllKnownExecutors();
        Assert.Contains("jobLogClean", executors);
        Assert.Contains("workflowEventTimer", executors);

        Assert.True(IsValidCron("0 30 3 * * ?"));
        Assert.False(IsValidCron("每天三点半"));
    }

    [Fact]
    public void 宿主默认调度项必须指向真实执行器且Cron合法()
    {
        var executors = AllKnownExecutors();
        var offenders = new List<string>();

        foreach (var (host, file) in HostConfigFiles())
        {
            foreach (var job in ReadJobs(file))
            {
                if (!executors.Contains(job.Type))
                {
                    offenders.Add($"{host} → Jobs[{job.Name}].Type={job.Type} 没有对应 [JobExecutor]");
                }

                if (!string.IsNullOrWhiteSpace(job.Cron) && !IsValidCron(job.Cron))
                {
                    offenders.Add($"{host} → Jobs[{job.Name}].Cron={job.Cron} 不是合法 Quartz 表达式");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "宿主默认调度清单必须指向真实执行器且使用合法 Cron（否则启动期才暴露）：\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void Demo演示任务不得出现在宿主默认调度清单()
    {
        var demoExecutors = CollectExecutorNames(typeof(DemoModule).Assembly);
        var offenders = new List<string>();

        foreach (var (host, file) in HostConfigFiles())
        {
            foreach (var job in ReadJobs(file).Where(job => demoExecutors.Contains(job.Type)))
            {
                offenders.Add($"{host} → Jobs[{job.Name}].Type={job.Type}");
            }
        }

        Assert.True(offenders.Count == 0,
            "Demo 演示任务不得出现在宿主默认调度清单（生产会按默认频率长期运行并写调度日志）；" +
            "演示能力经 durable job + POST /monitor/job/trigger 保留：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void MySql方言驱动必须在FreeSql与Quartz之间统一()
    {
        // Quartz UseMySqlConnector 通过反射加载 "MySqlConnector.MySqlConnection, MySqlConnector"；
        // FreeSql.Provider.MySql 携带的是 MySql.Data（另一个程序集），二者不可互相替代。
        // 现状：安装前走 RAMJobStore 一切正常，安装后首次重启切 AdoJobStore 即启动失败
        // （"Provider 'MySqlConnector' needs the MySqlConnector package"）。
        // 因此 FreeSql 必须改用 FreeSql.Provider.MySqlConnector，与 Quartz 共用同一驱动；
        // 两个 MySql provider 同时存在会争用 DataType.MySql 注册，必须替换而不是追加。
        var root = FindRepositoryRoot();

        Assert.Contains("Include=\"MySqlConnector\"", ReadCsproj(root, "RuoYi.Platform"), StringComparison.Ordinal);

        foreach (var project in new[] { "RuoYi.Persistence.FreeSql", "RuoYi.Infrastructure" })
        {
            var csproj = ReadCsproj(root, project);
            Assert.Contains("Include=\"FreeSql.Provider.MySqlConnector\"", csproj, StringComparison.Ordinal);
            Assert.DoesNotContain("Include=\"FreeSql.Provider.MySql\"", csproj, StringComparison.Ordinal);
        }

        var packages = File.ReadAllText(Path.Combine(root, "backend", "Directory.Packages.props"));
        Assert.Contains("Include=\"FreeSql.Provider.MySqlConnector\"", packages, StringComparison.Ordinal);
        Assert.DoesNotContain("Include=\"FreeSql.Provider.MySql\"", packages, StringComparison.Ordinal);
    }

    private static string ReadCsproj(string root, string project)
        => File.ReadAllText(Path.Combine(root, "backend", "src", project, $"{project}.csproj"));

    /// <summary>Quartz 在构造时校验表达式；非法直接抛 FormatException</summary>
    private static bool IsValidCron(string expression)
    {
        try
        {
            _ = new CronExpression(expression);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static HashSet<string> CollectExecutorNames(params Assembly[] assemblies)
        => assemblies.Distinct().SelectMany(assembly => assembly.GetTypes())
            .Select(type => type.GetCustomAttribute<JobExecutorAttribute>())
            .Where(attribute => attribute is not null)
            .Select(attribute => attribute!.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> AllKnownExecutors()
        => CollectExecutorNames(
            typeof(RuoYiJob).Assembly,
            typeof(RuoYi.Platform.Scheduling.QuartzSchemaInitializer).Assembly,
            typeof(WorkflowModule).Assembly,
            typeof(DemoModule).Assembly);

    private static IEnumerable<(string Host, string File)> HostConfigFiles()
    {
        var root = FindRepositoryRoot();
        yield return ("RuoYi.Api", Path.Combine(root, "backend", "src", "RuoYi.Api", "appsettings.json"));
        yield return ("RuoYi.JobWorker", Path.Combine(root, "backend", "workers", "RuoYi.JobWorker", "appsettings.json"));
    }

    private static IReadOnlyList<(string Name, string Type, string? Cron)> ReadJobs(string path)
    {
        var options = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        using var document = JsonDocument.Parse(File.ReadAllText(path), options);
        if (!document.RootElement.TryGetProperty("Scheduling", out var scheduling)
            || !scheduling.TryGetProperty("Jobs", out var jobs)
            || jobs.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return jobs.EnumerateArray()
            .Select(job => (
                Name: job.TryGetProperty("Name", out var name) ? name.GetString() ?? string.Empty : string.Empty,
                Type: job.TryGetProperty("Type", out var type) ? type.GetString() ?? string.Empty : string.Empty,
                Cron: job.TryGetProperty("Cron", out var cron) ? cron.GetString() : null))
            .Where(job => !string.IsNullOrWhiteSpace(job.Name))
            .ToList();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "RuoYi.Net.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/RuoYi.Net.slnx）");
    }
}
