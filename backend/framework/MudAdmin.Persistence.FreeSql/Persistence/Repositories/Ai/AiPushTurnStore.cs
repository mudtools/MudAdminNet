using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// Push 运行态存储：状态迁移一律走条件更新（CAS），单飞幂等与租约回收共用同一判据；
/// run_id 唯一索引兜底并发登记，重复投递归并为既有行而非覆盖。
/// </summary>
public sealed class AiPushTurnStore(IFreeSql fsql) : IAiPushTurnStore
{
    /// <summary>单次回收条数上限（避免一次拉全表）</summary>
    private const int MaxReclaimCount = 100;

    /// <inheritdoc />
    public async Task<SysAiPushTurn?> FindByIdAsync(long id, CancellationToken ct = default)
    {
        var row = await fsql.Select<SysAiPushTurn>().Where(a => a.Id == id).FirstAsync(ct);
        return row;
    }

    /// <inheritdoc />
    public async Task<SysAiPushTurn?> FindByRunIdAsync(long runId, CancellationToken ct = default)
    {
        var row = await fsql.Select<SysAiPushTurn>().Where(a => a.RunId == runId).FirstAsync(ct);
        return row;
    }

    /// <inheritdoc />
    public async Task<bool> TryStartAsync(SysAiPushTurn row, CancellationToken ct = default)
    {
        // 先查后插挡掉绝大多数重复；并发窗口由 uk_ai_push_turn_run_id 兜底
        var exists = await fsql.Select<SysAiPushTurn>()
            .Where(a => a.RunId == row.RunId)
            .AnyAsync(ct);
        if (exists)
        {
            return false;
        }

        try
        {
            await fsql.Insert(row).ExecuteAffrowsAsync(ct);
            return true;
        }
        catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex, "run_id"))
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<AiPushSignalOutcome> TryApplyPreemptAsync(long runId, string payloadJson,
        DateTime nowUtc, CancellationToken ct = default)
    {
        // CAS：仅 planning/active 且没有未消费纠偏的行能被写入，同一信号并发只生效一次
        var rows = await fsql.Update<SysAiPushTurn>()
            .Where(a => a.RunId == runId
                        && (a.Status == SysAiPushTurn.StatusPlanning || a.Status == SysAiPushTurn.StatusActive)
                        && (a.PreemptPayloadJson == null || a.PreemptPayloadJson == string.Empty))
            .Set(a => a.PreemptPayloadJson, Truncate(payloadJson, SysAiPushTurn.PreemptPayloadMaxLength))
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);

        var status = (await fsql.Select<SysAiPushTurn>()
            .Where(a => a.RunId == runId)
            .FirstAsync(ct))?.Status ?? string.Empty;
        if (rows > 0)
        {
            return new AiPushSignalOutcome(true, status, null);
        }

        var errorCode = string.IsNullOrEmpty(status)
            ? AiPushErrorCodes.NotFound
            : AiPushErrorCodes.NotRunning;
        return new AiPushSignalOutcome(false, status, errorCode);
    }

    /// <inheritdoc />
    public async Task<AiPushSignalOutcome> TryApplyStopAsync(long runId, string stopMode,
        DateTime nowUtc, CancellationToken ct = default)
    {
        // CAS：仅 planning/active 可被置入 stopping，重复提交不会二次推进
        var rows = await fsql.Update<SysAiPushTurn>()
            .Where(a => a.RunId == runId
                        && (a.Status == SysAiPushTurn.StatusPlanning || a.Status == SysAiPushTurn.StatusActive))
            .Set(a => a.Status, SysAiPushTurn.StatusStopping)
            .Set(a => a.StopMode, Truncate(stopMode, SysAiPushTurn.StopModeMaxLength))
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);

        var status = (await fsql.Select<SysAiPushTurn>()
            .Where(a => a.RunId == runId)
            .FirstAsync(ct))?.Status ?? string.Empty;
        if (rows > 0)
        {
            return new AiPushSignalOutcome(true, status, null);
        }

        var errorCode = string.IsNullOrEmpty(status)
            ? AiPushErrorCodes.NotFound
            : AiPushErrorCodes.NotRunning;
        return new AiPushSignalOutcome(false, status, errorCode);
    }

    /// <inheritdoc />
    public async Task<bool> MarkActiveAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiPushTurn>()
            .Where(a => a.RunId == runId && a.Status == SysAiPushTurn.StatusPlanning)
            .Set(a => a.Status, SysAiPushTurn.StatusActive)
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<bool> ClearPreemptAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiPushTurn>()
            .Where(a => a.RunId == runId && a.PreemptPayloadJson != null)
            .Set(a => a.PreemptPayloadJson, (string?)null)
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<bool> CompleteAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiPushTurn>()
            .Where(a => a.RunId == runId && a.Status != SysAiPushTurn.StatusIdle)
            .Set(a => a.Status, SysAiPushTurn.StatusIdle)
            .Set(a => a.StopMode, (string?)null)
            .Set(a => a.LeaseExpireAt, (DateTime?)null)
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<bool> RenewLeaseAsync(long runId, DateTime nowUtc, int leaseSeconds,
        CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiPushTurn>()
            .Where(a => a.RunId == runId
                        && (a.Status == SysAiPushTurn.StatusPlanning || a.Status == SysAiPushTurn.StatusActive))
            .Set(a => a.LeaseExpireAt, nowUtc.AddSeconds(Math.Max(1, leaseSeconds)))
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<int> ReclaimExpiredLeasesAsync(DateTime nowUtc, int batchSize,
        CancellationToken ct = default)
    {
        var limit = Math.Clamp(batchSize, 1, MaxReclaimCount);
        var ids = await fsql.Select<SysAiPushTurn>()
            .Where(a => a.Status != SysAiPushTurn.StatusIdle
                        && a.LeaseExpireAt != null && a.LeaseExpireAt <= nowUtc)
            .Limit(limit)
            .ToListAsync(a => a.Id, ct);
        if (ids.Count == 0)
        {
            return 0;
        }

        // 逐行 CAS 收敛：只有仍处于「非 idle 且租约已到期」的行才归位，避免覆盖并发续租后的行
        var reclaimed = 0;
        foreach (var id in ids)
        {
            var rows = await fsql.Update<SysAiPushTurn>()
                .Where(a => a.Id == id && a.Status != SysAiPushTurn.StatusIdle
                            && a.LeaseExpireAt != null && a.LeaseExpireAt <= nowUtc)
                .Set(a => a.Status, SysAiPushTurn.StatusIdle)
                .Set(a => a.PreemptPayloadJson, (string?)null)
                .Set(a => a.StopMode, (string?)null)
                .Set(a => a.LeaseExpireAt, (DateTime?)null)
                .Set(a => a.UpdateTime, nowUtc)
                .ExecuteAffrowsAsync(ct);
            reclaimed += rows;
        }

        return reclaimed;
    }

    /// <summary>供运行时序列化纠偏载荷：与存储层 JSON 口径一致。</summary>
    public static string SerializePayload(object payload)
        => JsonSerializer.Serialize(payload, JsonDefaults.Storage);

    private static string? Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
