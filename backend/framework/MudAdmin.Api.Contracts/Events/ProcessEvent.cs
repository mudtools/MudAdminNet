using Mediator;

namespace MudAdmin.Api.Contracts.Events;

/// <summary>
/// 工作流流程事件（对应源 ProcessEvent，warm-flow 事件回写）
/// </summary>
public sealed record ProcessEvent(
    long InstanceId,
    string FlowCode,
    string NodeCode,
    string FlowStatus,
    string? Message,
    long? CreateBy,
    DateTime? CreateTime)
    : INotification;
