using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed partial class AiKnowledgeRepository(
    IFreeSql fsql,
    TimeProvider timeProvider,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IDocumentKnowledgeImportGuard documentImportGuard,
    IOptions<AiRagOptions> ragOptions) : IAiKnowledgeRepository
{
    private const string PermissionKey = "ai:knowledge:list";

    public async Task<AiKnowledgeRow?> GetAsync(long id, CancellationToken ct = default)
    {
        var select = await ApplyPermissionsAsync(fsql.Select<AiKnowledgeRow>().Where(a => a.Id == id), ct);
        return await select.FirstAsync(ct);
    }

    public async Task AddAsync(AiKnowledgeRow entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(AiKnowledgeRow entity, bool embeddingModelChanged, DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(entity.Id, ct))
        {
            return false;
        }
        var currentVersion = entity.Version ?? 1;
        var affected = await fsql.Update<AiKnowledgeRow>()
            .Set(a => a.Name, entity.Name)
            .Set(a => a.Description, entity.Description)
            .Set(a => a.EmbeddingModelKey, entity.EmbeddingModelKey)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        if (embeddingModelChanged)
        {
            await fsql.Update<AiKnowledgeDocument>()
                .Set(a => a.Status, AiKnowledgeDocumentStatus.Pending)
                .Set(a => new AiKnowledgeDocument
                {
                    IndexGeneration = a.IndexGeneration + 1,
                    Version = (a.Version ?? 1) + 1,
                    VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                    VectorSyncError = null
                })
                .Set(a => a.Attempts, 0)
                .Set(a => a.LeaseUntil, null)
                .Set(a => a.LastError, null)
                .Set(a => a.ChunkCount, 0)
                .Set(a => a.IndexedAt, null)
                .Set(a => a.UpdateTime, nowUtc)
                .Where(a => a.KnowledgeId == entity.Id)
                .ExecuteAffrowsAsync(ct);
            await CreateDeleteTombstonesAsync(entity.Id, null, nowUtc,
                TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
            await SupersedeOutboxesAsync(entity.Id, null, ct);
        }
        entity.Version = currentVersion + 1;
        entity.UpdateTime = nowUtc;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<bool> DeleteAsync(AiKnowledgeRow entity, CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(entity.Id, ct))
        {
            return false;
        }
        var currentVersion = entity.Version ?? 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<AiKnowledgeRow>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Version = (a.Version ?? 1) + 1,
                LeaseUntil = null,
                UpdateTime = now
            })
            .Where(a => a.KnowledgeId == entity.Id)
            .ExecuteAffrowsAsync(ct);
        await CreateDeleteTombstonesAsync(entity.Id, null, now,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await SupersedeOutboxesAsync(entity.Id, null, ct);
        await fsql.Delete<AiKnowledgeChunk>().Where(a => a.KnowledgeId == entity.Id).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeDocument>().Where(a => a.KnowledgeId == entity.Id).ExecuteAffrowsAsync(ct);
        entity.DelFlag = "1";
        entity.Version = currentVersion + 1;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<AiKnowledgeDocument?> GetDocumentAsync(long id, CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<IReadOnlyList<AiKnowledgeEmbeddingTarget>> ListEmbeddingTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeRow>()
            .Where(a => ids.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .OrderBy(a => a.Id)
            .ToListAsync(a => new AiKnowledgeEmbeddingTarget(a.Id, a.EmbeddingModelKey), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeCitationRow>> ListReadyCitationRowsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default)
    {
        var ids = chunkIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, knowledge, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, knowledge, target) => chunk.KnowledgeId == knowledge.Id)
            .InnerJoin((chunk, document, knowledge, target) =>
                chunk.VectorTargetId == target.Id && target.Id == document.PublishedTargetId)
            .Where((chunk, document, knowledge, target) => ids.Contains(chunk.Id)
                && chunk.IndexGeneration == target.IndexGeneration
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && knowledge.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync((chunk, document, knowledge, target) => new AiKnowledgeCitationRow(
                chunk.Id, chunk.KnowledgeId, chunk.DocumentId, chunk.ChunkNo, chunk.Content,
                document.FileName, knowledge.Name), ct);
    }

    public async Task AddDocumentAsync(AiKnowledgeDocument entity, CancellationToken ct = default)
        => await fsql.Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task<int> ImportDocumentAsync(DocumentImportToKnowledgeRequestedEvent request, DateTime nowUtc,
        CancellationToken ct = default)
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
        var enabledIds = await fsql.Select<AiKnowledgeRow>()
            .Where(a => knowledgeIds.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync(a => a.Id, ct);
        var imported = 0;
        foreach (var knowledgeId in enabledIds)
        {
            var exists = await fsql.Select<AiKnowledgeDocument>()
                .Where(a => a.SourceDocumentId == request.DocumentId && a.KnowledgeId == knowledgeId)
                .AnyAsync(ct);
            if (exists)
            {
                continue;
            }
            var document = AiKnowledgeDocument.Create(knowledgeId, request.OssId, request.FileName,
                request.ContentType, request.FileSize, request.OperatorId, request.DocumentId);
            document.CreateBy = request.OperatorId;
            document.CreateTime = nowUtc;
            await fsql.Insert(document).ExecuteAffrowsAsync(ct);
            imported++;
        }
        return imported;
    }

    public async Task<bool> DeleteDocumentAsync(long knowledgeId, long documentId, CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(knowledgeId, ct))
        {
            return false;
        }
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var locked = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Version = (a.Version ?? 1) + 1,
                LeaseUntil = null,
                UpdateTime = now
            })
            .Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId)
            .ExecuteAffrowsAsync(ct);
        if (locked == 0)
        {
            return false;
        }
        await CreateDeleteTombstonesAsync(knowledgeId, documentId, now,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await SupersedeOutboxesAsync(knowledgeId, documentId, ct);
        await fsql.Delete<AiKnowledgeChunk>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        return await fsql.Delete<AiKnowledgeDocument>().Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId)
            .ExecuteAffrowsAsync(ct) > 0;
    }

    public async Task<bool> ReprocessAsync(long knowledgeId, long documentId, DateTime nowUtc,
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
        document.Reprocess(nowUtc);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, document.Status)
            .Set(a => a.IndexGeneration, document.IndexGeneration)
            .Set(a => a.Attempts, 0)
            .Set(a => a.LeaseUntil, null)
            .Set(a => a.LastError, null)
            .Set(a => a.ChunkCount, 0)
            .Set(a => a.IndexedAt, null)
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                VectorSyncError = null
            })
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
        await CreateUnpublishedDeleteTombstonesAsync(document.Id, document.PublishedTargetId, nowUtc,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await SupersedeOutboxesAsync(knowledgeId, documentId, ct);
        return true;
    }

    public async Task<IReadOnlyList<long>> GetPendingDocumentIdsAsync(int batchSize, DateTime nowUtc,
        CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Status == AiKnowledgeDocumentStatus.Pending
                        || (a.Status == AiKnowledgeDocumentStatus.Processing && a.LeaseUntil <= nowUtc))
            .OrderBy(a => a.UpdateTime).OrderBy(a => a.Id)
            .Limit(batchSize).ToListAsync(a => a.Id, ct);

    public async Task<AiKnowledgeIndexLease?> ClaimAsync(long documentId, DateTime nowUtc, int leaseMinutes,
        int maxAttempts, CancellationToken ct = default)
    {
        var leaseUntil = nowUtc.AddMinutes(leaseMinutes);
        // 秒级精度足以表达租约，并避免 SQLite 文本时间比较受亚秒精度影响。
        leaseUntil = new DateTime(leaseUntil.Ticks - leaseUntil.Ticks % TimeSpan.TicksPerSecond, leaseUntil.Kind);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Attempts = a.Attempts + 1,
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                VectorSyncError = null
            })
            .Set(a => a.LeaseUntil, leaseUntil)
            .Set(a => a.LastError, null)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == documentId && a.Attempts < maxAttempts
                        && (a.Status == AiKnowledgeDocumentStatus.Pending
                            || (a.Status == AiKnowledgeDocumentStatus.Processing && a.LeaseUntil <= nowUtc)))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            await fsql.Update<AiKnowledgeDocument>()
                .Set(a => a.Status, AiKnowledgeDocumentStatus.Failed)
                .Set(a => new AiKnowledgeDocument
                {
                    LastError = "索引已达到最大重试次数",
                    VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed,
                    VectorSyncError = "索引已达到最大重试次数"
                })
                .Set(a => a.LeaseUntil, null)
                .Set(a => new AiKnowledgeDocument { Version = a.Version + 1 })
                .Set(a => a.UpdateTime, nowUtc)
                .Where(a => a.Id == documentId && a.Attempts >= maxAttempts
                            && a.Status == AiKnowledgeDocumentStatus.Processing && a.LeaseUntil <= nowUtc)
                .ExecuteAffrowsAsync(ct);
            return null;
        }
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == documentId).FirstAsync(ct);
        // SQLite 等数据库可能截断时间精度，fencing token 必须使用实际读回的值。
        leaseUntil = document?.LeaseUntil ?? leaseUntil;
        return document is null ? null : new AiKnowledgeIndexLease(document.Id, document.KnowledgeId, document.OssId,
            document.FileName, document.ContentType, document.FileSize, document.IndexGeneration, document.Attempts,
            leaseUntil);
    }
    private async Task<bool> IsVisibleAsync(long id, CancellationToken ct)
    {
        var select = await ApplyPermissionsAsync(fsql.Select<AiKnowledgeRow>().Where(a => a.Id == id), ct);
        return await select.AnyAsync(ct);
    }

    private Task<ISelect<AiKnowledgeRow>> ApplyPermissionsAsync(ISelect<AiKnowledgeRow> select,
        CancellationToken ct)
        => select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.OwnerId, PermissionKey, ct);
}
