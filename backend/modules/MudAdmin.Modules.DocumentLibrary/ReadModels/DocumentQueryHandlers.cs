using FreeSql;
using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.DocumentLibrary.ReadModels;

public sealed class GetDocumentPageQueryHandler(
    IFreeSql fsql,
    IDocumentCategoryRepository categories,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeImportReader importReader,
    IDocumentFavoriteRepository favorites,
    IDocumentAccessLogRepository accessLogs,
    ICurrentUser currentUser) : IQueryHandler<GetDocumentPageQuery, PageResult<DocumentVo>>
{
    public async ValueTask<PageResult<DocumentVo>> Handle(GetDocumentPageQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: cancellationToken);
        select = select.WhereIf(!string.IsNullOrWhiteSpace(query.Page.Keyword),
                a => a.Name.Contains(query.Page.Keyword!) || a.Code.Contains(query.Page.Keyword!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Page.Status), a => a.Status == query.Page.Status);

        if (query.Page.CategoryId is > 0)
        {
            var all = await categories.ListAsync(cancellationToken);
            var ids = DocumentCategoryTree.Descendants(all, query.Page.CategoryId.Value);
            select = select.Where(a => ids.Contains(a.CategoryId));
        }
        if (query.Page.TagIds.Count > 0)
        {
            var tagIds = query.Page.TagIds.Distinct().ToArray();
            var bindings = await fsql.Select<DocumentTagBinding>().Where(a => tagIds.Contains(a.TagId))
                .ToListAsync(cancellationToken);
            var ids = bindings.GroupBy(a => a.DocumentId)
                .Where(a => a.Select(b => b.TagId).Distinct().Count() == tagIds.Length)
                .Select(a => a.Key).ToArray();
            select = select.Where(a => ids.Contains(a.Id));
        }

        // 业务端范围：我的/共享给我/收藏/最近；管理端不传 scope，等同全部。
        var scope = query.Page.Scope?.Trim().ToLowerInvariant();
        IReadOnlyList<long>? orderedIds = null;
        switch (scope)
        {
            case "mine":
                select = select.Where(a => a.OwnerId == user.UserId);
                break;
            case "shared":
                select = select.Where(a => a.OwnerId != user.UserId);
                break;
            case "favorite":
                // 收藏按收藏时间倒序，随后与最近访问共用内存排序分页。
                orderedIds = await favorites.ListDocumentIdsAsync(user.UserId!.Value, cancellationToken);
                select = select.Where(a => orderedIds.Contains(a.Id));
                break;
            case "recent":
                orderedIds = await accessLogs.ListRecentDocumentIdsAsync(user.UserId!.Value, 200, cancellationToken);
                select = select.Where(a => orderedIds.Contains(a.Id));
                break;
        }

        var page = PageRequest.Of(query.Page);
        List<Document> rows;
        int total;
        if (orderedIds is { Count: > 0 })
        {
            // 收藏/最近访问必须保持业务顺序，先用 ID 顺序在内存中排序再分页。
            var all = await select.ToListAsync(cancellationToken);
            var orderMap = orderedIds.Select((id, index) => (id, index)).ToDictionary(a => a.id, a => a.index);
            var ordered = all.Where(a => orderMap.ContainsKey(a.Id))
                .OrderBy(a => orderMap[a.Id]).ToList();
            total = ordered.Count;
            rows = ordered.Skip((page.PageNum - 1) * page.PageSize).Take(page.PageSize).ToList();
        }
        else
        {
            total = checked((int)await select.CountAsync(cancellationToken));
            foreach (var order in OrderByMapper.Map<Document>(page))
            {
                select = select.OrderByPropertyName(order.Column, order.Ascending);
            }
            rows = await select.OrderByDescending(a => a.UpdateTime).OrderByDescending(a => a.Id)
                .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);
        }

        var items = await DocumentMapping.MapAsync(rows, fsql, importReader, cancellationToken);
        var actions = await accessChecker.ResolveAllowedActionsAsync(user, rows, cancellationToken);
        DocumentMapping.ApplyAllowedActions(items, actions);
        var favoriteSet = (await favorites.ListDocumentIdsAsync(user.UserId!.Value, cancellationToken)).ToHashSet();
        foreach (var item in items)
        {
            item.Favorite = favoriteSet.Contains(item.Id);
        }
        return PageResult.Build(items, total);
    }
}

