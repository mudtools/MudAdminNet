using MudAdmin.Domain.AI;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// Push 运行态存储端口：所有写操作均为条件更新（CAS），保证单飞幂等与终态收敛；
/// 读侧以库为准，内存信号不作为权威。
/// </summary>
public interface IAiPushTurnStore
{
    /// <summary>按主键查询运行态。</summary>
    Task<SysAiPushTurn?> FindByIdAsync(long id, CancellationToken ct = default);

    /// <summary>按运行标识查询（幂等键唯一）。</summary>
    Task<SysAiPushTurn?> FindByRunIdAsync(long runId, CancellationToken ct = default);

    /// <summary>登记一次运行（idle）；run_id 唯一冲突视为重复登记，返回 false 且不覆盖既有行。</summary>
    Task<bool> TryStartAsync(SysAiPushTurn row, CancellationToken ct = default);

    /// <summary>写入纠偏载荷：仅 planning/active 且尚未有未消费纠偏时成功（并发只生效一次）。</summary>
    Task<AiPushSignalOutcome> TryApplyPreemptAsync(long runId, string payloadJson, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>分级停止：仅 planning/active 可被置入 stopping（并发只生效一次）。</summary>
    Task<AiPushSignalOutcome> TryApplyStopAsync(long runId, string stopMode, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>规划 → 执行（进入第一个安全边界）。</summary>
    Task<bool> MarkActiveAsync(long runId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>消费纠偏：安全边界注入后清空待处理载荷。</summary>
    Task<bool> ClearPreemptAsync(long runId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>本轮收尾：任意非 idle 状态归 idle（保留行供归属查询，信号字段清空）。</summary>
    Task<bool> CompleteAsync(long runId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>续租（心跳）：仅 active/planning 可续，防止长任务被回收。</summary>
    Task<bool> RenewLeaseAsync(long runId, DateTime nowUtc, int leaseSeconds, CancellationToken ct = default);

    /// <summary>租约过期回收：非 idle 且租约到期的行归 idle（重启归位），返回受影响行数。</summary>
    Task<int> ReclaimExpiredLeasesAsync(DateTime nowUtc, int batchSize, CancellationToken ct = default);
}

/// <summary>信号下发结果：Applied=false 时携带失败原因码，Status 为当前权威状态。</summary>
public sealed record AiPushSignalOutcome(bool Applied, string Status, string? ErrorCode);
