using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 评测集存储（sys_ai_eval_set）：归属人可见性由查询条件承担，写入侧不做额外过滤。
/// </summary>
public sealed class AiEvalSetStore(IFreeSql fsql, IIdGenerator idGenerator, TimeProvider clock) : IAiEvalSetStore
{
    /// <inheritdoc />
    public async Task<SysAiEvalSet?> GetAsync(long setId, CancellationToken ct = default)
    {
        return await fsql.Select<SysAiEvalSet>().Where(set => set.Id == setId)
            .FirstAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SysAiEvalSet> CreateAsync(SysAiEvalSet evalSet, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evalSet);
        if (evalSet.Id == 0)
        {
            evalSet.Id = idGenerator.NextId();
        }

        evalSet.CreateTime ??= clock.GetUtcNow().UtcDateTime;
        evalSet.UpdateTime = clock.GetUtcNow().UtcDateTime;
        await fsql.Insert(evalSet).ExecuteAffrowsAsync(ct).ConfigureAwait(false);
        return evalSet;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SysAiEvalSet>> ListByOwnerAsync(long? ownerUserId, int limit,
        CancellationToken ct = default)
    {
        var query = fsql.Select<SysAiEvalSet>();
        if (ownerUserId is not null)
        {
            query = query.Where(set => set.OwnerUserId == ownerUserId);
        }

        var rows = await query
            .OrderByDescending(set => set.CreateTime)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct).ConfigureAwait(false);
        return rows;
    }

    /// <inheritdoc />
    public async Task<bool> SetCasesCountAsync(long setId, int count, DateTime nowUtc,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        return await fsql.Update<SysAiEvalSet>()
            .Set(set => set.CasesCount, count)
            .Set(set => set.UpdateTime, nowUtc)
            .Where(set => set.Id == setId)
            .ExecuteAffrowsAsync(ct).ConfigureAwait(false) > 0;
    }
}
