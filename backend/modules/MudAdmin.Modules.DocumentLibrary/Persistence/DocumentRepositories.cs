using FreeSql;

using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Persistence;

public sealed class DocumentRepository(IFreeSql fsql, TimeProvider timeProvider,
    ITransactionState transactionState) : IDocumentRepository
{
    public Task<Document> GetAsync(long id, bool includeDeleted = false, CancellationToken ct = default)
    {
        var select = fsql.Select<Document>().Where(a => a.Id == id);
        // 全局 DelFlag 过滤器会连带过滤回收站行，读取已删除文档时必须显式关闭。
        select = includeDeleted ? select.DisableGlobalFilter() : select.Where(a => a.DelFlag == "0");
        return select.FirstAsync(ct);
    }

    public async Task<Document> GetForUpdateAsync(long id, bool includeDeleted = false, CancellationToken ct = default)
    {
        if (!transactionState.IsActive)
        {
            throw new InvalidOperationException("文档锁定与彻底删除必须在事务内执行");
        }
        var select = fsql.Select<Document>().Where(a => a.Id == id);
        select = includeDeleted ? select.DisableGlobalFilter() : select.Where(a => a.DelFlag == "0");
        if (fsql.Ado.DataType == DataType.Sqlite)
        {
            var lockUpdate = fsql.Update<Document>().Where(a => a.Id == id);
            if (includeDeleted)
            {
                lockUpdate = lockUpdate.DisableGlobalFilter();
            }
            await lockUpdate.SetRaw("update_time = update_time").ExecuteAffrowsAsync(ct);
            return await select.FirstAsync(ct);
        }
        return await select.ForUpdate().FirstAsync(ct);
    }

    public Task<Document> GetAsync(long id, CancellationToken ct) => GetAsync(id, false, ct);

    public async Task AddAsync(Document document, CancellationToken ct = default)
    {
        await fsql.Insert(document).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(document);
    }

    public async Task<bool> UpdateAsync(Document document, DateTime nowUtc, CancellationToken ct = default)
    {
        var currentVersion = document.Version ?? 1;
        // 恢复操作要更新 del_flag=1 的行，必须关闭全局逻辑删除过滤器（CAS 条件仍由版本号保证）。
        var affected = await fsql.Update<Document>()
            .DisableGlobalFilter()
            .Set(a => a.Name, document.Name)
            .Set(a => a.CategoryId, document.CategoryId)
            .Set(a => a.Status, document.Status)
            .Set(a => a.DeletedBy, document.DeletedBy)
            .Set(a => a.DeletedTime, document.DeletedTime)
            .Set(a => a.DelFlag, document.DelFlag)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == document.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        document.Version = currentVersion + 1;
        document.UpdateTime = nowUtc;
        AggregateEvents.MarkSaved(document);
        return true;
    }

    public async Task ReplaceTagsAsync(long documentId, IReadOnlyCollection<long> tagIds,
        CancellationToken ct = default)
    {
        await fsql.Delete<DocumentTagBinding>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        var ids = tagIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }
        var rows = ids.Select(tagId => new DocumentTagBinding { DocumentId = documentId, TagId = tagId }).ToArray();
        await fsql.Insert(rows).ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> PurgeAsync(Document document, CancellationToken ct = default)
    {
        var currentVersion = document.Version ?? 1;
        var affected = await fsql.Delete<Document>()
            .DisableGlobalFilter()
            .Where(a => a.Id == document.Id && a.Version == currentVersion).ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        await fsql.Delete<DocumentTagBinding>().Where(a => a.DocumentId == document.Id).ExecuteAffrowsAsync(ct);
        await fsql.Delete<DocumentShare>().Where(a => a.DocumentId == document.Id).ExecuteAffrowsAsync(ct);
        await fsql.Delete<DocumentAccessLog>().Where(a => a.DocumentId == document.Id).ExecuteAffrowsAsync(ct);
        await fsql.Delete<DocumentFavorite>().Where(a => a.DocumentId == document.Id).ExecuteAffrowsAsync(ct);
        document.MarkPurged();
        AggregateEvents.MarkSaved(document);
        return true;
    }

    public async Task<IReadOnlyList<long>> ListExpiredDeletedIdsAsync(DateTime beforeUtc, int batchSize,
        CancellationToken ct = default)
        => await fsql.Select<Document>()
            .DisableGlobalFilter()
            .Where(a => a.DelFlag == "1" && a.DeletedTime != null && a.DeletedTime < beforeUtc)
            .OrderBy(a => a.DeletedTime).OrderBy(a => a.Id)
            .Limit(Math.Max(1, batchSize)).ToListAsync(a => a.Id, ct);

    public async Task<IReadOnlyList<long>> ListDeletedIdsAsync(int batchSize, CancellationToken ct = default)
        => await fsql.Select<Document>()
            .DisableGlobalFilter()
            .Where(a => a.DelFlag == "1")
            .OrderBy(a => a.Id)
            .Limit(Math.Max(1, batchSize)).ToListAsync(a => a.Id, ct);
}

