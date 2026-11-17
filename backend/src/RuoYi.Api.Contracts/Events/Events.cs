using Mediator;

namespace RuoYi.Api.Contracts.Events;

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
    long CostTime)
    : INotification;

/// <summary>
/// 登录日志事件（对应源登录成功/失败 → sys_login_info；登录策略发 LoginInfoEvent）
/// </summary>
public sealed record LoginInfoEvent(
    string? UserName,
    string? ClientKey,
    string? DeviceType,
    string? Ipaddr,
    string? LoginLocation,
    string? Browser,
    string? Os,
    string Status,
    string? Msg,
    DateTime? LoginTime)
    : INotification;

/// <summary>
/// 工作流流程事件（对应源 ProcessEvent，warm-flow 事件回写；过渡期跨栈经 HTTP 回调适配器）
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