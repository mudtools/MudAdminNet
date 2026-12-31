using FreeSql;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Indexing;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Stores;

public sealed class AiKnowledgeDocumentStore(
    IFreeSql fsql,
    TimeProvider timeProvider,
    AiKnowledgeQueryScope queryScope,
    AiKnowledgeVectorOutboxWriter outboxWriter,
    IDocumentKnowledgeImportGuard documentImportGuard,
    IOptions<AiRagOptions> ragOptions) : IAiKnowledgeDocumentStore
{
    public async Task<AiKnowledgeDocument?> GetDocumentAsync(long id, CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task AddDocumentAsync(AiKnowledgeDocument entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        // 主键由插入回填后再登记请求事件，保证事件携带真实文档号。
        entity.MarkIndexRequested();
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<int> ImportDocumentAsync(DocumentImportToKnowledgeRequestedEvent request,
        Func<CancellationToken, Task<string>> allocateCode, DateTime nowUtc, CancellationToken ct = default)
    {
        var knowledgeIds = request.KnowledgeIds.Distinct().ToArray();
        if (knowledgeIds.Length == 0)
        {
            return 0;
        }
        if (!await documentImportGuard.LockAvailableAsync(request.DocumentId, ct))
        {
            return 0;
        }
        var enabledIds = await fsql.Select<AiKnowledgeBase>()
            .Where(a => knowledgeIds.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync(a => a.Id, ct);
        var imported = 0;
        foreach (var knowledgeId in enabledIds)
        {
            // 忽略逻辑删除过滤器：软删的历史导入行仍占用 (source_document_id, knowledge_id) 唯一索引，
            // 若无视它们会引发唯一索引冲突；检测到软删行即视为已导入，跳过即可。
            var exists = await fsql.Select<AiKnowledgeDocument>()
                .DisableGlobalFilter()
                .Where(a => a.SourceDocumentId == request.DocumentId && a.KnowledgeId == knowledgeId)
                .AnyAsync(ct);
            if (exists)
            {
                continue;
            }
            var code = await allocateCode(ct);
            var document = AiKnowledgeDocument.Create(knowledgeId, request.OssId, request.FileName,
                request.ContentType, request.FileSize, request.OperatorId, code, request.DocumentId);
            document.CreateBy = request.OperatorId;
            document.CreateTime = nowUtc;
            await fsql.Insert(document).ExecuteAffrowsAsync(ct);
            document.MarkIndexRequested();
            AggregateEvents.MarkSaved(document);
            imported++;
        }
        return imported;
    }

    public async Task<bool> DeleteDocumentAsync(long knowledgeId, long documentId, CancellationToken ct = default)
    {
        if (!await queryScope.IsVisibleAsync(fsql, knowledgeId, ct))
        {
            return false;
        }
        var now = timeProvider.GetUtcNow().UtcDateTime;
        // 逻辑删除文档（保留行用于审计/后续恢复入口）：置 del_flag='1' 并经全局过滤器在所有查询中隐藏。
        var softDeleted = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Version = (a.Version ?? 1) + 1,
                LeaseUntil = null,
                UpdateTime = now
            })
            .Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (softDeleted == 0)
        {
            return false;
        }
        await outboxWriter.CreateDeleteTombstonesAsync(knowledgeId, documentId, now,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await outboxWriter.SupersedeOutboxesAsync(knowledgeId, documentId, ct);
        // 分段物理删除：删除后检索（含手写全文/trigram SQL）不再命中，避免软删文档的旧分段泄漏。
        await fsql.Delete<AiKnowledgeChunk>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        // 校对三表无软删列，随文档删除在同一事务物理清理，避免唯一索引与残留行。
        await fsql.Delete<AiKnowledgeOcrPublishTask>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeOcrCorrection>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeOcrSnapshot>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<long>> ListDirectDocumentOssIdsAsync(long knowledgeId,
        CancellationToken ct = default)
        // 含逻辑删除的直传文档：删除知识库时一并清理其 OSS，避免软删文档的对象存储成为孤儿。
        => await fsql.Select<AiKnowledgeDocument>()
            .DisableGlobalFilter()
            .Where(a => a.KnowledgeId == knowledgeId && a.SourceDocumentId == null)
            .ToListAsync(a => a.OssId, ct);

    public async Task<AiKnowledgeMediaOssIds> ListKnowledgeMediaOssIdsAsync(long knowledgeId,
        CancellationToken ct = default)
    {
        // 含逻辑删除的历史文档：其附件/缩略图对象同样随库释放，不能因 DelFlag 过滤而漏清。
        var rows = await fsql.Select<AiKnowledgeDocument>()
            .DisableGlobalFilter()
            .Where(a => a.KnowledgeId == knowledgeId && !string.IsNullOrEmpty(a.MediaMetaJson))
            .ToListAsync(a => new { a.Id, a.MediaMetaJson }, ct);
        var ossIds = new List<long>();
        var unparsed = new List<long>();
        foreach (var row in rows)
        {
            var media = AiKnowledgeMediaMeta.FromJson(row.MediaMetaJson);
            if (media is null)
            {
                // 非法 JSON 无法可靠还原主键：不静默丢弃，交删除端注记待人工核对。
                unparsed.Add(row.Id);
                continue;
            }
            ossIds.AddRange(media.Attachments.Select(attachment => attachment.OssId));
            if (media.Thumbnails is not null)
            {
                ossIds.AddRange(media.Thumbnails);
            }
        }
        return new AiKnowledgeMediaOssIds([.. ossIds.Distinct()], [.. unparsed]);
    }

    public async Task<bool> ReprocessAsync(long knowledgeId, long documentId, string ocrMode, DateTime nowUtc,
        string? parseProfile = null, bool keepProofread = true, CancellationToken ct = default)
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

        return await ReprocessCoreAsync(document, ocrMode, parseProfile, keepProofread, nowUtc, ct);
    }

    public async Task<bool> ApplyManualBoundariesAsync(long knowledgeId, long documentId,
        string? manualBoundariesJson, DateTime nowUtc, CancellationToken ct = default)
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

        document.ReplaceManualBoundaries(manualBoundariesJson);
        // 人工边界随重跑落库：保持当前解析档，仅改变切块输入。
        return await ReprocessCoreAsync(document, document.OcrMode, parseProfile: null, keepProofread: true,
            nowUtc, ct);
    }

    private async Task<bool> ReprocessCoreAsync(AiKnowledgeDocument document, string ocrMode,
        string? parseProfile, bool keepProofread, DateTime nowUtc, CancellationToken ct)
    {
        // 保留校对时代跑不得清掉旧值：先快照旧列，更新语句按开关回填。
        var keptStatus = document.ProofreadStatus;
        var keptSyncStatus = document.ProofreadSyncStatus;
        var keptSyncError = document.ProofreadSyncError;
        var keptAppliedHash = document.ProofreadAppliedHash;
        document.Reprocess(nowUtc, ocrMode, parseProfile, keepProofread);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, document.Status)
            .Set(a => a.IndexGeneration, document.IndexGeneration)
            .Set(a => a.Attempts, 0)
            .Set(a => a.LeaseUntil, null)
            // 上一代运行标识随重跑失效；新尝试在 Claim 时重新分配。
            .Set(a => a.LastRunId, null)
            .Set(a => a.LastError, null)
            .Set(a => a.ChunkCount, 0)
            // 重跑按请求档位更新解析档；上一代媒体元数据（附件指纹等）随代次失效必须清空。
            .Set(a => a.ParseProfile, document.ParseProfile)
            // 请求档与生效档同步落库：后续索引期回落只改 parse_profile，请求值保留供治理端对比。
            .Set(a => a.RequestedParseProfile, document.RequestedParseProfile)
            // 人工切块边界随重跑代次持久化（普通重跑回写当前值，语义不变）。
            .Set(a => a.ManualBoundariesJson, document.ManualBoundariesJson)
            .Set(a => a.MediaMetaJson, (string?)null)
            .Set(a => a.IndexedAt, null)
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                VectorSyncError = null,
                OcrMode = document.OcrMode,
                OcrApplied = false,
                OcrPages = null,
                UnreadablePages = null,
                OcrFailureKind = null,
                IndexStage = AiKnowledgeIndexProgress.StageIdle,
                IndexProgress = 0,
                CancelRequested = false
            })
            .Set(a => a.ProofreadStatus, keepProofread ? keptStatus : AiKnowledgeProofreadStatus.None)
            .Set(a => a.ProofreadSyncStatus,
                keepProofread ? keptSyncStatus : AiKnowledgeProofreadSyncStatus.Idle)
            .Set(a => a.ProofreadSyncError, keepProofread ? keptSyncError : null)
            .Set(a => a.ProofreadAppliedHash, keepProofread ? keptAppliedHash : null)
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == document.Id && a.Version == document.Version)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException();
        }
        document.Version = (document.Version ?? 1) + 1;
        document.UpdateTime = nowUtc;
        // 校对任务与重跑互斥：旧任务结果不得覆盖新一代机器文本，终态任务保留作审计。
        await fsql.Update<AiKnowledgeOcrPublishTask>()
            .Set(a => new AiKnowledgeOcrPublishTask
            {
                Status = AiKnowledgeOcrPublishTaskStatus.Superseded,
                LeaseUntil = null,
                Version = (a.Version ?? 1) + 1
            })
            .Where(a => a.DocumentId == document.Id
                        && a.Status != AiKnowledgeOcrPublishTaskStatus.Succeeded
                        && a.Status != AiKnowledgeOcrPublishTaskStatus.Failed
                        && a.Status != AiKnowledgeOcrPublishTaskStatus.Superseded)
            .ExecuteAffrowsAsync(ct);
        // 不保留校对时连同校对稿一并清空，避免旧草稿在新基线上被误发布。
        if (!keepProofread)
        {
            await fsql.Delete<AiKnowledgeOcrCorrection>().Where(a => a.DocumentId == document.Id)
                .ExecuteAffrowsAsync(ct);
        }
        await outboxWriter.CreateUnpublishedDeleteTombstonesAsync(document.Id, document.PublishedTargetId, nowUtc,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await outboxWriter.SupersedeOutboxesAsync(document.KnowledgeId, document.Id, ct);
        document.MarkIndexRequested();
        AggregateEvents.MarkSaved(document);
        return true;
    }

    public async Task<IReadOnlyList<long>> GetPendingDocumentIdsAsync(int batchSize, DateTime nowUtc,
        int? minPendingAgeSeconds = null, CancellationToken ct = default)
        // 只扫描「启用且未软删」知识库：停用库不会被索引器 Claim（IndexAsync 直接返回），
        // 若仍进入批次会按最近活动时间排序长期占满前 N 条，把启用库的新文档饿死。
        // 传入最小滞留时长时只捞超时未派发的 Pending 文档，避免兜底轮询抢走事件驱动刚落库的请求。
        // 新建文档只有 create_time、update_time 为 NULL（审计 AOP 仅在更新时写 update_time），
        // 故用 COALESCE(update_time, create_time) 判定滞留时长与排序，避免从未更新的 Pending 行被 SQL 的 NULL 比较漏掉。
    {
        var query = fsql.Select<AiKnowledgeDocument, AiKnowledgeBase>()
            .InnerJoin((document, knowledge) => document.KnowledgeId == knowledge.Id)
            .Where((document, knowledge) => knowledge.Status == AiKnowledgeStatus.Enabled
                                            && knowledge.DelFlag == "0");
        if (minPendingAgeSeconds == null)
        {
            query = query.Where((document, knowledge) =>
                document.Status == AiKnowledgeDocumentStatus.Pending
                || (document.Status == AiKnowledgeDocumentStatus.Processing
                    && document.LeaseUntil <= nowUtc));
        }
        else
        {
            var cutoff = nowUtc.AddSeconds(-Math.Max(0, minPendingAgeSeconds.Value));
            query = query.Where((document, knowledge) =>
                (document.Status == AiKnowledgeDocumentStatus.Pending
                    && (document.UpdateTime ?? document.CreateTime) <= cutoff)
                || (document.Status == AiKnowledgeDocumentStatus.Processing
                    && document.LeaseUntil <= nowUtc));
        }

        return await query
            .OrderBy((document, knowledge) => document.UpdateTime ?? document.CreateTime)
            .OrderBy((document, knowledge) => document.Id)
            .Limit(batchSize)
            .ToListAsync((document, knowledge) => document.Id, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiKnowledgeReusableChunk>> ListReusableChunksAsync(long documentId,
        int generation, CancellationToken ct = default)
    {
        if (documentId <= 0 || generation <= 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == documentId && a.IndexGeneration == generation)
            .OrderBy(a => a.ChunkNo)
            .ToListAsync(a => new AiKnowledgeReusableChunk(a.ChunkNo, a.Content, a.TokenCount,
                a.StartPosition, a.EndPosition, a.Heading, a.HeadingLevel, a.Page, a.Top, a.Left, a.ParentKey,
                a.IsVisible, a.PrefixText, a.Keywords, a.Questions, a.SemanticSource, a.SemanticDescription,
                a.Summary, a.SourceKind, a.PipelineVersionId, a.MediaRefsJson, a.EmbeddingInputJson,
                a.Vector, a.VectorStatus, a.VectorReasonCode, a.VectorDimension, a.ContentKind), ct);
    }

    /// <inheritdoc />
    public async Task SetProofreadStatusAsync(long documentId, string proofreadStatus, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == documentId).FirstAsync(ct);
        if (document is null)
        {
            return;
        }
        document.SetProofreadStatus(proofreadStatus, nowUtc);
        await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.ProofreadStatus, document.ProofreadStatus)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == document.Id)
            .ExecuteAffrowsAsync(ct);
    }

    /// <inheritdoc />
    public async Task AcceptProofreadPublishAsync(long documentId, bool isActive, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == documentId).FirstAsync(ct);
        if (document is null)
        {
            return;
        }
        document.AcceptProofreadPublish(isActive, nowUtc);
        await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.ProofreadStatus, document.ProofreadStatus)
            .Set(a => a.ProofreadSyncStatus, document.ProofreadSyncStatus)
            .Set(a => a.ProofreadSyncError, document.ProofreadSyncError)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == document.Id)
            .ExecuteAffrowsAsync(ct);
    }
}
