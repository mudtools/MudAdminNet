using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.DocumentLibrary.Domain;

namespace MudAdmin.Modules.DocumentLibrary.Application.Ports;

public interface IDocumentAccessChecker
{
    Task CheckAsync(LoginUser user, long documentId, string action, bool includeDeleted = false,
        CancellationToken ct = default);

    Task<ISelect<Document>> ApplyVisibilityAsync(LoginUser user, string action, bool includeDeleted = false,
        CancellationToken ct = default);

    Task<IReadOnlyDictionary<long, DocumentAllowedActions>> ResolveAllowedActionsAsync(
        LoginUser user, IReadOnlyCollection<Document> documents, CancellationToken ct = default);

    Task EnsureAclManagerAsync(LoginUser user, Document document, CancellationToken ct = default);
}

public interface IDocumentRepository
{
    Task<Document> GetAsync(long id, bool includeDeleted = false, CancellationToken ct = default);
    Task<Document> GetForUpdateAsync(long id, bool includeDeleted = false, CancellationToken ct = default);
    Task<Document> GetAsync(long id, CancellationToken ct);
    Task AddAsync(Document document, CancellationToken ct = default);
    Task<bool> UpdateAsync(Document document, DateTime nowUtc, CancellationToken ct = default);
    Task ReplaceTagsAsync(long documentId, IReadOnlyCollection<long> tagIds, CancellationToken ct = default);
    Task<bool> PurgeAsync(Document document, CancellationToken ct = default);
    Task<IReadOnlyList<long>> ListExpiredDeletedIdsAsync(DateTime beforeUtc, int batchSize,
        CancellationToken ct = default);
    Task<IReadOnlyList<long>> ListDeletedIdsAsync(int batchSize, CancellationToken ct = default);
}

public interface IDocumentCategoryRepository
{
    Task<IReadOnlyList<DocumentCategory>> ListAsync(CancellationToken ct = default);
    Task<DocumentCategory?> GetAsync(long id, CancellationToken ct = default);
    Task AddAsync(DocumentCategory category, CancellationToken ct = default);
    Task<bool> UpdateAsync(DocumentCategory category, DateTime nowUtc, CancellationToken ct = default);
    Task<bool> DeleteAsync(DocumentCategory category, CancellationToken ct = default);
    Task<bool> HasDocumentsAsync(long categoryId, CancellationToken ct = default);
    Task<bool> HasChildrenAsync(long categoryId, CancellationToken ct = default);
}

public interface IDocumentTagRepository
{
    Task<(IReadOnlyList<DocumentTag> Rows, int Total)> PageAsync(int pageNum, int pageSize, string? keyword,
        CancellationToken ct = default);
    Task<DocumentTag> GetAsync(long id, CancellationToken ct = default);
    Task<DocumentTag> GetByNameAsync(string name, CancellationToken ct = default);
    Task AddAsync(DocumentTag tag, CancellationToken ct = default);
    Task<bool> UpdateAsync(DocumentTag tag, DateTime nowUtc, CancellationToken ct = default);
    Task<bool> DeleteAsync(DocumentTag tag, CancellationToken ct = default);
    Task<bool> HasBindingsAsync(long tagId, CancellationToken ct = default);
}

public interface IDocumentShareRepository
{
    Task<DocumentShare> GetAsync(long id, CancellationToken ct = default);
    Task<DocumentShare?> GetByCodeAsync(string code, CancellationToken ct = default);
    Task AddAsync(DocumentShare share, CancellationToken ct = default);
    Task<bool> UpdateAsync(DocumentShare share, DateTime nowUtc, CancellationToken ct = default);
    Task<bool> DeleteAsync(long id, CancellationToken ct = default);
    Task<bool> CancelActiveByDocumentAsync(long documentId, long operatorId, DateTime nowUtc,
        CancellationToken ct = default);
    Task<(IReadOnlyList<DocumentShare> Rows, int Total)> PageVisibleAsync(
        IReadOnlyCollection<long> visibleDocumentIds, int pageNum, int pageSize, long? documentId,
        string? documentName, string? shareCode, IReadOnlyCollection<long> categoryIds, string? status,
        DateTime nowUtc, CancellationToken ct = default);
    Task<bool> TryIncrementVisitAsync(long shareId, DateTime nowUtc, CancellationToken ct = default);
}

public interface IDocumentAccessLogRepository
{
    Task AddAsync(DocumentAccessLog log, CancellationToken ct = default);
    Task<int> CleanupAsync(DateTime beforeUtc, int batchSize, CancellationToken ct = default);

    Task<(IReadOnlyList<DocumentAccessLog> Rows, int Total)> PageVisibleAsync(
        IReadOnlyCollection<long> visibleDocumentIds, int pageNum, int pageSize, long? documentId,
        long? userId, string? action, DateTime? beginUtc, DateTime? endUtc, CancellationToken ct = default);

    /// <summary>最近访问过的文档 ID（预览/下载），按时间倒序去重。</summary>
    Task<IReadOnlyList<long>> ListRecentDocumentIdsAsync(long userId, int take, CancellationToken ct = default);
}

public interface IDocumentFavoriteRepository
{
    Task<bool> AddAsync(long documentId, long userId, DateTime nowUtc, CancellationToken ct = default);
    Task<bool> RemoveAsync(long documentId, long userId, CancellationToken ct = default);
    Task<IReadOnlyList<long>> ListDocumentIdsAsync(long userId, CancellationToken ct = default);
}
