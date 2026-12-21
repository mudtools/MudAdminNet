namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 调度日志终态载荷：由执行器基类在任务结束时产出，持久化实现负责列宽截断与落库。
/// 时间统一为 UTC，耗时以毫秒计。
/// <para>
/// 末尾四个可选字段供 misfire 留痕使用（默认值保持执行终态语义）；
/// LogType 取值见 SharedKernel <see cref="MudAdmin.SharedKernel.Constants.JobLogTypes"/>。
/// </para>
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
    long CostTimeMs,
    string LogType = JobLogTypes.Execution,
    string? MisfireReasonCode = null,
    int? MisfireCount = null,
    DateTime? LastMisfireTime = null);

/// <summary>
/// 调度日志写入端口：执行器基类只依赖本端口，不直接触达 ORM。
/// 落库失败由实现方记录日志并吞掉异常，不得影响任务结果。
/// </summary>
public interface IJobLogWriter
{
    Task WriteAsync(JobLogEntry entry, CancellationToken ct = default);
}
