namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 日志仓储端口（对应源 SysOperLogMapper / SysLoginInfoMapper 的删除与清空）：
/// 操作日志与登录日志的写入由通知消费者负责（Infrastructure.Notifications），此处只承载运维清理。
/// </summary>
public interface ISysLogRepository
{
    /// <summary>批量删除操作日志</summary>
    Task<int> DeleteOperLogsAsync(IReadOnlyCollection<long> operIds, CancellationToken ct = default);

    /// <summary>清空操作日志</summary>
    Task<int> CleanOperLogsAsync(CancellationToken ct = default);

    /// <summary>批量删除登录日志</summary>
    Task<int> DeleteLoginInfosAsync(IReadOnlyCollection<long> infoIds, CancellationToken ct = default);

    /// <summary>清空登录日志</summary>
    Task<int> CleanLoginInfosAsync(CancellationToken ct = default);

    /// <summary>批量删除调度执行日志</summary>
    Task<int> DeleteJobLogsAsync(IReadOnlyCollection<long> jobLogIds, CancellationToken ct = default);

    /// <summary>清空调度执行日志</summary>
    Task<int> CleanJobLogsAsync(CancellationToken ct = default);
}
