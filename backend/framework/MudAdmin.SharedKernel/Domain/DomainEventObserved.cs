using Mediator;

namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 通用领域事件观察通知：发件箱每派发一条领域事件后额外广播一次。
/// 供无法按具体事件类型静态订阅的消费者（如工作流 EVENT 触发器按事件名/负载匹配）使用。
/// 刻意不实现 <see cref="IDomainEvent"/>：观察通知自身不再入发件箱，避免递归投递；
/// 需要可靠恢复的消费者应先按 OutboxId 幂等持久化投递快照，再由独立扫描执行。
/// </summary>
/// <param name="OutboxId">原领域事件的发件箱行 id（消费者据此做幂等去重）</param>
/// <param name="EventName">事件短类型名（按名匹配订阅，取已解析事件的 CLR 类型名）</param>
/// <param name="EventType">事件稳定逻辑键（发件箱 event_type，{Context}.{EventName}.v{SchemaVersion}）</param>
/// <param name="Payload">事件 JSON（与发件箱存根一致）</param>
/// <param name="OccurredAt">事件发生时间（UTC）</param>
public sealed record DomainEventObserved(
    long OutboxId,
    string EventName,
    string EventType,
    string Payload,
    DateTime OccurredAt) : INotification;
