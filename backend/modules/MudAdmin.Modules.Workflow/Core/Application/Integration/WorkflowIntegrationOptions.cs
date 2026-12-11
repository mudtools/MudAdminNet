namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>工作流集成配置（Webhook、连接器出站与历史数据保留）。</summary>
public sealed class WorkflowIntegrationOptions
{
    public const int MinRetentionDays = 1;
    public const int MaxRetentionDays = 3650;

    /// <summary>连接器允许访问的域名；空表示仅执行公网地址校验。</summary>
    public string[] AllowedHosts { get; set; } = [];

    /// <summary>Webhook 时间戳允许偏差（秒）。</summary>
    public int WebhookMaxSkewSeconds { get; set; } = 300;

    /// <summary>单个 Webhook 触发器每分钟请求数上限；非正数表示不限流。</summary>
    public int WebhookRateLimitPerMinute { get; set; } = 60;

    /// <summary>触发器执行记录与 EVENT 投递快照保留天数。</summary>
    public int TriggerRecordRetentionDays { get; set; } = 90;

    /// <summary>已完成事件等待记录保留天数。</summary>
    public int EventWaitRetentionDays { get; set; } = 30;

    public void ValidateRetentionDays()
    {
        if (TriggerRecordRetentionDays is < MinRetentionDays or > MaxRetentionDays)
        {
            throw new InvalidOperationException(
                $"Workflow:Integration:TriggerRecordRetentionDays 必须为 {MinRetentionDays}~{MaxRetentionDays}");
        }
        if (EventWaitRetentionDays is < MinRetentionDays or > MaxRetentionDays)
        {
            throw new InvalidOperationException(
                $"Workflow:Integration:EventWaitRetentionDays 必须为 {MinRetentionDays}~{MaxRetentionDays}");
        }
    }
}
