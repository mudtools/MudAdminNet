namespace RuoYi.Api.Contracts.Events;

/// <summary>跨栈回调请求头（入站校验密钥 / 出站幂等事件键）</summary>
public static class WorkflowCallbackHeaders
{
    /// <summary>共享密钥头（入站回调校验）</summary>
    public const string Secret = "X-RuoYi-Callback-Secret";

    /// <summary>幂等事件键（出站携带，Java 侧去重）</summary>
    public const string EventKey = "X-RuoYi-Event-Key";
}

/// <summary>
/// 流程事件快照（对应源 ProcessEvent 载荷，跨栈回调用；与 RuoYi.Api.Contracts.Events.ProcessEvent 同字段）。
/// </summary>
public sealed record ProcessEventSnapshot(
    long InstanceId,
    string FlowCode,
    string? NodeCode,
    string FlowStatus,
    string? Message,
    long? CreateBy,
    DateTime? OccurredAt);

/// <summary>
/// 流程事件对外发布端口（过渡期跨栈回调适配器，docs §5.6/R16）：
/// .NET 侧流程状态变化时通知仍在 Java 侧的业务/流程（HTTP POST，携带事件键做幂等）。
/// 未启用（默认）时为零开销空实现；实现方必须吞掉投递异常，避免影响本地事务。
/// </summary>
public interface IProcessEventPublisher
{
    /// <summary>发布流程状态变化（实现方保证幂等键稳定、异常不外抛）</summary>
    Task PublishAsync(ProcessEventSnapshot snapshot, CancellationToken ct = default);
}
