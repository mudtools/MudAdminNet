using Mediator;

namespace MudAdmin.Api.Contracts.Events;

/// <summary>
/// 操作日志事件（对应源 @Log → LogAspect 环绕语义；响应完成后 Mediator Notification 异步落库 sys_oper_log）
/// </summary>
public sealed record OperLogEvent(
    string? Title,
    int BusinessType,
    string? Method,
    string? RequestMethod,
    int OperatorType,
    string? OperName,
    long? UserId,
    long? DeptId,
    string? DeptName,
    string? ClientKey,
    string? DeviceType,
    string? Browser,
    string? Os,
    string? OperUrl,
    string? OperIp,
    string? OperLocation,
    string? OperParam,
    string? JsonResult,
    int Status,
    string? ErrorMsg,
    DateTime? OperTime,
    long CostTime,
    string? Action = null,
    string? TargetType = null,
    string? TargetId = null,
    string? TraceId = null)
    : INotification;
