namespace MudAdmin.Api.Contracts.Messaging;

/// <summary>
/// 集成事件投递封包：直接取自发件箱行（不重新序列化），
/// 保证跨进程载荷与落库载荷逐字节一致。
/// </summary>
/// <param name="OutboxId">发件箱行主键：下游幂等键（至少一次投递，重复投递同 ID）</param>
/// <param name="EventName">集成事件主题名（<c>IIntegrationEvent.EventName</c>）</param>
/// <param name="EventType">事件稳定逻辑键（{Context}.{EventName}.v{SchemaVersion}，跨进程排障/多版本识别用）</param>
/// <param name="Payload">事件 JSON（与发件箱列同源）</param>
/// <param name="OccurredOn">事件发生时间（UTC）</param>
public sealed record IntegrationEventEnvelope(
    long OutboxId,
    string EventName,
    string EventType,
    string Payload,
    DateTime OccurredOn);

/// <summary>
/// 跨进程集成事件传输端口（适配器实现于 <c>Infrastructure/Messaging</c>，ArchTests 门禁约束归属）。
/// 派发顺序为"先进程内 Mediator 分发，再投递传输层"：传输层失败时发件箱行保持待派发并按退避重试，
/// 重试会重新执行进程内分发（由 Inbox 幂等去重兜底），因此实现方必须让异常向上抛出，不得静默吞掉。
/// 默认注册空实现（不投递）；接入真实 MQ/HTTP 时替换该注册即可，业务与发件箱代码无需改动。
/// </summary>
public interface IIntegrationEventTransport
{
    /// <summary>投递一条集成事件；至少一次语义，消费方按 <see cref="IntegrationEventEnvelope.OutboxId"/> 幂等</summary>
    Task PublishAsync(IntegrationEventEnvelope envelope, CancellationToken ct = default);
}
