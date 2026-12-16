using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 自动运行记录存储（docs/PRD/AI智能体自动任务运行时方案.md）：
/// 状态迁移一律走条件更新（CAS），保证多实例 single-flight 与终态不可逆。
/// <para>
/// 幂等入队依赖唯一索引 <c>uk_ai_agent_run_run_key</c>：并发触发只有一个实例能插入成功，
/// 其余按唯一冲突归并为重复投递（返回 false），绝不覆盖既有行。
/// </para>
/// </summary>
public sealed class AiAgentRunStore(IFreeSql fsql) : IAiAgentRunStore
{
    /// <summary>列表单页上限（防止一次拉全表）</summary>
    private const int MaxPageSize = 200;

    /// <summary>一次领取条数上限（与运行时并发度一致，避免单次取回过多）</summary>
    private const int MaxTakeCount = 16;

    /// <inheritdoc />
    public async Task<AiAgentRunSnapshot?> FindByIdAsync(long id, CancellationToken ct = default)
    {
        var row = await fsql.Select<SysAiAgentRun>().Where(a => a.Id == id).FirstAsync(ct);
        return row is null ? null : Map(row);
    }

    /// <inheritdoc />
    public async Task<AiAgentRunSnapshot?> FindByRunKeyAsync(string runKey, CancellationToken ct = default)
    {
        var row = await fsql.Select<SysAiAgentRun>().Where(a => a.RunKey == runKey).FirstAsync(ct);
        return row is null ? null : Map(row);
    }

    /// <inheritdoc />
    public async Task<AiAgentRunDetails?> GetDetailsAsync(long id, CancellationToken ct = default)
    {
        var row = await fsql.Select<SysAiAgentRun>().Where(a => a.Id == id).FirstAsync(ct);
        if (row is null)
        {
            return null;
        }

        var jobName = await fsql.Select<SysJob>().Where(j => j.JobId == row.JobId)
            .ToListAsync(j => j.JobName, ct);
        var snapshot = Map(row);
        return new AiAgentRunDetails(snapshot.Id, snapshot.RunKey, snapshot.JobId,
            jobName.FirstOrDefault() ?? string.Empty, snapshot.Status, snapshot.RunIdentity, snapshot.OwnerUserId,
            snapshot.ExecutedUserId, snapshot.SessionId, snapshot.AgentId, snapshot.AgentVersionId,
            snapshot.Attempts, snapshot.UsedTurns, snapshot.MaxTurns, snapshot.UsedTokens, snapshot.BudgetTokens,
            snapshot.ErrorCode, snapshot.ErrorMessage, snapshot.ResultSummary, snapshot.StartedAt, snapshot.FinishedAt,
            snapshot.DeliveryStatus, snapshot.CreateTime, ParseToolCalls(row.ToolCallsJson));
    }