public sealed class DocumentCategoryRepository(IFreeSql fsql, TimeProvider timeProvider)
    : IDocumentCategoryRepository
{
    public async Task<IReadOnlyList<DocumentCategory>> ListAsync(CancellationToken ct = default)
        => await fsql.Select<DocumentCategory>().OrderBy(a => a.Sort).OrderBy(a => a.Id).ToListAsync(ct);

    public Task<DocumentCategory?> GetAsync(long id, CancellationToken ct = default)
        => fsql.Select<DocumentCategory>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task AddAsync(DocumentCategory category, CancellationToken ct = default)
    {
        await fsql.Insert(category).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(category);
    }

    public async Task<bool> UpdateAsync(DocumentCategory category, DateTime nowUtc, CancellationToken ct = default)
    {
        var currentVersion = category.Version ?? 1;
        var affected = await fsql.Update<DocumentCategory>()
            .Set(a => a.ParentId, category.ParentId)
            .Set(a => a.Name, category.Name)
            .Set(a => a.Code, category.Code)
            .Set(a => a.Color, category.Color)
            .Set(a => a.Icon, category.Icon)
            .Set(a => a.Sort, category.Sort)
            .Set(a => a.Description, category.Description)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == category.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        category.Version = currentVersion + 1;
        category.UpdateTime = nowUtc;
        AggregateEvents.MarkSaved(category);
        return true;
    }

    public async Task<bool> DeleteAsync(DocumentCategory category, CancellationToken ct = default)
    {
        var affected = await fsql.Delete<DocumentCategory>().Where(a => a.Id == category.Id)
            .ExecuteAffrowsAsync(ct);
        if (affected > 0)
        {
            AggregateEvents.MarkSaved(category);
        }
        return affected > 0;
    }

    public Task<bool> HasDocumentsAsync(long categoryId, CancellationToken ct = default)
        // 统计必须包含回收站文档：否则文档全部删除后分类仍被删除，恢复时分类悬空。
        => fsql.Select<Document>().DisableGlobalFilter().Where(a => a.CategoryId == categoryId).AnyAsync(ct);

    public Task<bool> HasChildrenAsync(long categoryId, CancellationToken ct = default)
        => fsql.Select<DocumentCategory>().Where(a => a.ParentId == categoryId).AnyAsync(ct);
}

public sealed class DocumentTagRepository(IFreeSql fsql, TimeProvider timeProvider) : IDocumentTagRepository
{
    public async Task<(IReadOnlyList<DocumentTag> Rows, int Total)> PageAsync(int pageNum, int pageSize,
        string? keyword, CancellationToken ct = default)
    {
        var select = fsql.Select<DocumentTag>()
            .WhereIf(!string.IsNullOrWhiteSpace(keyword), a => a.Name.Contains(keyword!))
            .OrderBy(a => a.Name);
        var total = await select.CountAsync(ct);
        var rows = await select.Page(pageNum, pageSize).ToListAsync(ct);
        return (rows, checked((int)total));
    }

    public Task<DocumentTag> GetAsync(long id, CancellationToken ct = default)
        => fsql.Select<DocumentTag>().Where(a => a.Id == id).FirstAsync(ct);

    public Task<DocumentTag> GetByNameAsync(string name, CancellationToken ct = default)
        => fsql.Select<DocumentTag>().Where(a => a.Name == name).FirstAsync(ct);

