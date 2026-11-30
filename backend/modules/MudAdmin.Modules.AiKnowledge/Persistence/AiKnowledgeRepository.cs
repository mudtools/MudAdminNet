using FreeSql;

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

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed class AiKnowledgeRepository(
    IFreeSql fsql,
    TimeProvider timeProvider,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IDocumentKnowledgeImportGuard documentImportGuard) : IAiKnowledgeRepository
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
                    Version = a.Version + 1
                })
                .Set(a => a.Attempts, 0)
                .Set(a => a.LeaseUntil, null)
                .Set(a => a.LastError, null)
                .Set(a => a.ChunkCount, 0)
                .Set(a => a.IndexedAt, null)
                .Set(a => a.UpdateTime, nowUtc)
                .Where(a => a.KnowledgeId == entity.Id)
                .ExecuteAffrowsAsync(ct);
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
        await fsql.Delete<AiKnowledgeChunk>().Where(a => a.KnowledgeId == entity.Id).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeDocument>().Where(a => a.KnowledgeId == entity.Id).ExecuteAffrowsAsync(ct);
        entity.DelFlag = "1";
        entity.Version = currentVersion + 1;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public Task<AiKnowledgeDocument?> GetDocumentAsync(long id, CancellationToken ct = default)
        => fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == id).FirstAsync(ct);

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
        return await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow>()
            .InnerJoin<AiKnowledgeDocument>((chunk, document) => chunk.DocumentId == document.Id)
            .InnerJoin<AiKnowledgeRow>((chunk, knowledge) => chunk.KnowledgeId == knowledge.Id)
            .Where((chunk, document, knowledge) => ids.Contains(chunk.Id)
                                                     && document.Status == AiKnowledgeDocumentStatus.Ready
                                                     && knowledge.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync((chunk, document, knowledge) => new AiKnowledgeCitationRow(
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
        var exists = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId).AnyAsync(ct);
        if (!exists)
        {
            return false;
        }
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
            .Set(a => new AiKnowledgeDocument { Attempts = a.Attempts + 1 })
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
                .Set(a => a.LastError, "索引已达到最大重试次数")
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

    public async Task ReplaceChunksAsync(AiKnowledgeDocument document, IReadOnlyList<AiKnowledgeChunk> chunks,
        DateTime completedAtUtc, CancellationToken ct = default)
    {
        var currentVersion = document.Version ?? 1;
        var currentLeaseUntil = document.LeaseUntil;
        var currentGeneration = document.IndexGeneration;
        document.Complete(currentGeneration, chunks.Count, completedAtUtc);
        await fsql.Delete<AiKnowledgeChunk>().Where(a => a.DocumentId == document.Id).ExecuteAffrowsAsync(ct);
        if (chunks.Count > 0)
        {
            var inserted = await fsql.Insert(chunks.ToList()).ExecuteAffrowsAsync(ct);
            if (inserted != chunks.Count)
            {
                throw new ServiceException("知识分段写入数量不一致");
            }
        }
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Ready)
            .Set(a => a.ChunkCount, chunks.Count)
            .Set(a => a.IndexedAt, completedAtUtc)
            .Set(a => a.LeaseUntil, null)
            .Set(a => a.LastError, null)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, completedAtUtc)
            .Where(a => a.Id == document.Id && a.Version == currentVersion
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == currentGeneration
                        && a.LeaseUntil == currentLeaseUntil)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("文档索引租约或版本已变化，请重新索引");
        }
        document.Version = currentVersion + 1;
        document.UpdateTime = completedAtUtc;
    }

    public async Task<bool> FailAsync(AiKnowledgeIndexLease lease, string error, CancellationToken ct = default)
    {
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == lease.DocumentId).FirstAsync(ct);
        if (document is null || document.Status != AiKnowledgeDocumentStatus.Processing
                              || document.IndexGeneration != lease.Generation
                              || document.LeaseUntil != lease.LeaseUntil)
        {
            return false;
        }
        var currentVersion = document.Version ?? 1;
        document.Fail(lease.Generation, error);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Failed)
            .Set(a => a.LastError, document.LastError)
            .Set(a => a.LeaseUntil, null)
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == lease.DocumentId && a.Version == currentVersion
                        && a.Status == AiKnowledgeDocumentStatus.Processing
                        && a.IndexGeneration == lease.Generation && a.LeaseUntil == lease.LeaseUntil)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("文档索引租约或版本已变化");
        }
        document.Version = (document.Version ?? 1) + 1;
        return true;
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
