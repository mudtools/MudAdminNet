namespace MudAdmin.SharedKernel.Constants;

/// <summary>
/// 自定义定时任务触发方式常量（sys_job.trigger_type；与 Quartz 投影口径一致）。
/// 放在 SharedKernel：Domain 实体与执行端同步器都要使用，Domain 不引用 Api.Contracts。
/// </summary>
public static class CustomJobTriggerTypes
{
    /// <summary>Cron 表达式（按 Display:TimeZone 解释）</summary>
    public const string Cron = "cron";

    /// <summary>固定间隔（秒，RepeatForever）</summary>
    public const string Interval = "interval";

    /// <summary>仅手动（不建触发器，只能手动触发）</summary>
    public const string Manual = "manual";

    /// <summary>
    /// 触发方式归一化：大小写与首尾空白不敏感，缺省回落仅手动；
    /// 非法值原样返回（去空白后），由校验层给出可读错误。
    /// </summary>
    public static string Normalize(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return Manual;
        }

        return trimmed.ToLowerInvariant() switch
        {
            Cron => Cron,
            Interval => Interval,
            Manual => Manual,
            _ => trimmed
        };
    }
}

/// <summary>
/// 自定义定时任务校验与同步常量（不新增配置键，统一在此声明）。
/// </summary>
public static class CustomJobConstants
{
    /// <summary>执行端收敛周期（秒）：启动立即 + 每 15 秒读取一次定义快照</summary>
    public const int SyncIntervalSeconds = 15;

    /// <summary>任务名称长度上限（去首尾空白后）</summary>
    public const int MaxJobNameLength = 64;

    /// <summary>描述长度上限</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>执行参数长度上限（AI 自动任务中文提示词经 Storage JSON 转义后仍需容纳 2000 字）</summary>
    public const int MaxJobParamsLength = 20000;

    /// <summary>Cron 表达式长度上限</summary>
    public const int MaxCronExpressionLength = 100;

    /// <summary>固定间隔下限（秒）</summary>
    public const int MinIntervalSeconds = 10;

    /// <summary>固定间隔上限（秒，30 天）</summary>
    public const int MaxIntervalSeconds = 2592000;

    /// <summary>最大重试次数上限（0 表示不重试）</summary>
    public const int MaxRetryTimesUpper = 10;

    /// <summary>重试间隔下限（秒）</summary>
    public const int MinRetryIntervalSeconds = 1;

    /// <summary>重试间隔上限（秒）</summary>
    public const int MaxRetryIntervalSeconds = 3600;
}