public sealed class GetDocumentQueryHandler(
    IFreeSql fsql,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeImportReader importReader,
    ICurrentUser currentUser) : IQueryHandler<GetDocumentQuery, DocumentVo?>
{
    public async ValueTask<DocumentVo?> Handle(GetDocumentQuery query, CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: cancellationToken);
        var document = await select.Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (document is null)
        {
            throw new NotPermissionException("无权访问该文档");
        }
        var vo = await DocumentMapping.MapAsync(document, fsql, importReader, cancellationToken);
        var actions = await accessChecker.ResolveAllowedActionsAsync(user, [document], cancellationToken);
        DocumentMapping.ApplyAllowedActions([vo], actions);
        return vo;
    }
}

public sealed class GetCategoryTreeQueryHandler(IDocumentCategoryRepository repository)
    : IQueryHandler<GetCategoryTreeQuery, IReadOnlyList<DocumentCategoryVo>>
{
    public ValueTask<IReadOnlyList<DocumentCategoryVo>> Handle(GetCategoryTreeQuery query,
        CancellationToken cancellationToken) => new(DocumentCategoryTree.Build(repository, cancellationToken));
}

public sealed class GetTagPageQueryHandler(
    IFreeSql fsql,
    IDocumentTagRepository repository) : IQueryHandler<GetTagPageQuery, PageResult<DocumentTagVo>>
{
    public async ValueTask<PageResult<DocumentTagVo>> Handle(GetTagPageQuery query,
        CancellationToken cancellationToken)
    {
        var page = PageRequest.Of(query.Page);
        var (rows, total) = await repository.PageAsync(page.PageNum, page.PageSize, query.Keyword, cancellationToken);
        var ids = rows.Select(a => a.Id).ToArray();
        var bindingRows = await fsql.Select<DocumentTagBinding>().Where(a => ids.Contains(a.TagId))
            .ToListAsync(cancellationToken);
        var countMap = bindingRows.GroupBy(a => a.TagId).ToDictionary(a => a.Key, a => a.Count());
        return PageResult.Build(rows.Select(a => new DocumentTagVo
        {
            Id = a.Id,
            Name = a.Name,
            Color = a.Color,
            UseCount = countMap.TryGetValue(a.Id, out var count) ? count : 0,
            CreateTime = a.CreateTime,
            UpdateTime = a.UpdateTime
        }).ToList(), total);
    }
}

public sealed class GetRecyclePageQueryHandler(
    IFreeSql fsql,
    IDocumentCategoryRepository categories,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeImportReader importReader,
    ICurrentUser currentUser) : IQueryHandler<GetRecyclePageQuery, PageResult<DocumentVo>>
{
    public async ValueTask<PageResult<DocumentVo>> Handle(GetRecyclePageQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, true, cancellationToken);
        select = select.Where(a => a.DelFlag == "1")
            .WhereIf(!string.IsNullOrWhiteSpace(query.Page.Keyword),
                a => a.Name.Contains(query.Page.Keyword!) || a.Code.Contains(query.Page.Keyword!));
        if (query.Page.CategoryId is > 0)
        {
            var ids = DocumentCategoryTree.Descendants(await categories.ListAsync(cancellationToken),
                query.Page.CategoryId.Value);
            select = select.Where(a => ids.Contains(a.CategoryId));
        }
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.DeletedTime).Page(page.PageNum, page.PageSize)
            .ToListAsync(cancellationToken);
        var items = await DocumentMapping.MapAsync(rows, fsql, importReader, cancellationToken);
        return PageResult.Build(items, total);
    }
}

