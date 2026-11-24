namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>流程触发器视图对象（密钥不回显，仅给出是否已配置）</summary>
public class FlowTriggerVo
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>触发器编码</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>触发器名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>来源类型（WEBHOOK/TIMER/EVENT）</summary>
    public string SourceType { get; set; } = string.Empty;

    /// <summary>订阅事件名（EVENT）</summary>
    public string? EventKey { get; set; }

    /// <summary>过滤表达式</summary>
    public string? Filter { get; set; }

    /// <summary>流程定义 id</summary>
    public long DefinitionId { get; set; }

    /// <summary>流程编码</summary>
    public string? FlowCode { get; set; }

    /// <summary>流程名称</summary>
    public string? FlowName { get; set; }

    /// <summary>版本策略（latest/fixed）</summary>
    public string VersionPolicy { get; set; } = string.Empty;

    /// <summary>固定版本号</summary>
    public string? DefinitionVersion { get; set; }

    /// <summary>入参映射（JSON）</summary>
    public string? InputMapping { get; set; }

    /// <summary>幂等键模板</summary>
    public string? DedupeKey { get; set; }

    /// <summary>是否已配置 Webhook 密钥</summary>
    public bool HasWebhookSecret { get; set; }

    /// <summary>cron 表达式（TIMER）</summary>
    public string? TimerCron { get; set; }

    /// <summary>定时时区</summary>
    public string? TimerTimezone { get; set; }

    /// <summary>下次触发时间（UTC）</summary>
    public DateTime? NextFireAt { get; set; }

    /// <summary>是否启用（0停用 1启用）</summary>
    public int Enabled { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>流程触发器业务对象（筛选 + 新增/修改）</summary>
public class FlowTriggerBo
{
    /// <summary>主键id（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>触发器编码（全局唯一；Webhook 场景同时作为回调路径）</summary>
    public string? Code { get; set; }

    /// <summary>触发器名称</summary>
    public string? Name { get; set; }

    /// <summary>来源类型（WEBHOOK/TIMER/EVENT）</summary>
    public string? SourceType { get; set; }

    /// <summary>订阅事件名（EVENT 必填）</summary>
    public string? EventKey { get; set; }

    /// <summary>过滤表达式（空则不过滤）</summary>
    public string? Filter { get; set; }

    /// <summary>流程定义 id</summary>
    public long? DefinitionId { get; set; }

    /// <summary>版本策略（latest/fixed，默认 latest）</summary>
    public string? VersionPolicy { get; set; }

    /// <summary>固定版本号（fixed 必填）</summary>
    public string? DefinitionVersion { get; set; }

    /// <summary>入参映射（JSON 对象）</summary>
    public string? InputMapping { get; set; }

    /// <summary>幂等键模板</summary>
    public string? DedupeKey { get; set; }

    /// <summary>Webhook 签名密钥（编辑时留空表示保持原值）</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>cron 表达式（TIMER 必填）</summary>
    public string? TimerCron { get; set; }

    /// <summary>定时时区（IANA/Windows；空取 UTC）</summary>
    public string? TimerTimezone { get; set; }

    /// <summary>是否启用（0停用 1启用，默认启用）</summary>
    public int? Enabled { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>Webhook 受理结果（202 返回；重复请求给出已有记录）</summary>
public class FlowWebhookResultVo
{
    /// <summary>执行记录 id</summary>
    public long RecordId { get; set; }

    /// <summary>是否为重复请求（幂等键已存在，不重复发起）</summary>
    public bool Duplicate { get; set; }

    /// <summary>记录状态（PENDING/SUCCESS/IGNORED/FAILED）</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>已发起的流程实例 id（成功后返回）</summary>
    public long? InstanceId { get; set; }
}

/// <summary>流程触发器执行记录视图对象</summary>
public class FlowTriggerRecordVo
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>触发器 id</summary>
    public long TriggerId { get; set; }

    /// <summary>来源类型</summary>
    public string SourceType { get; set; } = string.Empty;

    /// <summary>幂等键</summary>
    public string DedupeKey { get; set; } = string.Empty;

    /// <summary>状态（PENDING/SUCCESS/FAILED/IGNORED）</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>发起的实例 id</summary>
    public long? InstanceId { get; set; }

    /// <summary>错误摘要</summary>
    public string? Error { get; set; }

    /// <summary>已重试次数</summary>
    public int RetryCount { get; set; }

    /// <summary>下次重试时间（UTC）</summary>
    public DateTime? NextRetryAt { get; set; }

    /// <summary>触发负载（截断展示由前端处理）</summary>
    public string? Payload { get; set; }

    /// <summary>创建时间</summary>
    public DateTime CreateTime { get; set; }
}
