using FreeSql;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Stores;

public sealed class AiKnowledgeOcrPublishTaskStore(IFreeSql fsql, IIdGenerator idGenerator)
    : IAiKnowledgeOcrPublishTaskStore
{
    public async Task<AiKnowledgeOcrPublishTask?> GetTaskAsync(long taskId, CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeOcrPublishTask>().Where(a => a.Id == taskId).FirstAsync(ct);

    /// <inheritdoc />
    public async Task<AiKnowledgeOcrPublishTask?> GetLatestActiveTaskAsync(long documentId,
        CancellationToken ct = default)
        // 雪花主键单调递增，最新任务即最大 Id；被取代任务不参与「最新有效」判定。
        => await fsql.Select<AiKnowledgeOcrPublishTask>()
            .Where(a => a.DocumentId == documentId
                        && a.Status != AiKnowledgeOcrPublishTaskStatus.Superseded)
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlySet<long>> GetActiveTaskDocumentIdsAsync(IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default)
    {
        if (documentIds.Count == 0)
        {
            return new HashSet<long>();
        }
        var rows = await fsql.Select<AiKnowledgeOcrPublishTask>()
            .Where(a => documentIds.Contains(a.DocumentId)
                        && (a.Status == AiKnowledgeOcrPublishTaskStatus.Pending
                            || a.Status == AiKnowledgeOcrPublishTaskStatus.Processing
                            || a.Status == AiKnowledgeOcrPublishTaskStatus.VectorSyncing))
            .ToListAsync(a => a.DocumentId, ct);
        return rows.ToHashSet();
    }

    /// <inheritdoc />
    public async Task SaveTaskAsync(AiKnowledgeOcrPublishTask task, int? expectedVersion,
        CancellationToken ct = default)
    {
        var existing = await fsql.Select<AiKnowledgeOcrPublishTask>()
            .Where(a => a.Id == task.Id).FirstAsync(ct);
        if (existing is null)
        {
            if (expectedVersion is not null)
            {
                throw new ConcurrencyConflictException("校对发布任务不存在");
            }
            task.Id = idGenerator.NextId();
            task.Version = 1;
            await fsql.Insert(task).ExecuteAffrowsAsync(ct);
            return;
        }

        var baseVersion = expectedVersion ?? existing.Version ?? 1;
        var affected = await fsql.Update<AiKnowledgeOcrPublishTask>()
            .Set(a => new AiKnowledgeOcrPublishTask
            {
                KnowledgeId = task.KnowledgeId,
                CorrectionId = task.CorrectionId,
                CorrectionVersion = task.CorrectionVersion,
                Mode = task.Mode,
                Status = task.Status,
                PayloadHash = task.PayloadHash,
                PublishDigest = task.PublishDigest,
                BaseTargetId = task.BaseTargetId,
                TargetGeneration = task.TargetGeneration,
                SourceSha256 = task.SourceSha256,
                Attempts = task.Attempts,
                MaxAttempts = task.MaxAttempts,
                LeaseUntil = task.LeaseUntil,
                LastRunId = task.LastRunId,
                LastError = task.LastError,
                Version = baseVersion + 1
            })
            .Where(a => a.Id == existing.Id && a.Version == baseVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("校对发布任务版本已变化");
        }
        task.Version = baseVersion + 1;
    }

    /// <inheritdoc />
    public async Task<int> SupersedePendingTasksAsync(long documentId, long exceptTaskId,
        CancellationToken ct = default)
        => await fsql.Update<AiKnowledgeOcrPublishTask>()
            .Set(a => new AiKnowledgeOcrPublishTask
            {
                Status = AiKnowledgeOcrPublishTaskStatus.Superseded,
                LeaseUntil = null,
                Version = (a.Version ?? 1) + 1
            })
            .Where(a => a.DocumentId == documentId && a.Id != exceptTaskId
                        && a.Status == AiKnowledgeOcrPublishTaskStatus.Pending)
            .ExecuteAffrowsAsync(ct);

    public async Task<int> DeleteTasksByDocumentIdAsync(long documentId, CancellationToken ct = default)
        => await fsql.Delete<AiKnowledgeOcrPublishTask>().Where(a => a.DocumentId == documentId)
            .ExecuteAffrowsAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<long>> GetPendingTaskIdsAsync(int batchSize, DateTime nowUtc,
        int? minPendingAgeSeconds = null, CancellationToken ct = default)
        // 新建任务只有 create_time、update_time 为 NULL（审计 AOP 仅在更新时写 update_time），
        // 用 COALESCE(update_time, create_time) 判定滞留时长与排序，避免新 Pending 行被 NULL 比较漏掉。
    {
        var query = fsql.Select<AiKnowledgeOcrPublishTask>();
        if (minPendingAgeSeconds is null)
        {
            query = query.Where(a => a.Status == AiKnowledgeOcrPublishTaskStatus.Pending
                || (a.Status == AiKnowledgeOcrPublishTaskStatus.Processing && a.LeaseUntil <= nowUtc));
        }
        else
        {
            var cutoff = nowUtc.AddSeconds(-Math.Max(0, minPendingAgeSeconds.Value));
            query = query.Where(a => (a.Status == AiKnowledgeOcrPublishTaskStatus.Pending
                    && (a.UpdateTime ?? a.CreateTime) <= cutoff)
                || (a.Status == AiKnowledgeOcrPublishTaskStatus.Processing && a.LeaseUntil <= nowUtc));
        }

        return await query
            .OrderBy(a => a.UpdateTime ?? a.CreateTime)
            .OrderBy(a => a.Id)
            .Limit(Math.Max(1, batchSize))
            .ToListAsync(a => a.Id, ct);
    }
}
