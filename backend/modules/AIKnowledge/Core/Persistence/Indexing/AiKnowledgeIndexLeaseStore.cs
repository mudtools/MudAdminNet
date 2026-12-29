using FreeSql;
using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Indexing;

public sealed partial class AiKnowledgeIndexLeaseStore(
    IFreeSql fsql,
    TimeProvider timeProvider,
    AiKnowledgeQueryScope queryScope,
    AiKnowledgeVectorOutboxWriter outboxWriter,
    ILogger<AiKnowledgeIndexLeaseStore> logger) : IAiKnowledgeIndexLeaseStore
{
    public async Task<AiKnowledgeIndexLease?> ClaimAsync(long documentId, DateTime nowUtc, int leaseMinutes,
        int maxAttempts, CancellationToken ct = default)
    {
        var leaseUntil = AiKnowledgeVectorOutboxWriter.TruncateSeconds(nowUtc.AddMinutes(leaseMinutes));
        // 每次尝试分配不可变运行标识；进度、失败、取消都按它关联，旧尝试的写入由三重 fencing 拦住。
        var runId = Guid.NewGuid().ToString("N");
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Attempts = a.Attempts + 1,
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                VectorSyncError = null,
                IndexStage = AiKnowledgeIndexProgress.StageIdle,
                IndexProgress = 0
            })
            .Set(a => a.LeaseUntil, leaseUntil)
            .Set(a => a.LastRunId, runId)
            .Set(a => a.LastError, null)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == documentId && a.Attempts < maxAttempts
                        && (a.Status == AiKnowledgeDocumentStatus.Pending
                            || (a.Status == AiKnowledgeDocumentStatus.Processing && a.LeaseUntil <= nowUtc)))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            var exhausted = await fsql.Update<AiKnowledgeDocument>()
                .Set(a => a.Status, AiKnowledgeDocumentStatus.Failed)
                .Set(a => new AiKnowledgeDocument
                {
                    LastError = "索引已达到最大重试次数",
                    VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed,
                    VectorSyncError = "索引已达到最大重试次数",
                    IndexStage = AiKnowledgeIndexProgress.StageFailed,
                    CancelRequested = false
                })
                .Set(a => a.LeaseUntil, null)
                .Set(a => new AiKnowledgeDocument { Version = a.Version + 1 })
                .Set(a => a.UpdateTime, nowUtc)
                .Where(a => a.Id == documentId && a.Attempts >= maxAttempts
                            && a.Status == AiKnowledgeDocumentStatus.Processing && a.LeaseUntil <= nowUtc)
                .ExecuteAffrowsAsync(ct);
            if (exhausted > 0)
            {
                Log.LogIndexAttemptsExhausted(logger, documentId, maxAttempts);
            }

            return null;
        }
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == documentId).FirstAsync(ct);
        // SQLite 等数据库可能截断时间精度，fencing token 必须使用实际读回的值。
        leaseUntil = document?.LeaseUntil ?? leaseUntil;
        return document is null ? null : new AiKnowledgeIndexLease(document.Id, document.KnowledgeId, document.OssId,
            document.FileName, document.ContentType, document.FileSize, document.IndexGeneration, document.Attempts,
            leaseUntil, document.LastRunId!);
    }

    public async Task<bool> FailAsync(AiKnowledgeIndexLease lease, string errorMessage,
        DocumentOcrFailureKind ocrFailureKind = DocumentOcrFailureKind.None, CancellationToken ct = default)
    {
        var message = errorMessage.Length > AiKnowledgeDocument.MaxErrorLength
            ? errorMessage[..AiKnowledgeDocument.MaxErrorLength]
            : errorMessage;
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Failed)
            .Set(a => new AiKnowledgeDocument
            {
                LastError = message,
                OcrFailureKind = ocrFailureKind == DocumentOcrFailureKind.None
                    ? null
                    : ocrFailureKind.ToString(),
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed,
                VectorSyncError = message,
                IndexStage = AiKnowledgeIndexProgress.StageFailed,
                CancelRequested = false
            })
            .Set(a => a.LeaseUntil, null)
            .Set(a => new AiKnowledgeDocument { Version = (a.Version ?? 1) + 1 })
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == lease.DocumentId
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == lease.Generation && a.LeaseUntil == lease.LeaseUntil
                        && a.LastRunId == lease.RunId)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    /// <summary>
    /// 写阶段/进度：只接受当前租约持有者；不推进 Version、不改租约，避免与完成命令的 CAS 互相踩踏。
    /// </summary>
    public async Task ReportIndexProgressAsync(long documentId, int generation, DateTime leaseUntil, string runId,
        int stage, int progress, CancellationToken ct = default)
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
                        && a.LeaseUntil == leaseUntil
                        && a.LastRunId == runId)
            .ExecuteAffrowsAsync(ct);
    }

    /// <summary>索引器批次边界检查取消标志；代次或运行标识已变化（旧任务）时返回 false，由后续 CAS 自然收口。</summary>
    public async Task<bool> IsCancelRequestedAsync(long documentId, int generation, string runId,
        CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == documentId
                        && a.IndexGeneration == generation
                        && a.LastRunId == runId
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.CancelRequested)
            .AnyAsync(ct);

    /// <summary>
    /// 用户请求取消：待处理/失败直接转 Cancelled；处理中只置标志，由索引器批边界收口。
    /// </summary>
    public async Task<bool> RequestCancelAsync(long knowledgeId, long documentId, DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (!await queryScope.IsVisibleAsync(fsql, knowledgeId, ct))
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
    public Task<bool> CancelIndexAsync(AiKnowledgeIndexLease lease, DateTime nowUtc,
        CancellationToken ct = default)
        => outboxWriter.CancelIndexCoreAsync(lease, nowUtc, ct);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档索引重试次数耗尽，已置为失败：documentId={DocumentId} attempts={Attempts}")]
        public static partial void LogIndexAttemptsExhausted(ILogger logger, long documentId, int attempts);
    }
}
