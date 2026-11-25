using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 流程触发器（flow_trigger）：外部事件 / Webhook / 定时器发起流程的配置。
/// 一条触发器固定绑定一个流程定义（可按 latest 在触发时解析当前发布版本），
/// 入参经 <see cref="InputMapping"/> 映射为实例变量；幂等键由 <see cref="DedupeKey"/> 模板渲染，
/// 执行轨迹落 <see cref="FlowTriggerRecord"/>。
/// </summary>
public class FlowTrigger : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>触发器编码（全局唯一；Webhook 场景同时作为回调路径 token）</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>触发器名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>来源类型（见 <see cref="WorkflowTriggerSourceType"/>）</summary>
    public string SourceType { get; set; } = WorkflowTriggerSourceType.Webhook;

    /// <summary>订阅的事件名（source_type=EVENT 时必填，按发件箱 event_name 精确匹配）</summary>
    public string? EventKey { get; set; }

    /// <summary>过滤表达式（对事件/请求负载求值，空则不过滤）</summary>
    public string? Filter { get; set; }

    /// <summary>流程定义 id（version_policy=fixed 时即固定版本；latest 时用于取 flow_code）</summary>
    public long DefinitionId { get; set; }

    /// <summary>版本策略（latest/fixed，默认 latest）</summary>
    public string VersionPolicy { get; set; } = WorkflowTriggerVersionPolicy.Latest;

    /// <summary>固定版本号（version_policy=fixed 时必填，取值 flow_definition.version）</summary>
    public string? DefinitionVersion { get; set; }

    /// <summary>入参映射（JSON 对象：目标变量 = 负载路径模板，见应用层 InputMapping）</summary>
    public string? InputMapping { get; set; }

    /// <summary>幂等键模板（如 {{orderNo}}；为空时 Webhook/事件分别回落到 nonce/发件箱 id）</summary>
    public string? DedupeKey { get; set; }

    /// <summary>Webhook 签名密钥（HMAC-SHA256，source_type=WEBHOOK 时必填；加密存储）</summary>
    [EncryptField(Algorithm = EncryptAlgorithm.Aes)]
    public string? WebhookSecret { get; set; }

    /// <summary>定时表达式（Quartz cron，source_type=TIMER 时必填）</summary>
    public string? TimerCron { get; set; }

    /// <summary>定时时区（IANA/Windows 时区 id，空取服务器本地时区）</summary>
    public string? TimerTimezone { get; set; }

    /// <summary>下次触发时间（UTC；空表示需重新按 cron 计算）</summary>
    public DateTime? NextFireAt { get; set; }

    /// <summary>是否启用（0停用 1启用）</summary>
    public int Enabled { get; set; } = 1;

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>触发器来源类型</summary>
public static class WorkflowTriggerSourceType
{
    /// <summary>HTTP Webhook（HMAC 签名 + 时间戳窗口 + nonce 去重）</summary>
    public const string Webhook = "WEBHOOK";

    /// <summary>定时器（Quartz cron 扫描）</summary>
    public const string Timer = "TIMER";

    /// <summary>领域事件观察（按发件箱 event_name 匹配）</summary>
    public const string Event = "EVENT";

    /// <summary>全部类型</summary>
    public static readonly string[] All = [Webhook, Timer, Event];
}

/// <summary>触发器版本策略</summary>
public static class WorkflowTriggerVersionPolicy
{
    /// <summary>触发时解析为同 flow_code 的当前发布版本</summary>
    public const string Latest = "latest";

    /// <summary>固定到配置的流程定义版本</summary>
    public const string Fixed = "fixed";
}

/// <summary>
/// 触发器执行记录（flow_trigger_record）：一次触发一条，承载幂等键、发起结果与重试状态。
/// (trigger_id, dedupe_key) 唯一索引由 UniqueIndexInstaller 安装，重复触发直接收敛到已有记录。
/// </summary>
public class FlowTriggerRecord : EntityBase
{
    /// <summary>等待发起</summary>
    public const string StatusPending = "PENDING";

    /// <summary>发起成功</summary>
    public const string StatusSuccess = "SUCCESS";

    /// <summary>已忽略（被 filter/禁用/重复收敛）</summary>
    public const string StatusIgnored = "IGNORED";

