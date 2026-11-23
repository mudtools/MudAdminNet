namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 调度日志终态载荷：由执行器基类在任务结束时产出，持久化实现负责列宽截断与落库。
/// 时间统一为 UTC，耗时以毫秒计。
/// </summary>
public sealed record JobLogEntry(
    string JobName,
    string JobGroup,
    string ExecutorName,
    string? JobParams,
    string Status,
    string? Message,
    string? ExceptionInfo,
    DateTime StartTimeUtc,
    DateTime StopTimeUtc,
    long CostTimeMs);

/// <summary>
/// 调度日志写入端口：执行器基类只依赖本端口，不直接触达 ORM。
/// 落库失败由实现方记录日志并吞掉异常，不得影响任务结果。
/// </summary>
public interface IJobLogWriter
{
    Task WriteAsync(JobLogEntry entry, CancellationToken ct = default);
}
