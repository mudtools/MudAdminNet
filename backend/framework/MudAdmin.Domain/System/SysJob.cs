using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// 自定义定时任务定义聚合（sys_job）。
/// 不变量：名称去首尾空白后 1~64 且全局唯一；触发方式三选一且互斥字段必须为空；
/// Cron ≤100 字符（语法由应用层端口校验）；间隔 10~2592000 秒；重试 0~10 次、间隔 1~3600 秒；
/// 执行器非空且创建后不可变（避免参数契约与历史语义漂移）。
/// </summary>
public class SysJob : AuditableEntity, IAggregateRoot
{
    /// <summary>自定义任务分组（固定值，为后续扩展保留列）</summary>
    public const string CustomGroupName = SchedulingConstants.CustomGroup;

    /// <summary>任务定义 ID（雪花 ID，对外序列化为字符串）</summary>
    public long JobId { get; set; }

    /// <summary>稳定标识（custom-{JobId}；创建时生成，之后不可变）</summary>
    public string JobKey { get; set; } = string.Empty;

    /// <summary>任务展示名称（全局唯一）</summary>
    public string JobName { get; set; } = string.Empty;

    /// <summary>执行器名（代码注册；创建后不可变）</summary>
    public string ExecutorName { get; set; } = string.Empty;

    /// <summary>任务分组（固定 custom）</summary>
    public string JobGroup { get; set; } = CustomGroupName;

    /// <summary>任务描述</summary>
    public string? Description { get; set; }

    /// <summary>触发方式（cron / interval / manual）</summary>
    public string TriggerType { get; set; } = CustomJobTriggerTypes.Manual;

    /// <summary>Cron 表达式（仅 cron 有值）</summary>
    public string? CronExpression { get; set; }

    /// <summary>固定间隔秒数（仅 interval 有值）</summary>
    public int? IntervalSeconds { get; set; }

    /// <summary>执行参数（执行器私有契约字符串，不做通用求值）</summary>
    public string? JobParams { get; set; }

    /// <summary>最大重试次数覆盖（null=继承执行器默认；0=不重试）</summary>
    public int? MaxRetryTimes { get; set; }

    /// <summary>重试间隔秒数覆盖（null=继承执行器默认）</summary>
    public int? RetryInterval { get; set; }

    /// <summary>定义级暂停（执行端同步为 PauseJob/ResumeJob）</summary>
    public bool Paused { get; set; }

    /// <summary>创建自定义任务（JobId/JobKey 由应用层生成后传入，保证全局唯一且稳定）</summary>
    public static SysJob Create(long jobId, string jobName, string executorName, string triggerType,
        string? cronExpression, int? intervalSeconds, string? jobParams, int? maxRetryTimes,
        int? retryInterval, string? description, bool paused)
    {
        var entity = new SysJob
        {
            JobId = jobId,
            JobKey = $"{SchedulingConstants.CustomJobKeyPrefix}{jobId}",
            JobName = NormalizeName(jobName!),
            ExecutorName = NormalizeName(executorName!),
            TriggerType = triggerType ?? CustomJobTriggerTypes.Manual,
            CronExpression = cronExpression,
            IntervalSeconds = intervalSeconds,
            JobParams = string.IsNullOrWhiteSpace(jobParams) ? null : jobParams,
            MaxRetryTimes = maxRetryTimes,
            RetryInterval = retryInterval,
            Description = description,
            Paused = paused
        };
        entity.Validate();
        return entity;
    }

    /// <summary>修改可编辑字段（执行器与 JobKey 不参与修改）</summary>
    public void UpdateDetails(string jobName, string triggerType, string? cronExpression,
        int? intervalSeconds, string? jobParams, int? maxRetryTimes, int? retryInterval,
        string? description, bool paused)
    {
        JobName = NormalizeName(jobName);
        TriggerType = triggerType;
        CronExpression = cronExpression;
        IntervalSeconds = intervalSeconds;
        JobParams = string.IsNullOrWhiteSpace(jobParams) ? null : jobParams;
        MaxRetryTimes = maxRetryTimes;
        RetryInterval = retryInterval;
        Description = description;
        Paused = paused;
        Validate();
    }

    /// <summary>暂停定义（执行端收敛为 PauseJob）</summary>
    public void Pause() => Paused = true;

    /// <summary>恢复定义（执行端收敛为 ResumeJob）</summary>
    public void Resume() => Paused = false;

    /// <summary>清除非当前触发方式的字段并校验全部不变量</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(JobName))
        {
            throw new DomainException("任务名称不能为空");
        }
        if (JobName.Length > CustomJobConstants.MaxJobNameLength)
        {
            throw new DomainException($"任务名称不能超过 {CustomJobConstants.MaxJobNameLength} 个字符");
        }

        if (string.IsNullOrWhiteSpace(ExecutorName))
        {
            throw new DomainException("执行器不能为空");
        }

        if (!string.IsNullOrEmpty(Description) && Description.Length > CustomJobConstants.MaxDescriptionLength)
        {
            throw new DomainException($"任务描述不能超过 {CustomJobConstants.MaxDescriptionLength} 个字符");
        }

        if (!string.IsNullOrEmpty(JobParams) && JobParams.Length > CustomJobConstants.MaxJobParamsLength)
        {
            throw new DomainException($"执行参数不能超过 {CustomJobConstants.MaxJobParamsLength} 个字符");
        }

        switch (TriggerType)
        {
            case CustomJobTriggerTypes.Cron:
                IntervalSeconds = null;
                if (string.IsNullOrWhiteSpace(CronExpression))
                {
                    throw new DomainException("Cron 触发方式必须填写 Cron 表达式");
                }
                if (CronExpression!.Length > CustomJobConstants.MaxCronExpressionLength)
                {
                    throw new DomainException($"Cron 表达式不能超过 {CustomJobConstants.MaxCronExpressionLength} 个字符");
                }
                break;

            case CustomJobTriggerTypes.Interval:
                CronExpression = null;
                if (IntervalSeconds is null or < CustomJobConstants.MinIntervalSeconds
                    or > CustomJobConstants.MaxIntervalSeconds)
                {
                    throw new DomainException(
                        $"固定间隔必须在 {CustomJobConstants.MinIntervalSeconds}~{CustomJobConstants.MaxIntervalSeconds} 秒之间");
                }
                break;

            case CustomJobTriggerTypes.Manual:
                CronExpression = null;
                IntervalSeconds = null;
                break;

            default:
                throw new DomainException($"不支持的触发方式：{TriggerType}");
        }

        if (MaxRetryTimes is < 0 or > CustomJobConstants.MaxRetryTimesUpper)
        {
            throw new DomainException($"最大重试次数必须在 0~{CustomJobConstants.MaxRetryTimesUpper} 之间");
        }

        if (RetryInterval is < CustomJobConstants.MinRetryIntervalSeconds
            or > CustomJobConstants.MaxRetryIntervalSeconds)
        {
            throw new DomainException(
                $"重试间隔必须在 {CustomJobConstants.MinRetryIntervalSeconds}~{CustomJobConstants.MaxRetryIntervalSeconds} 秒之间");
        }
    }

    private static string NormalizeName(string name) => name.Trim();
}