    /// <inheritdoc />
    public async Task<bool> TryInsertPendingAsync(AiAgentRunCreate create, CancellationToken ct = default)
    {
        // 先查后插把绝大多数重复投递挡在异常之前；并发窗口由唯一索引兜底
        var exists = await fsql.Select<SysAiAgentRun>()
            .Where(a => a.RunKey == create.RunKey)
            .AnyAsync(ct);
        if (exists)
        {
            return false;
        }

        try
        {
            await fsql.Insert(new SysAiAgentRun
            {
                RunKey = create.RunKey,
                JobId = create.JobId,
                OwnerUserId = create.OwnerUserId,
                RunIdentity = create.RunIdentity,
                ExecutedUserId = create.ExecutedUserId,
                SessionId = create.SessionId,
                AgentId = create.AgentId,
                Status = SysAiAgentRun.StatusPending,
                Attempts = 0,
                MaxTurns = Math.Max(1, create.MaxTurns),
                BudgetTokens = Math.Max(0, create.BudgetTokens),
                UsedTurns = 0,
                UsedTokens = 0,
                DeliveryStatus = SysAiAgentRun.DeliveryPending
            }).ExecuteAffrowsAsync(ct);
            return true;
        }
        catch (Exception ex) when (IsUniqueConflict(ex))
        {
            // 唯一约束冲突等价于「已有一行同键记录」：归并为重复投递
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiAgentRunSnapshot>> TakePendingAsync(DateTime nowUtc,
        int pickupDelaySeconds, int leaseSeconds, int limit, CancellationToken ct = default)
    {
        var readyBefore = nowUtc.AddSeconds(-Math.Max(0, pickupDelaySeconds));
        var take = Math.Clamp(limit, 1, MaxTakeCount);
        var leaseUntil = nowUtc.AddSeconds(Math.Max(1, leaseSeconds));

        var ids = await fsql.Select<SysAiAgentRun>()
            .Where(a => a.Status == SysAiAgentRun.StatusPending && a.CreateTime <= readyBefore)
            .OrderBy(a => a.CreateTime)
            .Limit(take)
            .ToListAsync(a => a.Id, ct);
        if (ids.Count == 0)
        {
            return [];
        }

        var claimed = new List<AiAgentRunSnapshot>();
        foreach (var id in ids)
        {
            // CAS：只有仍处于 Pending 的行能被本实例领到
            var rows = await fsql.Update<SysAiAgentRun>()
                .Where(a => a.Id == id && a.Status == SysAiAgentRun.StatusPending)
                .Set(a => a.Status, SysAiAgentRun.StatusRunning)
                .Set(a => a.Attempts + 1)
                .Set(a => a.LeaseExpireAt, leaseUntil)
                .Set(a => a.StartedAt, nowUtc)
                .Set(a => a.UpdateTime, nowUtc)
                .ExecuteAffrowsAsync(ct);
            if (rows > 0)
            {
                var snapshot = await FindByIdAsync(id, ct);
                if (snapshot is not null)
                {
                    claimed.Add(snapshot);
                }
            }
        }

        return claimed;
    }

    /// <inheritdoc />
    public async Task<bool> RenewLeaseAsync(long id, DateTime nowUtc, int leaseSeconds,
        CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiAgentRun>()
            .Where(a => a.Id == id && a.Status == SysAiAgentRun.StatusRunning)
            .Set(a => a.LeaseExpireAt, nowUtc.AddSeconds(Math.Max(1, leaseSeconds)))
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiAgentRunSnapshot>> ListExpiredLeasesAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default)
    {
        var ids = await fsql.Select<SysAiAgentRun>()
            .Where(a => a.Status == SysAiAgentRun.StatusRunning && a.LeaseExpireAt != null
                        && a.LeaseExpireAt <= nowUtc)
            .OrderBy(a => a.Id)
            .Limit(Math.Clamp(limit, 1, MaxTakeCount))
            .ToListAsync(a => a.Id, ct);
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = new List<AiAgentRunSnapshot>(ids.Count);
        foreach (var id in ids)
        {
            var snapshot = await FindByIdAsync(id, ct);
            if (snapshot?.Status == SysAiAgentRun.StatusRunning)
            {
                rows.Add(snapshot);
            }
        }

        return rows;
    }

    /// <inheritdoc />
    public async Task<bool> ReclaimExpiredLeaseAsync(long id, bool retryOnFailure, int maxAttempts,
        DateTime nowUtc, CancellationToken ct = default)
    {
        var current = await FindByIdAsync(id, ct);
        if (current is null || current.Status != SysAiAgentRun.StatusRunning)
        {
            return false;
        }

        var canRetry = retryOnFailure && current.Attempts < Math.Max(1, maxAttempts);
        var target = canRetry ? SysAiAgentRun.StatusPending : SysAiAgentRun.StatusFailed;
        var rows = await fsql.Update<SysAiAgentRun>()
            .Where(a => a.Id == id && a.Status == SysAiAgentRun.StatusRunning)
            .Set(a => a.Status, target)
            .Set(a => a.LeaseExpireAt, (DateTime?)null)
            .Set(a => a.FinishedAt, canRetry ? (DateTime?)null : nowUtc)
            .Set(a => a.ErrorCode, (string?)(canRetry ? null : AiAgentRunErrorCodes.Interrupted))
            .Set(a => a.ErrorMessage, (string?)(canRetry ? null : "运行实例掉线，租约超时被回收"))
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<bool> UpdateProgressAsync(long id, int usedTurns, int usedTokens, DateTime nowUtc,
        long? agentVersionId = null, IReadOnlyList<AiToolCallTrace>? toolCalls = null,
        CancellationToken ct = default)
    {
        var update = fsql.Update<SysAiAgentRun>()
            .Where(a => a.Id == id && a.Status == SysAiAgentRun.StatusRunning)
            .Set(a => a.UsedTurns, Math.Max(0, usedTurns))
            .Set(a => a.UsedTokens, Math.Max(0, usedTokens))
            .Set(a => a.UpdateTime, nowUtc);
        if (agentVersionId is not null)
        {
            update = update.Set(a => a.AgentVersionId, agentVersionId.Value);
        }

        if (toolCalls is { Count: > 0 })
        {
            update = update.Set(a => a.ToolCallsJson,
                JsonSerializer.Serialize(toolCalls, JsonDefaults.Storage));
        }

        return await update.ExecuteAffrowsAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> SetFinishedAsync(long id, string status, string? errorCode,
        string? errorMessage, string? resultSummary, DateTime finishedAt, CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiAgentRun>()
            .Where(a => a.Id == id
                        && (a.Status == SysAiAgentRun.StatusPending
                            || a.Status == SysAiAgentRun.StatusRunning))
            .Set(a => a.Status, status)
            .Set(a => a.ErrorCode, errorCode)
            .Set(a => a.ErrorMessage, Truncate(errorMessage, SysAiAgentRun.ErrorMessageMaxLength))
            .Set(a => a.ResultSummary, Truncate(resultSummary, SysAiAgentRun.ResultSummaryMaxLength))
            .Set(a => a.FinishedAt, finishedAt)
            .Set(a => a.LeaseExpireAt, (DateTime?)null)
            .Set(a => a.UpdateTime, finishedAt)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<bool> MarkDeliveryAsync(long id, string deliveryStatus, CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiAgentRun>()
            .Where(a => a.Id == id)
            .Set(a => a.DeliveryStatus, deliveryStatus)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<bool> CancelAsync(long id, DateTime nowUtc, CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiAgentRun>()
            .Where(a => a.Id == id
                        && (a.Status == SysAiAgentRun.StatusPending
                            || a.Status == SysAiAgentRun.StatusRunning))
            .Set(a => a.Status, SysAiAgentRun.StatusCancelled)
            .Set(a => a.FinishedAt, nowUtc)
            .Set(a => a.LeaseExpireAt, (DateTime?)null)
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var rows = await fsql.Delete<SysAiAgentRun>()
            .Where(a => a.Id == id)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<int> PurgeExpiredTerminalAsync(DateTime cutoffUtc, int batchSize,
        CancellationToken ct = default)
    {
        var limit = Math.Clamp(batchSize, 1, 500);
        var ids = await fsql.Select<SysAiAgentRun>()
            .Where(a => SysAiAgentRun.TerminalStatuses.Contains(a.Status)
                        && a.FinishedAt != null && a.FinishedAt < cutoffUtc)
            .Limit(limit)
            .ToListAsync(a => a.Id, ct);
        if (ids.Count == 0)
        {
            return 0;
        }

        return await fsql.Delete<SysAiAgentRun>()
            .Where(a => ids.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    /// <inheritdoc />
    public async Task<PageResult<AiAgentRunListItem>> ListAsync(AiAgentRunListFilter filter,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, filter.PageNum);
        var size = Math.Clamp(filter.PageSize, 1, MaxPageSize);

        var query = ApplyFilter(fsql.Select<SysAiAgentRun>(), filter);
        var total = await query.CountAsync(ct);
        if (total == 0)
        {
            return PageResult.Build<AiAgentRunListItem>();
        }

        // 主键分页后再补任务名：避免跨方言 join 差异，也避免大结果集下 order/join 相互影响
        var rows = await query
            .OrderByDescending(a => a.CreateTime)
            .Page(page, size)
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return PageResult.Build<AiAgentRunListItem>();
        }

        var jobIds = rows.Select(static row => row.JobId).Distinct().ToArray();
        var jobNames = await fsql.Select<SysJob>()
            .Where(j => jobIds.Contains(j.JobId))
            .ToListAsync(j => new { j.JobId, j.JobName }, ct);
        var nameOf = jobNames.ToDictionary(item => item.JobId, item => item.JobName ?? string.Empty);

        var items = rows.Select(row => new AiAgentRunListItem(
            row.Id, row.RunKey, row.JobId, nameOf.GetValueOrDefault(row.JobId) ?? string.Empty, row.Status,
            row.RunIdentity, row.OwnerUserId, row.Attempts, row.UsedTurns, row.MaxTurns,
            row.UsedTokens, row.BudgetTokens, row.ErrorCode, row.StartedAt, row.FinishedAt,
            row.DeliveryStatus, row.CreateTime ?? default)).ToArray();

        return PageResult.Build(items, total);
    }

    private static ISelect<SysAiAgentRun> ApplyFilter(ISelect<SysAiAgentRun> query, AiAgentRunListFilter filter)
    {
        if (filter.JobId is { } jobId)
        {
            query = query.Where(a => a.JobId == jobId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var status = filter.Status;
            query = query.Where(a => a.Status == status);
        }

        if (filter.OwnerUserId is { } ownerUserId)
        {
            query = query.Where(a => a.OwnerUserId == ownerUserId);
        }

        if (filter.BeginUtc is { } begin)
        {
            query = query.Where(a => a.CreateTime >= begin);
        }

        if (filter.EndExclusiveUtc is { } end)
        {
            query = query.Where(a => a.CreateTime < end);
        }

        return query;
    }

    /// <summary>解析轨迹 JSON；损坏数据按无轨迹处理（绝不因展示字段影响运行记录读取）</summary>
    private static IReadOnlyList<AiToolCallTrace>? ParseToolCalls(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<List<AiToolCallTrace>>(json, JsonDefaults.Storage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>唯一约束冲突识别：以索引名为主判据，兼容各方言的报错文案差异</summary>
    private static bool IsUniqueConflict(Exception exception)
    {
        var message = exception.Message;
        return message.Contains("uk_ai_agent_run_run_key", StringComparison.OrdinalIgnoreCase)
               || message.Contains("run_key", StringComparison.OrdinalIgnoreCase)
               || message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase);
    }

    private static string? Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];

    private static AiAgentRunSnapshot Map(SysAiAgentRun row)
        => new(row.Id, row.RunKey, row.JobId, row.OwnerUserId, row.RunIdentity, row.ExecutedUserId,
            row.SessionId, row.AgentId, row.AgentVersionId, row.Status, row.Attempts, row.MaxTurns,
            row.UsedTurns, row.BudgetTokens, row.UsedTokens, row.LeaseExpireAt, row.StartedAt, row.FinishedAt,
            row.ErrorCode, row.ErrorMessage, row.ResultSummary, row.DeliveryStatus, row.CreateTime ?? default);
}
