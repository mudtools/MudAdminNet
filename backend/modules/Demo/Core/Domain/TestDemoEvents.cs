using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.Demo.Domain;

/// <summary>测试单表值变更（聚合内产生，提交后派发）</summary>
[EventType("Demo.TestDemoValueChanged.v1")]
public sealed record TestDemoValueChangedEvent(long Id, string? OldValue, string? NewValue) : DomainEvent;
