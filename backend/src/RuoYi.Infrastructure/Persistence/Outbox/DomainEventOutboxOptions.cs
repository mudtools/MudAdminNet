namespace RuoYi.Infrastructure.Persistence.Outbox;

/// <summary>
/// 发件箱选项（配置节 Outbox）：控制中继轮询、批量、租约与重试退避。
/// 立即派发路径不受 <see cref="RelayEnabled"/> 影响，仅中继后台服务受其开关。
/// </summary>
public sealed class DomainEventOutboxOptions
{
    /// <summary>是否启动后台中继（关闭后仅保留提交后立即派发与待派发行）</summary>
    public bool RelayEnabled { get; set; } = true;

    /// <summary>中继轮询间隔（秒）</summary>
    public int PollIntervalSeconds { get; set; } = 10;

    /// <summary>单轮最多处理行数</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>最大重试次数，超过后置为死信</summary>
    public int MaxRetryCount { get; set; } = 10;

    /// <summary>行级租约时长（秒），防止多实例并发派发同一行</summary>
    public int LeaseSeconds { get; set; } = 60;

    /// <summary>首次失败后的重试间隔（秒）</summary>
    public int InitialRetryDelaySeconds { get; set; } = 5;

    /// <summary>指数退避上限（秒）</summary>
    public int MaxRetryDelaySeconds { get; set; } = 300;

    /// <summary>已发布行保留天数（超期由中继清理）</summary>
    public int RetentionDays { get; set; } = 7;

    /// <summary>死信行保留天数（超期由中继清理，便于人工排查）</summary>
    public int DeadRetentionDays { get; set; } = 30;

    /// <summary>清理间隔（分钟）</summary>
    public int CleanupIntervalMinutes { get; set; } = 60;

    /// <summary>收件箱（Inbox）记录保留天数；必须不短于 Outbox 保留期 + 最大重试窗口</summary>
    public int InboxRetentionDays { get; set; } = 30;
}