public sealed class GetPermissionPageQueryHandler(
    IFreeSql fsql,
    IDocumentCategoryRepository categories,
    IDocumentAccessChecker accessChecker,
    IDocumentKnowledgeImportReader importReader,
    ICurrentUser currentUser) : IQueryHandler<GetPermissionPageQuery, PageResult<DocumentVo>>
{
    public async ValueTask<PageResult<DocumentVo>> Handle(GetPermissionPageQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: cancellationToken);
        select = select.WhereIf(!string.IsNullOrWhiteSpace(query.Page.Keyword),
                a => a.Name.Contains(query.Page.Keyword!) || a.Code.Contains(query.Page.Keyword!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Page.Status), a => a.Status == query.Page.Status);

        if (query.Page.CategoryId is > 0)
        {
            var ids = DocumentCategoryTree.Descendants(await categories.ListAsync(cancellationToken),
                query.Page.CategoryId.Value);
            select = select.Where(a => ids.Contains(a.CategoryId));
        }
        if (query.Page.TagIds.Count > 0)
        {
            var tagIds = query.Page.TagIds.Distinct().ToArray();
            var bindings = await fsql.Select<DocumentTagBinding>().Where(a => tagIds.Contains(a.TagId))
                .ToListAsync(cancellationToken);
            var ids = bindings.GroupBy(a => a.DocumentId)
                .Where(a => a.Select(b => b.TagId).Distinct().Count() == tagIds.Length)
                .Select(a => a.Key).ToArray();
            select = select.Where(a => ids.Contains(a.Id));
        }

        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        foreach (var order in OrderByMapper.Map<Document>(page))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderByDescending(a => a.Id)
            .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);
        var items = await DocumentMapping.MapAsync(rows, fsql, importReader, cancellationToken);
        var actions = await accessChecker.ResolveAllowedActionsAsync(user, rows, cancellationToken);
        DocumentMapping.ApplyAllowedActions(items, actions);
        return PageResult.Build(items, total);
    }
}

public sealed class GetDocumentGrantsQueryHandler(
    IDocumentRepository repository,
    IDocumentAccessChecker accessChecker,
    IResourceGrantService grants,
    ICurrentUser currentUser) : IQueryHandler<GetDocumentGrantsQuery, ResourceGrantConfigVo>
{
    public async ValueTask<ResourceGrantConfigVo> Handle(GetDocumentGrantsQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var document = await repository.GetAsync(query.DocumentId, cancellationToken)
                     ?? throw new ServiceException("文档不存在");
        await accessChecker.CheckAsync(user, query.DocumentId, DocumentActions.View, ct: cancellationToken);
        var items = await grants.ListAsync(DocumentResourceAccess.ResourceType, query.DocumentId, cancellationToken);
        return new ResourceGrantConfigVo
        {
            ResourceType = DocumentResourceAccess.ResourceType,
            ResourceId = query.DocumentId,
            Version = document.Version ?? 1,
            Items =
            [
                .. items.Select(a => new ResourceGrantItemVo
                {
                    SubjectType = a.SubjectType,
                    SubjectId = a.SubjectId,
                    Actions = a.Actions
                })
            ]
        };
    }
}

public sealed class GetSharePageQueryHandler(
    IFreeSql fsql,
    IDocumentShareRepository shares,
    IDocumentCategoryRepository categories,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IQueryHandler<GetSharePageQuery, PageResult<DocumentShareVo>>
{
    public async ValueTask<PageResult<DocumentShareVo>> Handle(GetSharePageQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        // 分享管理只展示"当前用户具备文档级分享动作"的文档分享：
        // 写动作分支只认所有者或显式 Share 授权，不叠加部门数据范围，
        // 与"创建分享需 Share 权限"的口径一致，避免仅查看者读取完整分享码。
        var visible = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.Share, ct: cancellationToken);
        var visibleIds = await visible.ToListAsync(a => a.Id, cancellationToken);
        var categoryList = await categories.ListAsync(cancellationToken);
        IReadOnlyList<long> categoryIds = query.Page.CategoryId is > 0
            ? DocumentCategoryTree.Descendants(categoryList, query.Page.CategoryId.Value)
            : Array.Empty<long>();
        var page = PageRequest.Of(query.Page);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var (rows, total) = await shares.PageVisibleAsync(visibleIds, page.PageNum, page.PageSize,
            query.Page.DocumentId, query.Page.DocumentName, query.Page.ShareCode, categoryIds,
            query.Page.Status, now, cancellationToken);
        var documentIds = rows.Select(a => a.DocumentId).Distinct().ToArray();
        var documents = await fsql.Select<Document>().Where(a => documentIds.Contains(a.Id))
            .ToListAsync(cancellationToken);
        var documentMap = documents.ToDictionary(a => a.Id);
        var categoryMap = categoryList.ToDictionary(a => a.Id);
        return PageResult.Build(rows.Select(a =>
        {
            documentMap.TryGetValue(a.DocumentId, out var document);
            categoryMap.TryGetValue(document?.CategoryId ?? 0, out var category);
            return new DocumentShareVo
            {
                Id = a.Id,
                DocumentId = a.DocumentId,
                DocumentName = document?.Name ?? "",
                CategoryId = document?.CategoryId ?? 0,
                CategoryName = category?.Name,
                CreateBy = a.CreateBy,
                ShareCode = a.ShareCode,
                HasPassword = a.PasswordHash is not null,
                ExpireTime = a.ExpireTime,
                VisitCount = a.VisitCount,
                MaxVisit = a.MaxVisit,
                IsCancelled = a.IsCancelled,
                IsExpired = a.IsExpired(now),
                IsExhausted = a.IsExhausted,
                Version = a.Version ?? 1,
                CreateTime = a.CreateTime
            };
        }).ToList(), total);
    }
}

