using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Application.Ports;

/// <summary>
/// 编排运行态持久化端口：状态迁移一律 CAS，租约过期时刻参与回收扫描。
/// 实现位于模块 Persistence，模块外只依赖本接口。
/// </summary>
public interface IAiWorkflowRunStore
{
    /// <summary>按主键读取运行记录；不存在返回 null。</summary>
    Task<SysAiWorkflowRun?> GetAsync(long runId, CancellationToken ct = default);

    /// <summary>按幂等键读取运行记录；不存在返回 null。</summary>
    Task<SysAiWorkflowRun?> GetByRunKeyAsync(string runKey, CancellationToken ct = default);

    /// <summary>
    /// 创建运行记录：主键由 <c>IIdGenerator</c> 预生成；<c>run_key</c> 唯一约束兜底重复提交。
    /// </summary>
    Task<SysAiWorkflowRun> CreateAsync(SysAiWorkflowRun run, CancellationToken ct = default);

    /// <summary>
    /// 开跑 CAS：<c>Pending → Running</c>，写入开始时刻与租约；返回 false 表示已被其他执行体接管。
    /// </summary>
    Task<bool> TryStartAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default);

    /// <summary>
    /// 恢复 CAS：<c>WaitingForUser → Running</c> 并刷新租约（单飞的第一道闸）。
    /// </summary>
    Task<bool> TryResumeAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default);

    /// <summary>
    /// 叫停 CAS：仅 <c>Running/WaitingForUser → Cancelled</c> 成功，释放租约并登记终态时刻与错误码；
    /// Pending 或已终态返回 false（不迁移、不改写）。
    /// </summary>
    Task<bool> TryCancelAsync(long runId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>
    /// 续租 CAS：仅当前租约值匹配且仍在 <c>Running</c> 时顺延，供检查点边界持续执行的长图使用。
    /// </summary>
    Task RenewLeaseAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default);

    /// <summary>
    /// 挂起收口：<c>Running → WaitingForUser</c>，释放租约并登记最近检查点与当前节点。
    /// </summary>
    Task<bool> SuspendAsync(long runId, string nodeId, long checkpointId, int usedNodes, int usedTokens,
        string? failedNodesJson, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>
    /// 终态收口：<c>Running/WaitingForUser → Succeeded/Failed/NeedsAttention/Cancelled</c>。
    /// </summary>
    Task<bool> CompleteAsync(long runId, string status, string? errorCode, string? errorMessage,
        int usedNodes, int usedTokens, string? failedNodesJson, DateTime finishedAtUtc,
        CancellationToken ct = default);

    /// <summary>会话时间线：按 session_id 倒序读取（交互链路「我的运行」）。</summary>
    Task<IReadOnlyList<SysAiWorkflowRun>> ListBySessionIdAsync(string sessionId, int limit,
        CancellationToken ct = default);

    /// <summary>
    /// 按智能体读取最近运行（管理端评测集来源轨迹与回放候选）：倒序、限量。
    /// </summary>
    Task<IReadOnlyList<SysAiWorkflowRun>> ListByAgentAsync(long agentId, int limit,
        CancellationToken ct = default);

    /// <summary>回收扫描：租约已过期的 Running 记录（供后台归位为 Pending Failed）。</summary>
    Task<IReadOnlyList<SysAiWorkflowRun>> ListExpiredRunningAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default);
}
