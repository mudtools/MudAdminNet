using Mediator;

namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 领域事件标记（对应 DDD 的 Domain Event）。
/// 直接实现 Mediator 的 <see cref="INotification"/>：领域层只依赖纯抽象包，
/// 聚合 raise 后无需适配器即可被事务提交后的分发器投递。
/// </summary>
public interface IDomainEvent : INotification
{
    /// <summary>发生时间（UTC）</summary>
    DateTime OccurredOn { get; }
}