public sealed class ResolveShareQueryHandler(
    IDocumentShareRepository shares,
    IDocumentRepository documents,
    IPasswordVerifier passwordVerifier,
    TimeProvider timeProvider) : IQueryHandler<ResolveShareQuery, DocumentShareResolveVo>
{
    public async ValueTask<DocumentShareResolveVo> Handle(ResolveShareQuery query,
        CancellationToken cancellationToken)
    {
        var share = await shares.GetByCodeAsync(query.Body.Code, cancellationToken)
                    ?? throw new ServiceException("分享不存在");
        share.EnsureAccessible(timeProvider.GetUtcNow().UtcDateTime);
        if (share.PasswordHash is not null)
        {
            // 未提交提取码时只回传"需要提取码"的信号，不泄露文件元数据；
            // 提交了但校验失败才算错误，页面因此不会在首屏误报"提取码错误"。
            if (string.IsNullOrEmpty(query.Body.Password))
            {
                return new DocumentShareResolveVo { RequiresPassword = true, ExpireTime = share.ExpireTime };
            }
            if (!passwordVerifier.Verify(share.PasswordHash, query.Body.Password))
            {
                throw new ServiceException("提取码错误");
            }
        }
        var document = await documents.GetAsync(share.DocumentId, cancellationToken)
                       ?? throw new ServiceException("文档已下线或不可分享");
        if (document.Status != DocumentStatuses.Published)
        {
            throw new ServiceException("文档已下线或不可分享");
        }
        return new DocumentShareResolveVo
        {
            FileName = document.GetDownloadFileName(),
            FileSuffix = document.FileSuffix,
            ContentType = document.ContentType,
            FileSize = document.FileSize,
            RequiresPassword = share.PasswordHash is not null,
            ExpireTime = share.ExpireTime
        };
    }
}