    /// <summary>发起失败（按 next_retry_at 重试）</summary>
    public const string StatusFailed = "FAILED";

    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>触发器 id</summary>
    public long TriggerId { get; set; }

    /// <summary>来源类型快照（触发器被删除后记录仍可读）</summary>
    public string SourceType { get; set; } = string.Empty;

    /// <summary>幂等键（同触发器内唯一）</summary>
    public string DedupeKey { get; set; } = string.Empty;

    /// <summary>状态（见本类常量）</summary>
    public string Status { get; set; } = StatusPending;

    /// <summary>触发负载（事件 JSON / Webhook 请求体）</summary>
    public string? Payload { get; set; }

    /// <summary>发起的流程实例 id（成功后回填）</summary>
    public long? InstanceId { get; set; }

    /// <summary>最近一次错误</summary>
    public string? Error { get; set; }

    /// <summary>已重试次数</summary>
    public int RetryCount { get; set; }

    /// <summary>下次重试时间（UTC；空表示不再重试）</summary>
    public DateTime? NextRetryAt { get; set; }

    /// <summary>完整触发上下文 JSON（重试时恢复 nonce、请求头、事件元数据与映射变量）。</summary>
    public string? Context { get; set; }

    /// <summary>当前执行租约持有者。</summary>
    public string? LockOwner { get; set; }

    /// <summary>当前执行租约到期时间（UTC）。</summary>
    public DateTime? LockUntil { get; set; }

    /// <summary>最近一次执行开始时间（UTC）。</summary>
    public DateTime? LastAttemptAt { get; set; }

    /// <summary>创建时间（UTC）；由调用方按 TimeProvider 写入，领域实体不取当前时间。</summary>
    public DateTime CreateTime { get; set; }

    /// <summary>更新时间（UTC）；由调用方按 TimeProvider 写入。</summary>
    public DateTime UpdateTime { get; set; }
}

/// <summary>
/// EVENT 观察到触发器的持久化投递记录：唯一 (outbox_id, trigger_id) 防止重复入队，
/// 独立租约与重试保证原发件箱已清理后仍可恢复，执行结果与流程实例在同一事务提交。
/// </summary>
public class FlowTriggerDelivery : EntityBase
{
    /// <summary>待执行。</summary>
    public const string StatusPending = "PENDING";

    /// <summary>已执行（流程成功或被明确忽略）。</summary>
    public const string StatusSuccess = "SUCCESS";

    /// <summary>重试耗尽。</summary>
    public const string StatusFailed = "FAILED";

    /// <summary>主键 id。</summary>
    public long Id { get; set; }

    /// <summary>领域事件发件箱 id。</summary>
    public long OutboxId { get; set; }

    /// <summary>目标触发器 id。</summary>
    public long TriggerId { get; set; }

    /// <summary>事件名快照。</summary>
    public string EventName { get; set; } = string.Empty;

    /// <summary>事件类型快照。</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>事件完整载荷快照。</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>事件发生时间（UTC）。</summary>
    public DateTime OccurredAt { get; set; }

    /// <summary>渲染后的触发器幂等键。</summary>
    public string DedupeKey { get; set; } = string.Empty;

    /// <summary>状态。</summary>
    public string Status { get; set; } = StatusPending;

    /// <summary>关联执行记录 id。</summary>
    public long? RecordId { get; set; }

    /// <summary>已重试次数。</summary>
    public int RetryCount { get; set; }

    /// <summary>下次重试时间（UTC）。</summary>
    public DateTime? NextRetryAt { get; set; }

    /// <summary>执行租约持有者。</summary>
    public string? LockOwner { get; set; }

    /// <summary>执行租约到期时间（UTC）。</summary>
    public DateTime? LockUntil { get; set; }

    /// <summary>最近一次错误摘要。</summary>
    public string? LastError { get; set; }

    /// <summary>创建时间（UTC）；由调用方按 TimeProvider 写入，领域实体不取当前时间。</summary>
    public DateTime CreateTime { get; set; }

    /// <summary>更新时间（UTC）；由调用方按 TimeProvider 写入。</summary>
    public DateTime UpdateTime { get; set; }
}
