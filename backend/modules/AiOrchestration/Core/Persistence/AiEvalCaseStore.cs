using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 评测用例存储（sys_ai_eval_case）：追加语义，执行顺序按主键升序稳定。
/// </summary>
public sealed class AiEvalCaseStore(IFreeSql fsql, IIdGenerator idGenerator, TimeProvider clock) : IAiEvalCaseStore
{
    /// <inheritdoc />
    public async Task<SysAiEvalCase?> GetAsync(long caseId, CancellationToken ct = default)
    {
        return await fsql.Select<SysAiEvalCase>().Where(item => item.Id == caseId)
            .FirstAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SysAiEvalCase> CreateAsync(SysAiEvalCase evalCase, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evalCase);
        if (evalCase.Id == 0)
        {
            evalCase.Id = idGenerator.NextId();
        }

        evalCase.CreateTime ??= clock.GetUtcNow().UtcDateTime;
        evalCase.UpdateTime = clock.GetUtcNow().UtcDateTime;
        await fsql.Insert(evalCase).ExecuteAffrowsAsync(ct).ConfigureAwait(false);
        return evalCase;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SysAiEvalCase>> ListBySetAsync(long setId, CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiEvalCase>()
            .Where(item => item.SetId == setId)
            .OrderBy(item => item.Id)
            .ToListAsync(ct).ConfigureAwait(false);
        return rows;
    }
}
