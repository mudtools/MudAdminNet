namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 工作流集成配置（Webhook 校验窗口与限流）。
/// <para>
/// 出站白名单与历史保留期<b>不在</b>本节：白名单统一由 <c>Outbound:Workflow</c> 表达，
/// 保留期统一由 <c>Retention:Workflow*</c> 表达，避免"同一语义两处定义"。
/// </para>
/// </summary>
public sealed class WorkflowIntegrationOptions
{
    /// <summary>Webhook 时间戳允许偏差（秒）。</summary>
    public int WebhookMaxSkewSeconds { get; set; } = 300;

    /// <summary>单个 Webhook 触发器每分钟请求数上限；非正数表示不限流。</summary>
    public int WebhookRateLimitPerMinute { get; set; } = 60;
}
