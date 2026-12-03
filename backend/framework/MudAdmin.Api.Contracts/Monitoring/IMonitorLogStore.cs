using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Api.Contracts.Monitoring;

/// <summary>
/// 系统日志落库端口：操作日志、登录日志、调度日志三条写路径统一收敛到持久化侧，
/// Platform 消费者只负责归属地补全与失败降级，不再直接持有 ORM 或系统表 schema。
/// 实现方保留列宽截断规则；写入异常向调用方抛出，由消费者按原语义降级。
/// </summary>
public interface IMonitorLogStore
{
    /// <summary>写入操作日志（sys_oper_log）。</summary>
    Task WriteOperLogAsync(OperLogEvent entry, string? operLocation, CancellationToken ct = default);

    /// <summary>写入登录日志（sys_login_info）。</summary>
    Task WriteLoginInfoAsync(LoginInfoEvent entry, string? loginLocation, CancellationToken ct = default);

    /// <summary>写入调度日志（sys_job_log）。</summary>
    Task WriteJobLogAsync(JobLogEntry entry, CancellationToken ct = default);
}
