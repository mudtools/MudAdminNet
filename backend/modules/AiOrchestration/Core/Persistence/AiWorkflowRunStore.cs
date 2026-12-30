using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 编排运行态存储（sys_ai_workflow_run）：状态迁移一律条件更新，租约字段承担单飞与回收扫描。
/// </summary>
public sealed partial class AiWorkflowRunStore(
    IFreeSql fsql,
    IIdGenerator idGenerator,
    TimeProvider clock,
    ILogger<AiWorkflowRunStore> logger) : IAiWorkflowRunStore
{
    /// <inheritdoc />
    public async Task<SysAiWorkflowRun?> GetAsync(long runId, CancellationToken ct = default)
    {
        return await fsql.Select<SysAiWorkflowRun>().Where(run => run.Id == runId)
            .FirstAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SysAiWorkflowRun?> GetByRunKeyAsync(string runKey, CancellationToken ct = default)
    {
        return await fsql.Select<SysAiWorkflowRun>().Where(run => run.RunKey == runKey)
            .FirstAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SysAiWorkflowRun> CreateAsync(SysAiWorkflowRun run, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Id == 0)
        {
            run.Id = idGenerator.NextId();
        }

        run.CreateTime ??= clock.GetUtcNow().UtcDateTime;
        run.UpdateTime = clock.GetUtcNow().UtcDateTime;
        await fsql.Insert(run).ExecuteAffrowsAsync(ct).ConfigureAwait(false);
        return run;
    }

    /// <inheritdoc />
    public async Task<bool> TryStartAsync(long runId, DateTime nowUtc, TimeSpan lease,
        CancellationToken ct = default)
        => await TransitionAsync(runId, AiWorkflowRunStatuses.Pending, AiWorkflowRunStatuses.Running,
            nowUtc, lease, ct).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<bool> TryResumeAsync(long runId, DateTime nowUtc, TimeSpan lease,
        CancellationToken ct = default)
        => await TransitionAsync(runId, AiWorkflowRunStatuses.WaitingForUser, AiWorkflowRunStatuses.Running,
            nowUtc, lease, ct).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<bool> TryCancelAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
    {
        // 只允许 Running/WaitingForUser → Cancelled（状态机见 SysAiWorkflowRun.IsValidTransition）：
        // Pending 尚未开跑、以及各终态均不迁移，避免并发叫停重复落库。
        return await fsql.Update<SysAiWorkflowRun>()
            .Set(run => run.Status, AiWorkflowRunStatuses.Cancelled)
            .Set(run => run.ErrorCode, AiOrchestrationRunCodes.ExecutionCancelled)
            .Set(run => run.FinishedAt, nowUtc)
            .Set(run => run.LeaseExpireAt, null)
            .Set(run => run.UpdateTime, nowUtc)
            .Where(run => run.Id == runId
                          && (run.Status == AiWorkflowRunStatuses.Running
                              || run.Status == AiWorkflowRunStatuses.WaitingForUser))
            .ExecuteAffrowsAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task RenewLeaseAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default)
    {
        var current = await fsql.Select<SysAiWorkflowRun>()
            .Where(run => run.Id == runId && run.Status == AiWorkflowRunStatuses.Running)
            .FirstAsync(ct).ConfigureAwait(false);
        if (current is null)
        {
            return;
        }

        var renewedUntil = nowUtc.Add(lease);
        var affected = await fsql.Update<SysAiWorkflowRun>()
            .Set(run => run.LeaseExpireAt, renewedUntil)
            .Set(run => run.UpdateTime, nowUtc)
            .Where(run => run.Id == runId
                          && run.Status == AiWorkflowRunStatuses.Running
                          && run.LeaseExpireAt == current.LeaseExpireAt)
            .ExecuteAffrowsAsync(ct).ConfigureAwait(false);
        if (affected == 0)
        {
            Log.LogLeaseRenewConflict(logger, runId);
        }
    }

    /// <inheritdoc />
    public async Task<bool> SuspendAsync(long runId, string nodeId, long checkpointId, int usedNodes,
        int usedTokens, string? failedNodesJson, DateTime nowUtc, CancellationToken ct = default)
    {
        var clampedFailures = Clamp(failedNodesJson, SysAiWorkflowRun.FailedNodesMaxLength);
        return await fsql.Update<SysAiWorkflowRun>()
            .Set(run => run.Status, AiWorkflowRunStatuses.WaitingForUser)
            .Set(run => run.CurrentNodeId, nodeId)
            .Set(run => run.CheckpointId, checkpointId)
            .Set(run => run.UsedNodes, usedNodes)
            .Set(run => run.UsedTokens, usedTokens)
            .Set(run => run.FailedNodesJson, clampedFailures)
            .Set(run => run.LeaseExpireAt, null)
            .Set(run => run.UpdateTime, nowUtc)
            .Where(run => run.Id == runId && run.Status == AiWorkflowRunStatuses.Running)
            .ExecuteAffrowsAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> CompleteAsync(long runId, string status, string? errorCode,
        string? errorMessage, int usedNodes, int usedTokens, string? failedNodesJson, DateTime finishedAtUtc,
        CancellationToken ct = default)
    {
        var clampedFailures = Clamp(failedNodesJson, SysAiWorkflowRun.FailedNodesMaxLength);
        var message = Clamp(errorMessage, SysAiWorkflowRun.ErrorMessageMaxLength);
        return await fsql.Update<SysAiWorkflowRun>()
            .Set(run => run.Status, status)
            .Set(run => run.ErrorCode, errorCode)
            .Set(run => run.ErrorMessage, message)
            .Set(run => run.UsedNodes, usedNodes)
            .Set(run => run.UsedTokens, usedTokens)
            .Set(run => run.FailedNodesJson, clampedFailures)
            .Set(run => run.FinishedAt, finishedAtUtc)
            .Set(run => run.LeaseExpireAt, null)
            .Set(run => run.UpdateTime, finishedAtUtc)
            .Where(run => run.Id == runId
                          && (run.Status == AiWorkflowRunStatuses.Running
                              || run.Status == AiWorkflowRunStatuses.WaitingForUser))
            .ExecuteAffrowsAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SysAiWorkflowRun>> ListBySessionIdAsync(string sessionId, int limit,
        CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiWorkflowRun>()
            .Where(run => run.SessionId == sessionId)
            .OrderByDescending(run => run.CreateTime)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct).ConfigureAwait(false);
        return rows;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SysAiWorkflowRun>> ListByAgentAsync(long agentId, int limit,
        CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiWorkflowRun>()
            .Where(run => run.AgentId == agentId)
            .OrderByDescending(run => run.CreateTime)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct).ConfigureAwait(false);
        return rows;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SysAiWorkflowRun>> ListExpiredRunningAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiWorkflowRun>()
            .Where(run => run.Status == AiWorkflowRunStatuses.Running
                          && run.LeaseExpireAt != null && run.LeaseExpireAt < nowUtc)
            .OrderBy(run => run.LeaseExpireAt)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct).ConfigureAwait(false);
        return rows;
    }

    private async Task<bool> TransitionAsync(long runId, string from, string to, DateTime nowUtc,
        TimeSpan lease, CancellationToken ct = default)
    {
        if (!SysAiWorkflowRun.IsValidTransition(from, to))
        {
            throw new InvalidOperationException($"非法的编排运行状态迁移：{from} → {to}");
        }

        return await fsql.Update<SysAiWorkflowRun>()
            .Set(run => run.Status, to)
            .Set(run => run.StartedAt, nowUtc)
            .Set(run => run.LeaseExpireAt, nowUtc.Add(lease))
            .Set(run => run.UpdateTime, nowUtc)
            .Where(run => run.Id == runId && run.Status == from)
            .ExecuteAffrowsAsync(ct).ConfigureAwait(false) > 0;
    }

    private static string? Clamp(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "编排运行租约续期冲突（执行体已被接管或已收口）：runId={RunId}")]
        public static partial void LogLeaseRenewConflict(ILogger logger, long runId);
    }
}
