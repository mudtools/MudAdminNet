using RuoYi.Domain.Common;

namespace RuoYi.Domain.Demo;

/// <summary>测试单表值变更（聚合内产生，提交后派发）</summary>
public sealed record TestDemoValueChangedEvent(long Id, string? OldValue, string? NewValue) : DomainEvent;
