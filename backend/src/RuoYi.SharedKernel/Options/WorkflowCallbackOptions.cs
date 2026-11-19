namespace RuoYi.SharedKernel.Options;

/// <summary>
/// 工作流跨栈回调配置（过渡期 Java 侧车 ↔ .NET 互调，docs §5.6/R16）：
/// - <see cref="SidecarUrl"/>：.NET 流程状态变化时主动通知 Java 侧的地址（出站）；
/// - <see cref="Secret"/>：入站回调共享密钥（Header <c>X-RuoYi-Callback-Secret</c>）；
/// - 出站默认关闭，未配置时零开销。
/// </summary>
public sealed class WorkflowCallbackOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Workflow:Callback";

    /// <summary>是否启用出站通知</summary>
    public bool Enabled { get; set; }

    /// <summary>Java 侧接收地址（如 http://java-host:8080/workflow/callback/processEvent）</summary>
    public string? SidecarUrl { get; set; }

    /// <summary>出站超时（秒）</summary>
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>入站共享密钥（为空时拒绝一切入站回调，防伪造事件）</summary>
    public string? Secret { get; set; }

    /// <summary>幂等窗口（小时）：同一事件键在此窗口内只处理一次</summary>
    public int IdempotencyHours { get; set; } = 24;

    /// <summary>是否允许无密钥入站（仅开发/联调；生产必须关闭）</summary>
    public bool AllowAnonymous { get; set; }
}