public sealed class GetDocumentOverviewQueryHandler(
    IFreeSql fsql,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IQueryHandler<GetDocumentOverviewQuery, DocumentOverviewVo>
{
    public async ValueTask<DocumentOverviewVo> Handle(GetDocumentOverviewQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: cancellationToken);
        var documentIds = await select.ToListAsync(a => a.Id, cancellationToken);
        var todayFrom = DocumentReportClock.Utc8DayStart(now);
        var todayTo = todayFrom.AddDays(1);
        var (rangeFrom, rangeTo) = DocumentReportClock.ResolveRange(query.Range, now, 7);
        var documentCount = await select.CountAsync(cancellationToken);
        var totalSize = await select.SumAsync(a => a.FileSize, cancellationToken);
        var todayUploadCount = await select
            .Where(a => a.CreateTime >= todayFrom && a.CreateTime < todayTo)
            .CountAsync(cancellationToken);
        var todayAccessCount = documentIds.Count == 0 ? 0 : await fsql.Select<DocumentAccessLog>()
            .Where(a => documentIds.Contains(a.DocumentId) && a.CreateTime >= todayFrom && a.CreateTime < todayTo)
            .CountAsync(cancellationToken);
        var rangeUploadCount = await select
            .Where(a => a.CreateTime >= rangeFrom && a.CreateTime < rangeTo)
            .CountAsync(cancellationToken);
        var rangeAccessCount = documentIds.Count == 0 ? 0 : await fsql.Select<DocumentAccessLog>()
            .Where(a => documentIds.Contains(a.DocumentId) && a.CreateTime >= rangeFrom && a.CreateTime < rangeTo)
            .CountAsync(cancellationToken);
        var activeShareCount = documentIds.Count == 0 ? 0 : await fsql.Select<DocumentShare>()
            .Where(a => documentIds.Contains(a.DocumentId) && a.CancelledBy == null && a.CancelledTime == null
                && a.ExpireTime > now && (a.MaxVisit == null || a.VisitCount < a.MaxVisit))
            .CountAsync(cancellationToken);
        var recycleSelect = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, true,
            cancellationToken);
        var recycleCount = await recycleSelect.Where(a => a.DelFlag == "1").CountAsync(cancellationToken);
        return new DocumentOverviewVo
        {
            DocumentCount = checked((int)documentCount),
            TotalSize = checked((long)totalSize),
            TodayUploadCount = checked((int)todayUploadCount),
            TodayAccessCount = checked((int)todayAccessCount),
            UploadCount = checked((int)rangeUploadCount),
            AccessCount = checked((int)rangeAccessCount),
            ActiveShareCount = checked((int)activeShareCount),
            RecycleCount = checked((int)recycleCount)
        };
    }
}

public sealed class GetDocumentByTypeQueryHandler(
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IQueryHandler<GetDocumentByTypeQuery, IReadOnlyList<DocumentTypeReportItemVo>>
{
    public async ValueTask<IReadOnlyList<DocumentTypeReportItemVo>> Handle(GetDocumentByTypeQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: cancellationToken);
        var range = DocumentReportClock.TryResolveRange(query.Range, timeProvider.GetUtcNow().UtcDateTime);
        if (range is { } value)
        {
            select = select.Where(a => a.CreateTime >= value.From && a.CreateTime < value.To);
        }
        var rows = await select.ToListAsync(a => new { a.FileSuffix, a.FileSize }, cancellationToken);
        return rows.GroupBy(a => a.FileSuffix.TrimStart('.'))
            .Select(a => new DocumentTypeReportItemVo
            {
                FileSuffix = a.Key,
                DocumentCount = a.Count(),
                TotalSize = a.Sum(x => x.FileSize)
            })
            .OrderByDescending(a => a.DocumentCount).ThenBy(a => a.FileSuffix).ToArray();
    }
}

public sealed class GetDocumentByCategoryQueryHandler(
    IDocumentCategoryRepository categories,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IQueryHandler<GetDocumentByCategoryQuery, IReadOnlyList<DocumentCategoryReportItemVo>>
{
    public async ValueTask<IReadOnlyList<DocumentCategoryReportItemVo>> Handle(GetDocumentByCategoryQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: cancellationToken);
        var range = DocumentReportClock.TryResolveRange(query.Range, timeProvider.GetUtcNow().UtcDateTime);
        if (range is { } value)
        {
            select = select.Where(a => a.CreateTime >= value.From && a.CreateTime < value.To);
        }
        var rows = await select.ToListAsync(a => new { a.CategoryId, a.FileSize }, cancellationToken);
        var categoryMap = (await categories.ListAsync(cancellationToken)).ToDictionary(a => a.Id);
        return rows.GroupBy(a => a.CategoryId)
            .Select(a => new DocumentCategoryReportItemVo
            {
                CategoryId = a.Key,
                CategoryName = categoryMap.TryGetValue(a.Key, out var category) ? category.Name : "未分类",
                DocumentCount = a.Count(),
                TotalSize = a.Sum(x => x.FileSize)
            })
            .OrderByDescending(a => a.DocumentCount).ThenBy(a => a.CategoryId).ToArray();
    }
}

