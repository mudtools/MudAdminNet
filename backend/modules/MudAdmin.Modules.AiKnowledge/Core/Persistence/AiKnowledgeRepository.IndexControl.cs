using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 索引进度与取消的写路径：只做单行 CAS 更新，不参与分段/向量事务。
/// </summary>
public sealed partial class AiKnowledgeRepository
{
    private AiKnowledgeIndexProgress.Plan IndexProgressPlan => AiKnowledgeIndexProgress.CreatePlan(
        ragOptions.Value.IndexProgressParseWeight, ragOptions.Value.IndexProgressChunkWeight,
        ragOptions.Value.IndexProgressEmbedWeight, ragOptions.Value.IndexProgressSyncWeight);

    /// <summary>
    /// 写阶段/进度：只接受当前租约持有者；不推进 Version、不改租约，避免与完成命令的 CAS 互相踩踏。
    /// </summary>
    public async Task ReportIndexProgressAsync(long documentId, int generation, DateTime leaseUntil, int stage,
        int progress, CancellationToken ct = default)
    {
        var clamped = Math.Clamp(progress, 0, 100);
        await fsql.Update<AiKnowledgeDocument>()
            .Set(a => new AiKnowledgeDocument
            {
                IndexStage = stage,
                IndexProgress = clamped
            })
            .Where(a => a.Id == documentId
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == generation
                        && a.LeaseUntil == leaseUntil)
            .ExecuteAffrowsAsync(ct);
    }

    /// <summary>索引器批次边界检查取消标志；代次已变化（旧任务）时返回 false，由后续 CAS 自然收口。</summary>
    public async Task<bool> IsCancelRequestedAsync(long documentId, int generation, CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == documentId
                        && a.IndexGeneration == generation
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.CancelRequested)
            .AnyAsync(ct);

    /// <summary>
    /// 用户请求取消：待处理/失败直接转 Cancelled；处理中只置标志，由索引器批边界收口。
    /// </summary>
    public async Task<bool> RequestCancelAsync(long knowledgeId, long documentId, DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(knowledgeId, ct))
        {
            return false;
        }
        var document = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId).FirstAsync(ct);
        if (document is null)
        {
            return false;
        }
        var version = document.Version ?? 1;
        if (!document.RequestCancel())
        {
            return true;
        }

        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, document.Status)
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = document.VectorSyncStatus,
                VectorSyncError = document.VectorSyncError,
                IndexStage = document.IndexStage,
                IndexProgress = document.IndexProgress,
                CancelRequested = document.CancelRequested,
                LastError = document.LastError
            })
            .Set(a => a.LeaseUntil, document.LeaseUntil)
            .Set(a => a.Version, version + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == document.Id && a.Version == version)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException();
        }
        return true;
    }

    /// <summary>索引器观察到取消后的收口：置 Cancelled、释放租约；当前代次尚未发布任何分段，无需墓碑。</summary>
    public async Task<bool> CancelIndexAsync(AiKnowledgeIndexLease lease, DateTime nowUtc,
        CancellationToken ct = default)
        => await CancelIndexCoreAsync(lease, nowUtc, ct);

    private async Task<bool> CancelIndexCoreAsync(AiKnowledgeIndexLease lease, DateTime nowUtc,
        CancellationToken ct)
    {
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Cancelled)
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                VectorSyncError = null,
                IndexStage = AiKnowledgeIndexProgress.StageIdle,
                IndexProgress = 0,
                CancelRequested = false,
                LastError = null
            })
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .SetRaw("version = version + 1")
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == lease.DocumentId
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == lease.Generation
                        && a.LeaseUntil == lease.LeaseUntil)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }
}
