using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 执行事件存储（sys_ai_execution_event）：append-only；逻辑时钟 <c>Seq</c> 在运行内单调分配。
/// 实现契约端口 <see cref="IExecutionEventStore"/>，回放/时间线读取口径与写入同源于本表。
/// </summary>
public sealed class AiExecutionEventStore(
    IFreeSql fsql,
    IIdGenerator idGenerator,
    TimeProvider clock) : IExecutionEventStore
{
    /// <inheritdoc />
    public async Task<long> AppendAsync(AiExecutionEventWrite write, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);

        // 同一运行的追加在同一执行体（租约单飞）内串行；读取当前最大 Seq 后 +1，唯一索引兜底并发乱序。
        var last = await fsql.Select<SysAiExecutionEvent>()
            .Where(item => item.RunId == write.RunId)
            .OrderByDescending(item => item.Seq)
            .FirstAsync(ct).ConfigureAwait(false);

        var entity = new SysAiExecutionEvent
        {
            Id = idGenerator.NextId(),
            RunId = write.RunId,
            Seq = (last?.Seq ?? 0) + 1,
            ParentEventId = write.ParentEventId,
            EventType = write.EventType,
            NodeId = write.NodeId,
            PayloadJson = write.PayloadJson,
            CreateTime = clock.GetUtcNow().UtcDateTime,
        };
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct).ConfigureAwait(false);
        return entity.Id;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAsync(long runId,
        CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiExecutionEvent>()
            .Where(item => item.RunId == runId)
            .OrderBy(item => item.Seq)
            .ToListAsync(ct).ConfigureAwait(false);
        return rows.Select(static row => new AiExecutionEventRow(row.Id, row.Seq, row.ParentEventId,
            row.EventType, row.NodeId, row.PayloadJson, row.CreateTime ?? default)).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAfterAsync(long runId, long afterSeq,
        CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiExecutionEvent>()
            .Where(item => item.RunId == runId && item.Seq > afterSeq)
            .OrderBy(item => item.Seq)
            .ToListAsync(ct).ConfigureAwait(false);
        return rows.Select(static row => new AiExecutionEventRow(row.Id, row.Seq, row.ParentEventId,
            row.EventType, row.NodeId, row.PayloadJson, row.CreateTime ?? default)).ToList();
    }
}
