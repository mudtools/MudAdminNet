using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 图执行检查点存储（sys_ai_workflow_checkpoint）：追加只读，恢复按游标取最近一条。
/// </summary>
public sealed class AiWorkflowCheckpointStore(
    IFreeSql fsql,
    IIdGenerator idGenerator,
    TimeProvider clock) : IAiWorkflowCheckpointStore
{
    /// <inheritdoc />
    public async Task<long> AppendAsync(SysAiWorkflowCheckpoint checkpoint, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (checkpoint.Id == 0)
        {
            checkpoint.Id = idGenerator.NextId();
        }

        checkpoint.Version = 1;
        checkpoint.CreateTime ??= clock.GetUtcNow().UtcDateTime;
        await fsql.Insert(checkpoint).ExecuteAffrowsAsync(ct).ConfigureAwait(false);
        return checkpoint.Id;
    }

    /// <inheritdoc />
    public async Task<SysAiWorkflowCheckpoint?> GetLatestAsync(long runId, CancellationToken ct = default)
    {
        return await fsql.Select<SysAiWorkflowCheckpoint>()
            .Where(item => item.RunId == runId)
            .OrderByDescending(item => item.Cursor)
            .OrderByDescending(item => item.Id)
            .FirstAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SysAiWorkflowCheckpoint>> ListByRunAsync(long runId,
        CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiWorkflowCheckpoint>()
            .Where(item => item.RunId == runId)
            .OrderBy(item => item.Cursor)
            .OrderBy(item => item.Id)
            .ToListAsync(ct).ConfigureAwait(false);
        return rows;
    }
}
