namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// JobDetail 构建规格：承载执行器描述符、任务键、展示名与重试覆盖等散参数，
/// 替代 JobTopology.CreateJobDetail 的多参入口（漏传展示名会让日志展示名回退成 JobKey）。
/// </summary>
internal sealed record JobDefinitionSpec
{
    /// <summary>执行器描述符：JobType 与缺省重试策略的唯一来源</summary>
    internal required JobExecutorDescriptor Descriptor { get; init; }

    /// <summary>任务键（系统任务为执行器名，自定义任务为 custom-{JobId}）</summary>
    internal required JobKey Key { get; init; }

    /// <summary>展示名：必须显式提供，缺失会让日志展示名回退成 JobKey</summary>
    internal required string DisplayName { get; init; }

    /// <summary>任务说明（为空时由 JobBuilder 回退用展示名）</summary>
    internal string? Description { get; init; }

    /// <summary>任务参数 JSON（为空时落空串，保持 JobDataMap 语义）</summary>
    internal string? JobParams { get; init; }

    /// <summary>最大重试次数覆盖（null = 用执行器特性声明值）</summary>
    internal int? MaxRetryTimesOverride { get; init; }

    /// <summary>重试间隔秒数覆盖（null = 用执行器特性声明值）</summary>
    internal int? RetryIntervalOverride { get; init; }

    /// <summary>已持久化的 DAG 上下文（重启后回填，重建 JobDetail 不得丢失）</summary>
    internal string? PersistedWfContext { get; init; }
}
