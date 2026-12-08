namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>AI 会话清理结果。</summary>
public sealed record AiChatCleanupResult(int Sessions, int Turns);

/// <summary>
/// 监控日志清理端口：把分批删除、SQLite 参数上限规避与全表过滤细节收敛到 Persistence，
/// 调度适配器只负责保留期判断、触发与结果汇报。
/// </summary>
public interface IMonitorCleanupStore
{
    /// <summary>分批物理删除超期 sys_oper_log，返回删除总数。</summary>
    Task<int> PurgeOperLogsAsync(DateTime cutoff, int batchSize, CancellationToken ct = default);

    /// <summary>删除超期 sys_job_log，返回删除行数。</summary>
    Task<int> PurgeJobLogsAsync(DateTime cutoff, CancellationToken ct = default);

    /// <summary>分批物理删除超期 sys_login_info，返回删除总数。</summary>
    Task<int> PurgeLoginInfosAsync(DateTime cutoff, int batchSize, CancellationToken ct = default);

    /// <summary>分批删除超期 AI 会话（含逻辑删除行）及其轮次。</summary>
    Task<AiChatCleanupResult> PurgeAiChatSessionsAsync(DateTime cutoff, int batchSize,
        CancellationToken ct = default);

    /// <summary>分批物理删除已到期的 AI 长期记忆（含逻辑删除行），返回删除行数。</summary>
    Task<int> PurgeExpiredAiMemoriesAsync(DateTime nowUtc, int batchSize, CancellationToken ct = default);
}