    public async Task AddAsync(DocumentTag tag, CancellationToken ct = default)
    {
        await fsql.Insert(tag).ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> UpdateAsync(DocumentTag tag, DateTime nowUtc, CancellationToken ct = default)
    {
        var affected = await fsql.Update<DocumentTag>()
            .Set(a => a.Name, tag.Name).Set(a => a.Color, tag.Color).Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == tag.Id).ExecuteAffrowsAsync(ct);
        if (affected > 0)
        {
            tag.UpdateTime = nowUtc;
        }
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(DocumentTag tag, CancellationToken ct = default)
    {
        var affected = await fsql.Delete<DocumentTag>().Where(a => a.Id == tag.Id).ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public Task<bool> HasBindingsAsync(long tagId, CancellationToken ct = default)
        => fsql.Select<DocumentTagBinding>().Where(a => a.TagId == tagId).AnyAsync(ct);
}

public sealed class DocumentShareRepository(IFreeSql fsql, TimeProvider timeProvider) : IDocumentShareRepository
{
    public Task<DocumentShare> GetAsync(long id, CancellationToken ct = default)
        => fsql.Select<DocumentShare>().Where(a => a.Id == id).FirstAsync(ct);

    public Task<DocumentShare> GetByCodeAsync(string code, CancellationToken ct = default)
        => fsql.Select<DocumentShare>().Where(a => a.ShareCode == code).FirstAsync(ct);

    public async Task AddAsync(DocumentShare share, CancellationToken ct = default)
    {
        await fsql.Insert(share).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(share);
    }

    public async Task<bool> UpdateAsync(DocumentShare share, DateTime nowUtc, CancellationToken ct = default)
    {
        var currentVersion = share.Version ?? 1;
        var affected = await fsql.Update<DocumentShare>()
            .Set(a => a.CancelledBy, share.CancelledBy)
            .Set(a => a.CancelledTime, share.CancelledTime)
            .Set(a => a.ShareCode, share.ShareCode)
            .Set(a => a.ExpireTime, share.ExpireTime)
            .Set(a => a.MaxVisit, share.MaxVisit)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == share.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        share.Version = currentVersion + 1;
        share.UpdateTime = nowUtc;
        AggregateEvents.MarkSaved(share);
        return true;
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
        => await fsql.Delete<DocumentShare>().Where(a => a.Id == id).ExecuteAffrowsAsync(ct) > 0;

    public async Task<bool> CancelActiveByDocumentAsync(long documentId, long operatorId, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<DocumentShare>()
            .Set(a => a.CancelledBy, operatorId)
            .Set(a => a.CancelledTime, nowUtc)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.DocumentId == documentId && a.CancelledBy == null && a.CancelledTime == null)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<(IReadOnlyList<DocumentShare> Rows, int Total)> PageVisibleAsync(
        IReadOnlyCollection<long> visibleDocumentIds, int pageNum, int pageSize, long? documentId,
        string? documentName, string? shareCode, IReadOnlyCollection<long> categoryIds, string? status,
        DateTime nowUtc, CancellationToken ct = default)
    {
        if (visibleDocumentIds.Count == 0)
        {
            return ([], 0);
        }
        var visibleIds = visibleDocumentIds.ToArray();
        var categoryIdList = categoryIds.ToArray();
        var documentSelect = fsql.Select<Document>().Where(a => visibleIds.Contains(a.Id))
            .WhereIf(!string.IsNullOrWhiteSpace(documentName), a => a.Name.Contains(documentName!))
            .WhereIf(categoryIdList.Length > 0, a => categoryIdList.Contains(a.CategoryId));
        var documentIds = await documentSelect.ToListAsync(a => a.Id, ct);
        if (documentIds.Count == 0)
        {
            return ([], 0);
        }
        var select = fsql.Select<DocumentShare>().Where(a => documentIds.Contains(a.DocumentId))
            .WhereIf(documentId is > 0, a => a.DocumentId == documentId)
            .WhereIf(!string.IsNullOrWhiteSpace(shareCode), a => a.ShareCode.Contains(shareCode!));
        select = status?.Trim().ToLowerInvariant() switch
        {
            "active" => select.Where(a => a.CancelledBy == null && a.CancelledTime == null
                && a.ExpireTime > nowUtc && (a.MaxVisit == null || a.VisitCount < a.MaxVisit)),
            "cancelled" => select.Where(a => a.CancelledBy != null || a.CancelledTime != null),
            "expired" => select.Where(a => a.CancelledBy == null && a.CancelledTime == null
                && a.ExpireTime <= nowUtc),
            "limitreached" => select.Where(a => a.CancelledBy == null && a.CancelledTime == null
                && a.ExpireTime > nowUtc && a.MaxVisit != null && a.VisitCount >= a.MaxVisit),
            _ => select
        };
        var total = await select.CountAsync(ct);
        var rows = await select.OrderByDescending(a => a.CreateTime).OrderByDescending(a => a.Id)
            .Page(pageNum, pageSize).ToListAsync(ct);
        return (rows, checked((int)total));
    }

    public async Task<bool> TryIncrementVisitAsync(long shareId, DateTime nowUtc, CancellationToken ct = default)
    {
        var affected = await fsql.Update<DocumentShare>()
            .Set(a => a.VisitCount + 1)
            .Where(a => a.Id == shareId && a.CancelledBy == null && a.CancelledTime == null
                        && a.ExpireTime > nowUtc
                        && (a.MaxVisit == null || a.VisitCount < a.MaxVisit))
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }
}

public sealed class DocumentAccessLogRepository(IFreeSql fsql) : IDocumentAccessLogRepository
{
    public async Task AddAsync(DocumentAccessLog log, CancellationToken ct = default)
    {
        await fsql.Insert(log).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CleanupAsync(DateTime beforeUtc, int batchSize, CancellationToken ct = default)
    {
        var ids = await fsql.Select<DocumentAccessLog>().Where(a => a.CreateTime < beforeUtc)
            .OrderBy(a => a.Id).Limit(Math.Max(1, batchSize)).ToListAsync(a => a.Id, ct);
        return ids.Count == 0 ? 0 : await fsql.Delete<DocumentAccessLog>().Where(a => ids.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<(IReadOnlyList<DocumentAccessLog> Rows, int Total)> PageVisibleAsync(
        IReadOnlyCollection<long> visibleDocumentIds, int pageNum, int pageSize, long? documentId,
        long? userId, string? action, DateTime? beginUtc, DateTime? endUtc, CancellationToken ct = default)
    {
        if (visibleDocumentIds.Count == 0)
        {
            return ([], 0);
        }
        var ids = visibleDocumentIds.ToArray();
        var select = fsql.Select<DocumentAccessLog>()
            .Where(a => ids.Contains(a.DocumentId))
            .WhereIf(documentId is > 0, a => a.DocumentId == documentId)
            .WhereIf(userId is > 0, a => a.UserId == userId)
            .WhereIf(!string.IsNullOrWhiteSpace(action), a => a.Action == action)
            .WhereIf(beginUtc is not null, a => a.CreateTime >= beginUtc)
            .WhereIf(endUtc is not null, a => a.CreateTime <= endUtc);
        var total = await select.CountAsync(ct);
        var rows = await select.OrderByDescending(a => a.CreateTime).OrderByDescending(a => a.Id)
            .Page(pageNum, pageSize).ToListAsync(ct);
        return (rows, checked((int)total));
    }

    public async Task<IReadOnlyList<long>> ListRecentDocumentIdsAsync(long userId, int take,
        CancellationToken ct = default)
    {
        var limit = Math.Clamp(take, 1, 200) * 5;
        var rows = await fsql.Select<DocumentAccessLog>()
            .Where(a => a.UserId == userId && (a.Action == "Preview" || a.Action == "Download"))
            .OrderByDescending(a => a.CreateTime)
            .Limit(limit)
            .ToListAsync(a => new { a.DocumentId, a.CreateTime }, ct);
        return rows.Select(a => a.DocumentId).Distinct().Take(Math.Clamp(take, 1, 200)).ToArray();
    }
}

public sealed class DocumentFavoriteRepository(IFreeSql fsql) : IDocumentFavoriteRepository
{
    public async Task<bool> AddAsync(long documentId, long userId, DateTime nowUtc, CancellationToken ct = default)
    {
        var exists = await fsql.Select<DocumentFavorite>()
            .Where(a => a.DocumentId == documentId && a.UserId == userId).AnyAsync(ct);
        if (exists)
        {
            return false;
        }
        await fsql.Insert(new DocumentFavorite
        {
            DocumentId = documentId,
            UserId = userId,
            CreateTime = nowUtc
        }).ExecuteAffrowsAsync(ct);
        return true;
    }

    public async Task<bool> RemoveAsync(long documentId, long userId, CancellationToken ct = default)
        => await fsql.Delete<DocumentFavorite>()
            .Where(a => a.DocumentId == documentId && a.UserId == userId).ExecuteAffrowsAsync(ct) > 0;

    public async Task<IReadOnlyList<long>> ListDocumentIdsAsync(long userId, CancellationToken ct = default)
        => await fsql.Select<DocumentFavorite>().Where(a => a.UserId == userId)
            .OrderByDescending(a => a.CreateTime).OrderByDescending(a => a.Id)
            .ToListAsync(a => a.DocumentId, ct);
}
