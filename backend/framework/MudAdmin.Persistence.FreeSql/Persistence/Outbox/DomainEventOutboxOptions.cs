namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 发件箱选项（配置节 Outbox）：控制中继角色、轮询、批量、租约与重试退避。
/// 提交后立即派发路径不受 <see cref="Relay"/> 角色影响，仅中继后台服务受其控制。
/// </summary>
public sealed class DomainEventOutboxOptions
{
    /// <summary>中继角色（配置节 Outbox:Relay）：是否注册中继、按何种策略抢租约</summary>
    public OutboxRelayOptions Relay { get; set; } = new();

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

    /// <summary>
    /// 收件箱（Inbox）记录保留天数；实际清理时会取
    /// max(本值, max(RetentionDays, DeadRetentionDays) + 7)，避免死信可重放期间去重记录已过期。
    /// </summary>
    public int InboxRetentionDays { get; set; } = 30;

    /// <summary>提交后立即派发的单次超时（秒）；0 表示不限制。超时后行保持 pending 由中继重试</summary>
    public int ImmediateDispatchTimeoutSeconds { get; set; } = 30;

    /// <summary>中继逐行派发超时（秒）；0 表示不限制。防止单个卡死消费者阻塞整轮中继</summary>
    public int RowDispatchTimeoutSeconds { get; set; } = 60;

    /// <summary>清理时单批删除行数，避免一次性大删除长时间持锁</summary>
    public int CleanupBatchSize { get; set; } = 1000;
}
