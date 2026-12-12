using System.Text.RegularExpressions;

using Microsoft.Extensions.Options;

using Quartz;

namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// 调度配置启动校验：把"启动期才崩/静默失效"的任务清单配置错误提前到启动阶段。
/// 只校验本节的取值范围与 JobKey/TriggerKey 唯一性；执行器名是否存在由 JobSchedulerBootstrap 记录警告并按契约跳过。
/// 失败即拒绝启动（与 ConfigConsistencyValidator 的"宁可起不来也不静默失效"取向一致）。
/// </summary>
public sealed class SchedulingOptionsValidator : IValidateOptions<SchedulingOptions>
{
    public ValidateOptionsResult Validate(string? name, SchedulingOptions options)
    {
        var errors = new List<string>();
        // 具名选项（合并执行端按切片名注册）用切片名定位错误；非具名解析回落到 Scheduling
        var section = string.IsNullOrWhiteSpace(name) ? "Scheduling" : name;
        if (string.IsNullOrWhiteSpace(options.InstanceId) || options.InstanceId.Length > 128)
        {
            errors.Add($"{section}:InstanceId 必填且不超过 128 个字符");
        }

        // 调度器名：多执行端并存时同库共享 AdoJobStore，重名会让两个 scheduler 互相抢触发器/互相 misfire
        if (string.IsNullOrWhiteSpace(options.SchedulerName) || options.SchedulerName.Length > 128)
        {
            errors.Add($"{section}:SchedulerName 必填且不超过 128 个字符");
        }

        // 表前缀：决定 QRTZ_* 物理表名，配错会在错误的表集上建表/读写，且不会报错只会静默读不到
        if (string.IsNullOrWhiteSpace(options.TablePrefix) || options.TablePrefix.Length > 64
            || !TablePrefixPattern.IsMatch(options.TablePrefix))
        {
            errors.Add($"{section}:TablePrefix 必填、不超过 64 个字符且只能是字母/数字/下划线（首字符为字母）");
        }

        if (options.ThreadCount is < 1 or > 200)
        {
            errors.Add($"{section}:ThreadCount={options.ThreadCount} 非法（允许 1-200）");
        }

        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var triggerKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < options.Jobs.Count; index++)
        {
            var job = options.Jobs[index];
            var path = $"{section}:Jobs[{index}]";
            if (string.IsNullOrWhiteSpace(job.Type))
            {
                errors.Add($"{path}.Type 必填（执行器名）");
                continue;
            }

            if (string.IsNullOrWhiteSpace(job.Name))
            {
                errors.Add($"{path}.Name 必填（显示名，同时用于触发器键）");
            }

            if (job.Name.Length > 64 || job.Type.Length > 128 || job.Group.Length > 64)
            {
                errors.Add($"{path} 名称/执行器名/分组超长（Name≤64、Type≤128、Group≤64）");
            }

            if (string.IsNullOrWhiteSpace(job.Group))
            {
                errors.Add($"{path}.Group 不能为空");
            }

            // 同一执行器注册两次会生成两个 JobDetail/触发器，导致重复执行
            if (!types.Add(job.Type))
            {
                errors.Add($"{path}.Type={job.Type} 重复：同一执行器只能注册一次");
            }

            // 触发器键 = 显示名 + 分组；重复会让后注册者覆盖前者的调度计划
            if (!string.IsNullOrWhiteSpace(job.Name) && !triggerKeys.Add($"{job.Name}@{job.Group}"))
            {
                errors.Add($"{path} 触发器键重复：Name={job.Name} + Group={job.Group}");
            }

            if (!string.IsNullOrWhiteSpace(job.Cron) && !IsValidCron(job.Cron))
            {
                errors.Add($"{path}.Cron={job.Cron} 不是合法 Quartz 表达式");
            }

            if (job.IntervalSeconds is <= 0)
            {
                errors.Add($"{path}.IntervalSeconds={job.IntervalSeconds} 非法（必须为正整数秒；无固定间隔请留空）");
            }

            if (job.MaxRetryTimes is < 0)
            {
                errors.Add($"{path}.MaxRetryTimes={job.MaxRetryTimes} 非法（0 表示不重试）");
            }

            if (job.RetryInterval is < 0)
            {
                errors.Add($"{path}.RetryInterval={job.RetryInterval} 非法（不能为负）");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private const string TablePrefixPatternRegex = @"^[A-Za-z][A-Za-z0-9_]*$";

    private static readonly Regex TablePrefixPattern = new(TablePrefixPatternRegex, RegexOptions.Compiled);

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
}