public sealed class GetDocumentTrendQueryHandler(
    IFreeSql fsql,
    IDocumentAccessChecker accessChecker,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : IQueryHandler<GetDocumentTrendQuery, IReadOnlyList<DocumentTrendPointVo>>
{
    public async ValueTask<IReadOnlyList<DocumentTrendPointVo>> Handle(GetDocumentTrendQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var (from, to) = DocumentReportClock.ResolveRange(query.Range, now, 7);
        var select = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: cancellationToken);
        var uploadTimes = await select.Where(a => a.CreateTime >= from && a.CreateTime < to)
            .ToListAsync(a => a.CreateTime, cancellationToken);
        var documentIds = await select.ToListAsync(a => a.Id, cancellationToken);
        List<DateTime> accessTimes = documentIds.Count == 0
            ? []
            : await fsql.Select<DocumentAccessLog>()
                .Where(a => documentIds.Contains(a.DocumentId) && a.CreateTime >= from && a.CreateTime < to)
                .ToListAsync(a => a.CreateTime, cancellationToken);
        var uploadMap = uploadTimes.Where(x => x.HasValue)
            .GroupBy(x => DocumentReportClock.Utc8Date(x!.Value)).ToDictionary(a => a.Key, a => a.Count());
        var accessMap = accessTimes.GroupBy(x => DocumentReportClock.Utc8Date(x))
            .ToDictionary(a => a.Key, a => a.Count());
        var result = new List<DocumentTrendPointVo>();
        var day = DocumentReportClock.Utc8Date(from);
        var endDay = DocumentReportClock.Utc8Date(to);
        while (day < endDay)
        {
            result.Add(new DocumentTrendPointVo
            {
                Date = day,
                UploadCount = uploadMap.GetValueOrDefault(day),
                AccessCount = accessMap.GetValueOrDefault(day)
            });
            day = day.AddDays(1);
        }
        return result;
    }
}

public sealed class GetDocumentAccessLogPageQueryHandler(
    IFreeSql fsql,
    IDocumentAccessChecker accessChecker,
    IDocumentAccessLogRepository accessLogs,
    ICurrentUser currentUser) : IQueryHandler<GetDocumentAccessLogPageQuery, PageResult<DocumentAccessLogVo>>
{
    public async ValueTask<PageResult<DocumentAccessLogVo>> Handle(GetDocumentAccessLogPageQuery query,
        CancellationToken cancellationToken)
    {
        var user = DocumentReadGuard.RequireUser(currentUser);
        var visible = await accessChecker.ApplyVisibilityAsync(user, DocumentActions.View, ct: cancellationToken);
        var visibleIds = await visible.ToListAsync(a => a.Id, cancellationToken);
        var page = PageRequest.Of(query.Page);
        DateTime? begin = query.Page.BeginTime is { } beginTime
            ? DocumentCommandGuard.AsUtc(beginTime)
            : null;
        DateTime? end = query.Page.EndTime is { } endTime
            ? DocumentCommandGuard.AsUtc(endTime)
            : null;
        var (rows, total) = await accessLogs.PageVisibleAsync(visibleIds, page.PageNum, page.PageSize,
            query.Page.DocumentId, query.Page.UserId, query.Page.Action, begin, end, cancellationToken);
        var documentIds = rows.Select(a => a.DocumentId).Distinct().ToArray();
        List<Document> documents = documentIds.Length == 0
            ? []
            : await fsql.Select<Document>().DisableGlobalFilter()
                .Where(a => documentIds.Contains(a.Id)).ToListAsync(cancellationToken);
        var documentMap = documents.ToDictionary(a => a.Id);
        return PageResult.Build(rows.Select(a =>
        {
            documentMap.TryGetValue(a.DocumentId, out var document);
            return new DocumentAccessLogVo
            {
                Id = a.Id,
                DocumentId = a.DocumentId,
                DocumentName = document?.Name ?? "(已删除)",
                FileSuffix = document?.FileSuffix ?? "",
                Action = a.Action,
                UserId = a.UserId,
                Ip = a.Ip,
                UserAgent = a.UserAgent,
                CreateTime = a.CreateTime
            };
        }).ToList(), total);
    }
}

internal static class DocumentReadGuard
{
    public static MudAdmin.Api.Contracts.Models.LoginUser RequireUser(ICurrentUser currentUser)
        => currentUser.LoginUser ?? throw new ServiceException("请先登录");
}

