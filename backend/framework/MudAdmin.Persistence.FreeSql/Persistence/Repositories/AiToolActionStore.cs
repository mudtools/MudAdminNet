using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 工具动作存储（docs/需求说明-05-AI.md）：
/// 提案读写全部以「归属用户 + 主键」为前置条件，越权与不存在同语义。
/// <para>
/// 状态迁移一律走条件更新（CAS），保证并发确认时只有一次能成功，
/// 从而避免同一条提案被重复执行（生成两份文档）。
/// </para>
/// </summary>
public sealed class AiToolActionStore(IFreeSql fsql) : IAiToolActionStore
{
    /// <inheritdoc />
    public async Task<long> CreateAsync(AiToolActionCreate create, CancellationToken ct = default)
    {
        var action = new SysAiToolAction
        {
            SessionId = create.SessionId,
            UserId = create.UserId,
            ToolKey = create.ToolKey,
            PayloadJson = create.PayloadJson,
            Status = SysAiToolAction.StatusPending,
            ExpireTime = create.ExpireTime
        };
        await fsql.Insert(action).ExecuteAffrowsAsync(ct);
        return action.Id;
    }

    /// <inheritdoc />
    public async Task<AiToolActionRecord?> FindAsync(long id, long userId, CancellationToken ct = default)
    {
        var action = await fsql.Select<SysAiToolAction>()
            .Where(a => a.Id == id && a.UserId == userId)
            .FirstAsync(ct);
        return action is null ? null : Map(action);
    }

    /// <inheritdoc />
    public async Task<bool> TryConfirmAsync(long id, long userId, DateTime nowUtc,
        CancellationToken ct = default)
    {
        await ExpireOneAsync(id, userId, nowUtc, ct);
        return await TryTransitionAsync(id, userId, SysAiToolAction.StatusPending,
            SysAiToolAction.StatusConfirmed, nowUtc, ct);
    }

    /// <inheritdoc />
    public async Task<bool> TryCancelAsync(long id, long userId, DateTime nowUtc,
        CancellationToken ct = default)
    {
        await ExpireOneAsync(id, userId, nowUtc, ct);
        return await TryTransitionAsync(id, userId, SysAiToolAction.StatusPending,
            SysAiToolAction.StatusCancelled, nowUtc, ct);
    }

    /// <inheritdoc />
    public async Task<bool> RevertToPendingAsync(long id, DateTime nowUtc, CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiToolAction>()
            .Where(a => a.Id == id && a.Status == SysAiToolAction.StatusConfirmed)
            .Set(a => a.Status, SysAiToolAction.StatusPending)
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<int> ExpireAsync(DateTime nowUtc, int batchSize, CancellationToken ct = default)
    {
        var limit = Math.Clamp(batchSize, 1, 1000);
        var ids = await fsql.Select<SysAiToolAction>()
            .Where(a => a.Status == SysAiToolAction.StatusPending && a.ExpireTime <= nowUtc)
            .Limit(limit)
            .ToListAsync(a => a.Id, ct);
        if (ids.Count == 0)
        {
            return 0;
        }

        return await fsql.Update<SysAiToolAction>()
            .Where(a => ids.Contains(a.Id) && a.Status == SysAiToolAction.StatusPending)
            .Set(a => a.Status, SysAiToolAction.StatusExpired)
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiToolActionRecord>> ListBySessionAsync(long userId, string sessionId,
        int limit, CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiToolAction>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .OrderBy(a => a.Id)
            .Limit(Math.Clamp(limit, 1, 500))
            .ToListAsync(ct);
        return rows.Select(Map).ToList();
    }

    /// <summary>§CAS：状态仍为期望值且未过期才迁移，返回是否迁移成功</summary>
    private async Task<bool> TryTransitionAsync(long id, long userId, string from, string to, DateTime nowUtc,
        CancellationToken ct)
    {
        var rows = await fsql.Update<SysAiToolAction>()
            .Where(a => a.Id == id && a.UserId == userId && a.Status == from && a.ExpireTime > nowUtc)
            .Set(a => a.Status, to)
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    /// <summary>惰性过期：用户操作到一条已过期提案时顺手收敛状态，避免长期停留 Pending</summary>
    private async Task ExpireOneAsync(long id, long userId, DateTime nowUtc, CancellationToken ct)
        => await fsql.Update<SysAiToolAction>()
            .Where(a => a.Id == id && a.UserId == userId
                        && a.Status == SysAiToolAction.StatusPending && a.ExpireTime <= nowUtc)
            .Set(a => a.Status, SysAiToolAction.StatusExpired)
            .Set(a => a.UpdateTime, nowUtc)
            .ExecuteAffrowsAsync(ct);

    private static AiToolActionRecord Map(SysAiToolAction action)
        => new(action.Id, action.SessionId, action.UserId, action.ToolKey, action.PayloadJson, action.Status,
            action.ExpireTime, action.CreateTime ?? default);
}
