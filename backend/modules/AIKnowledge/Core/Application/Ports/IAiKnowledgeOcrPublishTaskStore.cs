using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>校对发布任务端口：独立于主索引状态机的非阻断重分块任务。</summary>
public interface IAiKnowledgeOcrPublishTaskStore
{
    Task<AiKnowledgeOcrPublishTask?> GetTaskAsync(long taskId, CancellationToken ct = default);

    /// <summary>取文档下最新未被取代的任务，用于校验旧任务不得覆盖新任务结果。</summary>
    Task<AiKnowledgeOcrPublishTask?> GetLatestActiveTaskAsync(long documentId, CancellationToken ct = default);

    /// <summary>批量取存在未终结校对任务（待执行/处理中/向量同步中）的文档号，供列表状态徽章使用。</summary>
    Task<IReadOnlySet<long>> GetActiveTaskDocumentIdsAsync(IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default);

    /// <summary>写入任务：期望版本为空时插入，否则按乐观锁覆盖既有行。</summary>
    Task SaveTaskAsync(AiKnowledgeOcrPublishTask task, int? expectedVersion, CancellationToken ct = default);

    /// <summary>把文档下除指定任务外的待执行任务置为被取代，返回受影响行数。</summary>
    Task<int> SupersedePendingTasksAsync(long documentId, long exceptTaskId, CancellationToken ct = default);

    /// <summary>
    /// 扫描待执行校对任务：Pending（可选最小滞留时长）或租约已过期的 Processing。
    /// 供兜底任务批量领取；<paramref name="minPendingAgeSeconds"/> 给事件驱动派发留出窗口。
    /// </summary>
    Task<IReadOnlyList<long>> GetPendingTaskIdsAsync(int batchSize, DateTime nowUtc,
        int? minPendingAgeSeconds = null, CancellationToken ct = default);

    Task<int> DeleteTasksByDocumentIdAsync(long documentId, CancellationToken ct = default);
}