public sealed class GetDocumentPolicyQueryHandler(IOptions<DocumentLibraryOptions> options)
    : IQueryHandler<GetDocumentPolicyQuery, DocumentPolicyVo>
{
    public ValueTask<DocumentPolicyVo> Handle(GetDocumentPolicyQuery query, CancellationToken cancellationToken)
    {
        var value = options.Value;
        return new(new DocumentPolicyVo
        {
            MaxUploadBytes = value.MaxUploadBytes,
            AllowedExtensions = value.AllowedExtensions,
            ShareDefaultExpireDays = value.ShareDefaultExpireDays,
            ShareMaxExpireDays = value.ShareMaxExpireDays,
            RecycleRetentionDays = value.RecycleRetentionDays,
            AccessLogRetentionDays = value.AccessLogRetentionDays,
            BatchOperationMaxCount = value.BatchOperationMaxCount,
            BatchDownloadMaxBytes = value.BatchDownloadMaxBytes
        });
    }
}

public sealed class GetDocumentRecyclePolicyQueryHandler(IOptions<DocumentLibraryOptions> options)
    : IQueryHandler<GetDocumentRecyclePolicyQuery, DocumentRecyclePolicyVo>
{
    public ValueTask<DocumentRecyclePolicyVo> Handle(GetDocumentRecyclePolicyQuery query,
        CancellationToken cancellationToken)
        => new(new DocumentRecyclePolicyVo { RecycleRetentionDays = options.Value.RecycleRetentionDays });
}

internal static class DocumentMapping
{
    public static async Task<DocumentVo> MapAsync(Document document, IFreeSql fsql,
        IDocumentKnowledgeImportReader importReader, CancellationToken ct)
        => (await MapAsync([document], fsql, importReader, ct))[0];

    public static async Task<List<DocumentVo>> MapAsync(IReadOnlyList<Document> documents, IFreeSql fsql,
        IDocumentKnowledgeImportReader importReader, CancellationToken ct)
    {
        if (documents.Count == 0)
        {
            return [];
        }
        var documentIds = documents.Select(a => a.Id).ToArray();
        var categoryIds = documents.Select(a => a.CategoryId).Distinct().ToArray();
        var categoryNames = await fsql.Select<DocumentCategory>().Where(a => categoryIds.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Name }, ct);
        var categoryMap = categoryNames.ToDictionary(a => a.Id, a => a.Name);
        var tagRows = await fsql.Select<DocumentTagBinding, DocumentTag>()
            .InnerJoin<DocumentTag>((binding, tag) => binding.TagId == tag.Id)
            .Where((binding, tag) => documentIds.Contains(binding.DocumentId))
            .ToListAsync((binding, tag) => new
            {
                binding.DocumentId,
                Tag = new DocumentTagVo { Id = tag.Id, Name = tag.Name, Color = tag.Color, UseCount = 0 }
            }, ct);
        var tagMap = tagRows.GroupBy(a => a.DocumentId)
            .ToDictionary(a => a.Key, a => a.Select(b => b.Tag).ToArray());
        var imports = await importReader.GetByDocumentIdsAsync(documentIds, ct);
        var importMap = imports.GroupBy(a => a.DocumentId).ToDictionary(a => a.Key, a => a.ToArray());
        return documents.Select(document => new DocumentVo
        {
            Id = document.Id,
            Name = document.Name,
            Code = document.Code,
            CategoryId = document.CategoryId,
            CategoryName = categoryMap.GetValueOrDefault(document.CategoryId),
            OssId = document.OssId,
            FileSuffix = document.FileSuffix,
            ContentType = document.ContentType,
            FileSize = document.FileSize,
            Status = document.Status,
            OwnerId = document.OwnerId,
            OwnerDeptId = document.OwnerDeptId,
            TagIds = tagMap.GetValueOrDefault(document.Id)?.Select(a => a.Id).ToArray() ?? [],
            Tags = tagMap.GetValueOrDefault(document.Id) ?? [],
            KnowledgeImports = importMap.GetValueOrDefault(document.Id) ?? [],
            Version = document.Version ?? 1,
            Deleted = document.DelFlag == "1",
            DeletedBy = document.DeletedBy,
            DeletedTime = document.DeletedTime,
            CreateTime = document.CreateTime,
            // 兼容历史上传数据：缺失更新时间时回退为创建时间，避免前端显示为空。
            UpdateTime = document.UpdateTime ?? document.CreateTime
        }).ToList();
    }

    public static void ApplyAllowedActions(IReadOnlyList<DocumentVo> items,
        IReadOnlyDictionary<long, DocumentAllowedActions> actions)
    {
        foreach (var item in items)
        {
            item.AllowedActions = actions.TryGetValue(item.Id, out var allowed)
                ? allowed.ToList()
                : [];
        }
    }
}

