namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 聚合根标记：仓储端口、工作单元追踪、一致性边界的识别点。
/// 实现方必须同时继承 <see cref="EntityBase"/>（提供事件收集能力）。
/// </summary>
public interface IAggregateRoot : IHasDomainEvents;
