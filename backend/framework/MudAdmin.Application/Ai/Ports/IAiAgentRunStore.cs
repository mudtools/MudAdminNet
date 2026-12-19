using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 一条待运行记录的入队参数（执行器幂等写入；<paramref name="RunKey"/> 冲突即视为重复投递）。
/// </summary>
public sealed record AiAgentRunCreate(
    string RunKey,
    long JobId,
    string JobName,
    long OwnerUserId,
    string RunIdentity,
    long ExecutedUserId,
    string SessionId,
    long? AgentId,
    int MaxTurns,
    int BudgetTokens,
    DateTime NowUtc);

/// <summary>
/// 运行记录快照（读侧最小完整集合；状态/预算/租约口径与实体一致）。
/// </summary>
public sealed record AiAgentRunSnapshot(
    long Id,
    string RunKey,
    long JobId,
    long OwnerUserId,
    string RunIdentity,
    long ExecutedUserId,
    string SessionId,
    long? AgentId,
    long? AgentVersionId,
    string Status,
    int Attempts,
    int MaxTurns,
    int UsedTurns,
    int BudgetTokens,
    int UsedTokens,
    DateTime? LeaseExpireAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string? ErrorCode,
    string? ErrorMessage,
    string? ResultSummary,
    string DeliveryStatus,
    DateTime CreateTime);

/// <summary>
/// AI 自动运行记录存储端口（docs/PRD/AI智能体自动任务运行时方案.md）：
/// 全部状态迁移走条件更新（CAS），保证多实例 single-flight 与终态不可逆。
/// <para>
/// 读方法不叠加数据权限：运行记录按 <c>owner_user_id</c> 显式过滤，列表查询由用例注入可见范围。
/// </para>
/// </summary>
public interface IAiAgentRunStore
{
    /// <summary>按主键读取（不存在返回 null）</summary>
    Task<AiAgentRunSnapshot?> FindByIdAsync(long id, CancellationToken ct = default);

    /// <summary>按幂等键读取（不存在返回 null）；重复投递归并判据</summary>
    Task<AiAgentRunSnapshot?> FindByRunKeyAsync(string runKey, CancellationToken ct = default);

    /// <summary>详情快照（含任务名、执行身份与结果摘要）；不存在返回 null</summary>
    Task<AiAgentRunDetails?> GetDetailsAsync(long id, CancellationToken ct = default);

    /// <summary>
    /// 幂等写入一条 Pending：<paramref name="create"/>.RunKey 唯一冲突时返回 false（不抛异常、不覆盖既有行），
    /// 并发触发只有一个实例能成功。
    /// </summary>
    Task<bool> TryInsertPendingAsync(AiAgentRunCreate create, CancellationToken ct = default);

    /// <summary>
    /// 领取一批超过拾取延迟的 Pending（条件更新 Pending→Running + 租约 + attempts+1 + startedAt），
    /// 返回本次真正领取到的记录；多实例并发只有一个能领到同一行。
    /// </summary>
    Task<IReadOnlyList<AiAgentRunSnapshot>> TakePendingAsync(DateTime nowUtc, int pickupDelaySeconds,
        int leaseSeconds, int limit, CancellationToken ct = default);

    /// <summary>
    /// 续租：仅当仍为 Running、<paramref name="attempts"/> 与本次领取时一致且租约尚未过期时顺延；
    /// 返回是否成功（失败即应停止后续工具调用，避免旧实例在租约被回收后继续写入）。
    /// </summary>
    Task<bool> RenewLeaseAsync(long id, int attempts, DateTime nowUtc, int leaseSeconds,
        CancellationToken ct = default);

    /// <summary>
    /// 列出已过期租约的运行行（<c>Running 且 LeaseExpireAt &lt;= nowUtc</c>），按主键升序，最多 <paramref name="limit"/> 条。
    /// 「是否可重试」取决于各任务自己的 <c>job_params.retryOnFailure</c>，因此由调用方逐行裁决后再回收。
    /// </summary>
    Task<IReadOnlyList<AiAgentRunSnapshot>> ListExpiredLeasesAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default);

    /// <summary>
    /// 回收单条超时租约：仅当仍为 Running 且租约确已过期（<c>LeaseExpireAt &lt;= nowUtc</c>）时生效；
    /// 按 retryOnFailure 回到 Pending（可重试且未超上限）或转 Failed，返回是否迁移成功。
    /// 进程重启后据此避免永久残留 Running。
    /// </summary>
    Task<bool> ReclaimExpiredLeaseAsync(long id, bool retryOnFailure, int maxAttempts, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// 更新本轮消耗（工具调用次数 / token）并回填实际使用的智能体发布版本；仅 Running 生效，终态不受影响。
    /// <paramref name="toolCalls"/> 非空时同步写入轨迹 JSON（详情页「轨迹」区数据源）。
    /// </summary>
    Task<bool> UpdateProgressAsync(long id, int usedTurns, int usedTokens, DateTime nowUtc,
        long? agentVersionId = null, IReadOnlyList<AiToolCallTrace>? toolCalls = null,
        CancellationToken ct = default);

    /// <summary>写入终态（Succeeded/Failed/NeedsAttention/Cancelled）与结果摘要、错误信息</summary>
    Task<bool> SetFinishedAsync(long id, string status, string? errorCode, string? errorMessage,
        string? resultSummary, DateTime finishedAt, CancellationToken ct = default);

    /// <summary>回写结果投递状态；投递失败不改运行终态</summary>
    Task<bool> MarkDeliveryAsync(long id, string deliveryStatus, CancellationToken ct = default);

    /// <summary>取消运行：仅 Pending / Running 可取消，返回是否迁移成功</summary>
    Task<bool> CancelAsync(long id, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>物理删除运行记录（长期审计靠轮次与操作日志）</summary>
    Task<bool> DeleteAsync(long id, CancellationToken ct = default);

    /// <summary>
    /// 保留期清理：分批物理删除已终态且结束时刻早于 <paramref name="cutoffUtc"/> 的运行记录，
    /// 返回本批删除条数；调用方循环直到返回 0。仅终态可删，运行中记录永不被清。
    /// </summary>
    Task<int> PurgeExpiredTerminalAsync(DateTime cutoffUtc, int batchSize, CancellationToken ct = default);

    /// <summary>分页列表（可按任务 / 状态 / 归属人 / 创建时间半开区间筛选；关联任务名一并返回）</summary>
    Task<PageResult<AiAgentRunListItem>> ListAsync(AiAgentRunListFilter filter, CancellationToken ct = default);
}