internal static class DocumentCategoryTree
{
    public static async Task<IReadOnlyList<DocumentCategoryVo>> Build(IDocumentCategoryRepository repository,
        CancellationToken ct)
    {
        var rows = await repository.ListAsync(ct);
        var nodes = rows.ToDictionary(a => a.Id, a => new DocumentCategoryVo
        {
            Id = a.Id,
            ParentId = a.ParentId,
            Name = a.Name,
            Code = a.Code,
            Color = a.Color,
            Icon = a.Icon,
            Sort = a.Sort,
            Description = a.Description,
            IsSystem = a.IsSystem == 1,
            Version = a.Version,
            CreateTime = a.CreateTime,
            UpdateTime = a.UpdateTime,
            Children = new List<DocumentCategoryVo>()
        });
        foreach (var node in nodes.Values)
        {
            if (node.ParentId == 0)
            {
                continue;
            }
            if (nodes.TryGetValue(node.ParentId, out var parent))
            {
                ((List<DocumentCategoryVo>)parent.Children).Add(node);
            }
        }
        return nodes.Values.Where(a => a.ParentId == 0).OrderBy(a => a.Sort).ThenBy(a => a.Id).ToArray();
    }

    public static IReadOnlyList<long> Descendants(IReadOnlyList<DocumentCategory> categories, long rootId)
    {
        var ids = new HashSet<long> { rootId };
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var category in categories)
            {
                if (ids.Contains(category.ParentId) && ids.Add(category.Id))
                {
                    changed = true;
                }
            }
        }
        return ids.ToArray();
    }
}

internal static class DocumentReportClock
{
    private static readonly TimeSpan Utc8Offset = TimeSpan.FromHours(8);

    public static DateTime Utc8DayStart(DateTime utcNow)
        => DateTime.SpecifyKind(
            DateTime.SpecifyKind(utcNow.Add(Utc8Offset).Date, DateTimeKind.Unspecified) - Utc8Offset,
            DateTimeKind.Utc);

    /// <summary>UTC 时刻 → UTC+8 自然日（00:00，Unspecified），用于趋势分组与展示。</summary>
    public static DateTime Utc8Date(DateTime utc)
        => DateTime.SpecifyKind(utc.Add(Utc8Offset).Date, DateTimeKind.Unspecified);

    /// <summary>解析报表范围；缺省从结束日往前推 <paramref name="defaultDays"/> 天。</summary>
    public static (DateTime From, DateTime To) ResolveRange(DocumentReportQuery? query, DateTime nowUtc,
        int defaultDays = 7)
    {
        var todayStart = Utc8DayStart(nowUtc);
        var to = query?.EndTime is { } endTime
            ? Utc8DayStart(DocumentCommandGuard.AsUtc(endTime)).AddDays(1)
            : todayStart.AddDays(1);
        var from = query?.BeginTime is { } beginTime
            ? Utc8DayStart(DocumentCommandGuard.AsUtc(beginTime))
            : to.AddDays(-Math.Max(1, defaultDays));
        if (to <= from)
        {
            throw new ServiceException("报表时间范围无效");
        }
        if ((to - from).TotalDays > 366)
        {
            throw new ServiceException("报表时间范围不能超过一年");
        }
        return (from, to);
    }

    /// <summary>明细报表范围：未传时间时返回 null，表示统计全部。</summary>
    public static (DateTime From, DateTime To)? TryResolveRange(DocumentReportQuery? query, DateTime nowUtc)
        => query is { BeginTime: null, EndTime: null } ? null : ResolveRange(query, nowUtc);
}
