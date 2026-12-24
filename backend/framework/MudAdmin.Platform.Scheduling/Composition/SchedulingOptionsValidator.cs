using System.Text.RegularExpressions;

namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// 调度配置启动校验：把"启动期才崩/静默失效"的任务清单配置错误提前到启动阶段。
/// 只校验本节的取值范围与 JobKey/TriggerKey 唯一性；执行器名是否存在由 JobSchedulerBootstrap 记录警告并按契约跳过。
/// 失败即拒绝启动（与 ConfigConsistencyValidator 的"宁可起不来也不静默失效"取向一致）。
/// </summary>
public sealed partial class SchedulingOptionsValidator : IValidateOptions<MudAdmin.SharedKernel.Options.SchedulingOptions>
{
    public ValidateOptionsResult Validate(string? name, MudAdmin.SharedKernel.Options.SchedulingOptions options)
    {
        var errors = new List<string>();
        // 具名选项（合并执行端按切片名注册）用切片名定位错误；非具名解析回落到 Scheduling
        var section = string.IsNullOrWhiteSpace(name) ? "Scheduling" : name;

        ValidateSection(options, section, errors);
        ValidateJobs(options.Jobs, section, errors);

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    /// <summary>节级字段校验：实例标识/调度器名/表前缀/线程池</summary>
    private static void ValidateSection(MudAdmin.SharedKernel.Options.SchedulingOptions options, string section, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(options.InstanceId) || options.InstanceId.Length > 128)
        {
            AddSection(errors, section, "InstanceId", "必填且不超过 128 个字符");
        }

        // 调度器名：多执行端并存时同库共享 AdoJobStore，重名会让两个 scheduler 互相抢触发器/互相 misfire
        if (string.IsNullOrWhiteSpace(options.SchedulerName) || options.SchedulerName.Length > 128)
        {
            AddSection(errors, section, "SchedulerName", "必填且不超过 128 个字符");
        }

        // 表前缀：决定 QRTZ_* 物理表名，配错会在错误的表集上建表/读写，且不会报错只会静默读不到
        if (string.IsNullOrWhiteSpace(options.TablePrefix) || options.TablePrefix.Length > 64
            || !TablePrefixPattern.IsMatch(options.TablePrefix))
        {
            AddSection(errors, section, "TablePrefix",
                "必填、不超过 64 个字符且只能是字母/数字/下划线（首字符为字母）");
        }

        if (options.ThreadCount is < 1 or > 200)
        {
            AddSection(errors, section, "ThreadCount", "非法（允许 1-200）",
                options.ThreadCount.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>任务清单校验：逐项检查必填/长度/重复键/表达式与数值区间</summary>
    private static void ValidateJobs(List<JobScheduleOptions> jobs, string section, List<string> errors)
    {
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var triggerKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < jobs.Count; index++)
        {
            var job = jobs[index];
            var path = $"{section}:Jobs[{index}]";
            if (string.IsNullOrWhiteSpace(job.Type))
            {
                Add(errors, path, "Type", "必填（执行器名）");
                continue;
            }

            if (string.IsNullOrWhiteSpace(job.Name))
            {
                Add(errors, path, "Name", "必填（显示名，同时用于触发器键）");
            }

            if (job.Name.Length > 64 || job.Type.Length > 128 || job.Group.Length > 64)
            {
                Add(errors, path, string.Empty, "名称/执行器名/分组超长（Name≤64、Type≤128、Group≤64）");
            }

            if (string.IsNullOrWhiteSpace(job.Group))
            {
                Add(errors, path, "Group", "不能为空");
            }

            // 同一执行器注册两次会生成两个 JobDetail/触发器，导致重复执行
            if (!types.Add(job.Type))
            {
                Add(errors, path, "Type", "重复：同一执行器只能注册一次", job.Type);
            }

            // 触发器键 = 显示名 + 分组；重复会让后注册者覆盖前者的调度计划
            if (!string.IsNullOrWhiteSpace(job.Name) && !triggerKeys.Add($"{job.Name}@{job.Group}"))
            {
                Add(errors, path, string.Empty, $"触发器键重复：Name={job.Name} + Group={job.Group}");
            }

            if (!string.IsNullOrWhiteSpace(job.Cron) && !IsValidCron(job.Cron))
            {
                Add(errors, path, "Cron", "不是合法 Quartz 表达式", job.Cron);
            }

            if (job.IntervalSeconds is <= 0)
            {
                Add(errors, path, "IntervalSeconds", "非法（必须为正整数秒；无固定间隔请留空）",
                    job.IntervalSeconds?.ToString(CultureInfo.InvariantCulture));
            }

            if (job.MaxRetryTimes is < 0)
            {
                Add(errors, path, "MaxRetryTimes", "非法（0 表示不重试）",
                    job.MaxRetryTimes?.ToString(CultureInfo.InvariantCulture));
            }

            if (job.RetryInterval is < 0)
            {
                Add(errors, path, "RetryInterval", "非法（不能为负）",
                    job.RetryInterval?.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>节级错误拼接（Scheduling:Field ...）</summary>
    private static void AddSection(List<string> errors, string section, string field, string detail,
        string? value = null)
        => errors.Add(value is null ? $"{section}:{field} {detail}" : $"{section}:{field}={value} {detail}");

    /// <summary>任务项错误拼接（Section:Jobs[i].Field ...）</summary>
    private static void Add(List<string> errors, string path, string field, string detail, string? value = null)
        => errors.Add(value is null
            ? $"{path}{(string.IsNullOrEmpty(field) ? "" : "." + field)} {detail}"
            : $"{path}.{field}={value} {detail}");

    private const string TablePrefixPatternRegex = @"^[A-Za-z][A-Za-z0-9_]*$";

    private static readonly Regex TablePrefixPattern = GetTablePrefixPattern();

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

    [GeneratedRegex(TablePrefixPatternRegex, RegexOptions.Compiled)]
    private static partial Regex GetTablePrefixPattern();
}
