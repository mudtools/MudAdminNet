using Microsoft.Extensions.Options;

using Quartz;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 调度配置启动校验：把"启动期才崩/静默失效"的 <c>Scheduling:Jobs</c> 配置错误提前到启动阶段。
/// 只校验本节的取值范围与 JobKey/TriggerKey 唯一性；执行器名是否存在由 JobSchedulerBootstrap 记录警告并按契约跳过。
/// 失败即拒绝启动（与 ConfigConsistencyValidator 的"宁可起不来也不静默失效"取向一致）。
/// </summary>
public sealed class SchedulingOptionsValidator : IValidateOptions<SchedulingOptions>
{
    public ValidateOptionsResult Validate(string? name, SchedulingOptions options)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(options.InstanceId) || options.InstanceId.Length > 128)
        {
            errors.Add("Scheduling:InstanceId 必填且不超过 128 个字符");
        }

        if (options.ThreadCount is < 1 or > 200)
        {
            errors.Add($"Scheduling:ThreadCount={options.ThreadCount} 非法（允许 1-200）");
        }

        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var triggerKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < options.Jobs.Count; index++)
        {
            var job = options.Jobs[index];
            var path = $"Scheduling:Jobs[{index}]";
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
