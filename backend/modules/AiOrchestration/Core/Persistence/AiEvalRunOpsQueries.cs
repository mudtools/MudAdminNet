using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dtos;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 评测运行运维读模型（sys_ai_eval_run + sys_ai_eval_set 名称回填）：
/// 只读分页检索；非超管按评测集归属人收敛可见范围（与评测集详情口径一致）。
/// </summary>
public sealed class AiEvalRunOpsQueries(IFreeSql fsql) : IAiEvalRunOpsQueries
{
    /// <summary>单页上限（防止前端一次拉全表）</summary>
    private const int MaxPageSize = 100;

    /// <inheritdoc />
    public async Task<PageResult<AiEvalRunOpsRow>> ListAsync(AiEvalRunOpsFilter filter, long? ownerUserId,
        CancellationToken ct = default)
    {
        var query = fsql.Select<SysAiEvalRun>();
        if (ownerUserId is { } owner)
        {
            var ownedSetIds = await fsql.Select<SysAiEvalSet>()
                .Where(set => set.OwnerUserId == owner)
                .ToListAsync(set => set.Id, ct).ConfigureAwait(false);
            if (ownedSetIds.Count == 0)
            {
                return PageResult.Build<AiEvalRunOpsRow>();
            }

            query = query.Where(run => ownedSetIds.Contains(run.EvalSetId));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var status = filter.Status.Trim();
            query = query.Where(run => run.Status == status);
        }

        if (filter.EvalSetId is { } evalSetId)
        {
            query = query.Where(run => run.EvalSetId == evalSetId);
        }

        if (filter.BeginUtc is { } begin)
        {
            query = query.Where(run => run.CreateTime >= begin);
        }

        if (filter.EndExclusiveUtc is { } end)
        {
            query = query.Where(run => run.CreateTime < end);
        }

        var page = Math.Max(1, filter.PageNum);
        var size = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        var total = await query.CountAsync(ct).ConfigureAwait(false);
        if (total == 0)
        {
            return PageResult.Build<AiEvalRunOpsRow>();
        }

        var rows = await query.OrderByDescending(run => run.CreateTime).Page(page, size)
            .ToListAsync(ct).ConfigureAwait(false);
        var setIds = rows.Select(run => run.EvalSetId).Distinct().ToArray();
        var sets = await fsql.Select<SysAiEvalSet>()
            .Where(set => setIds.Contains(set.Id))
            .ToListAsync(set => new { set.Id, set.Name }, ct).ConfigureAwait(false);
        var names = sets.ToDictionary(set => set.Id, set => set.Name);
        var items = rows
            .Select(run => new AiEvalRunOpsRow(run, names.GetValueOrDefault(run.EvalSetId, $"#{run.EvalSetId}")))
            .ToArray();
        return PageResult.Build(items, total);
    }
}
