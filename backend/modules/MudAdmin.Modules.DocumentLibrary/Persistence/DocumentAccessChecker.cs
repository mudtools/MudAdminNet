using System.Linq.Expressions;

using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Persistence;

/// <summary>
/// 文档可见性唯一实现：所有者 + 统一资源授权（sys_resource_grant）做加法；
/// Published 的查看/下载再与部门数据范围做 OR 兜底，非 Published 只认所有者/显式授权。
/// </summary>
public sealed class DocumentAccessChecker(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IResourceGrantService grants,
    IResourceAccessContextFactory accessContextFactory) : IDocumentAccessChecker
{
    private const string PermissionKey = "document:list";

    private const long AllActionBits = DocumentResourceAccess.ViewBit | DocumentResourceAccess.DownloadBit
        | DocumentResourceAccess.EditBit | DocumentResourceAccess.DeleteBit | DocumentResourceAccess.ShareBit;

    public async Task CheckAsync(LoginUser user, long documentId, string action, bool includeDeleted = false,
        CancellationToken ct = default)
    {
        var select = await ApplyVisibilityAsync(user, action, includeDeleted, ct);
        if (!await select.Where(a => a.Id == documentId).AnyAsync(ct))
        {
            throw new NotPermissionException("无权访问该文档");
        }
    }

    public async Task<ISelect<Document>> ApplyVisibilityAsync(LoginUser user, string action,
        bool includeDeleted = false, CancellationToken ct = default)
    {
        var select = fsql.Select<Document>();
        // 回收站场景需看到 del_flag=1 的行；全局过滤器会默认排除它们，必须显式关闭。
        select = includeDeleted ? select.DisableGlobalFilter() : select.Where(a => a.DelFlag == "0");
        if (user.IsSuperAdmin)
        {
            return select;
        }
        if (user.UserId is not { } userId)
        {
            return select.Where(a => false);
        }

        var descriptor = DocumentResourceAccess.Descriptor;
        var context = await accessContextFactory.CreateAsync(descriptor, ct);

        // 写动作（编辑/发布/归档/删除/分享）必须由所有者或显式授权：不叠加数据范围。
        if (!DocumentResourceAccess.IsReadAction(action))
        {
            var grantedWrite = await grants.GetGrantedResourceIdsAsync(descriptor, context,
                DocumentResourceAccess.ToActionBit(action), ct);
            return select.Where(a => a.OwnerId == userId || grantedWrite.Contains(a.Id));
        }

        // 读动作：Published 维持“所有者 + 授权 + 部门数据范围”；
        // Draft/Archived 只认所有者、超管与任意显式授权，禁止部门范围扩散未公开内容。
        var grantedPublished = await grants.GetGrantedResourceIdsAsync(descriptor, context,
            DocumentResourceAccess.ToActionBit(action), ct);
        var grantedNonPublished = action == DocumentActions.View
            ? await grants.GetGrantedResourceIdsAsync(descriptor, context, AllActionBits, ct)
            : grantedPublished;

        var deptPredicate = await DataPermissionPredicate.BuildAsync<Document>(currentUser, dataScope,
            a => a.OwnerDeptId, a => a.OwnerId, PermissionKey, ct);

        Expression<Func<Document, bool>> publishedPredicate =
            a => a.OwnerId == userId || grantedPublished.Contains(a.Id);
        Expression<Func<Document, bool>> nonPublishedPredicate =
            a => a.OwnerId == userId || grantedNonPublished.Contains(a.Id);

        var predicate = PredicateCombinator.Or(
            PredicateCombinator.And<Document>(a => a.Status == DocumentStatuses.Published, publishedPredicate),
            PredicateCombinator.And<Document>(a => a.Status != DocumentStatuses.Published, nonPublishedPredicate));

        // 数据范围谓词为 null 表示不受限（超管/全部数据/无参与角色），此时 Published 全部可见。
        if (deptPredicate is not null)
        {
            predicate = PredicateCombinator.Or(predicate,
                PredicateCombinator.And<Document>(a => a.Status == DocumentStatuses.Published, deptPredicate));
        }

        // 回收站场景（includeDeleted）下，“我删除的”文档恒对我可见：
        // 删除动作允许非所有者凭授权执行，若可见性只看所有者/数据范围，
        // 会出现“删完就看不见、无法恢复”的断链，故按 DeletedBy 兜底并集。
        if (includeDeleted)
        {
            predicate = PredicateCombinator.Or(predicate, a => a.DeletedBy == userId);
        }
        return select.Where(predicate);
    }

    public async Task<IReadOnlyDictionary<long, DocumentAllowedActions>> ResolveAllowedActionsAsync(
        LoginUser user, IReadOnlyCollection<Document> documents, CancellationToken ct = default)
    {
        var result = new Dictionary<long, DocumentAllowedActions>(documents.Count);
        if (documents.Count == 0)
        {
            return result;
        }
        if (user.IsSuperAdmin)
        {
            foreach (var document in documents)
            {
                result[document.Id] = BuildActions(document, user, AllActionBits, true);
            }
            return result;
        }
        if (user.UserId is not { } userId)
        {
            foreach (var document in documents)
            {
                result[document.Id] = DocumentAllowedActions.None;
            }
            return result;
        }

        var ids = documents.Select(a => a.Id).Distinct().ToArray();
        var descriptor = DocumentResourceAccess.Descriptor;
        var context = await accessContextFactory.CreateAsync(descriptor, ct);
        var decisions = await grants.EvaluateAsync(descriptor, ids, context, AllActionBits, ct);

        var deptPredicate = await DataPermissionPredicate.BuildAsync<Document>(currentUser, dataScope,
            a => a.OwnerDeptId, a => a.OwnerId, PermissionKey, ct);
        HashSet<long>? deptIds = null;
        if (deptPredicate is not null)
        {
            deptIds = (await fsql.Select<Document>().DisableGlobalFilter()
                    .Where(a => ids.Contains(a.Id)).Where(deptPredicate)
                    .ToListAsync(a => a.Id, ct))
                .ToHashSet();
        }

        foreach (var document in documents)
        {
            var mask = decisions.TryGetValue(document.Id, out var decision) ? decision.GrantedActions : 0L;
            // 非 Published 不做数据范围兜底；Published 且 deptPredicate 为 null 表示不受限。
            var deptScope = deptPredicate is null || (deptIds?.Contains(document.Id) ?? false);
            result[document.Id] = BuildActions(document, user, mask, deptScope);
        }
        return result;
    }

    public Task EnsureAclManagerAsync(LoginUser user, Document document, CancellationToken ct = default)
    {
        if (!user.IsSuperAdmin && document.OwnerId != user.UserId)
        {
            throw new NotPermissionException("只有超级管理员或文档所有者可以管理授权");
        }
        return Task.CompletedTask;
    }

    private static DocumentAllowedActions BuildActions(Document document, LoginUser user, long mask, bool deptScope)
    {
        var owner = user.UserId is { } userId && document.OwnerId == userId;
        var privileged = user.IsSuperAdmin || owner;
        var published = document.Status == DocumentStatuses.Published;
        var archived = document.Status == DocumentStatuses.Archived;
        var explicitAny = mask != 0;
        var hasEdit = (mask & DocumentResourceAccess.EditBit) != 0;
        var hasDownload = (mask & DocumentResourceAccess.DownloadBit) != 0;
        var hasView = (mask & DocumentResourceAccess.ViewBit) != 0;
        var hasShare = (mask & DocumentResourceAccess.ShareBit) != 0;
        var hasDelete = (mask & DocumentResourceAccess.DeleteBit) != 0;

        return new DocumentAllowedActions(
            View: privileged || (published ? hasView || deptScope : explicitAny),
            Download: privileged || (published ? hasDownload || deptScope : hasDownload),
            Edit: (privileged || hasEdit) && !archived,
            Delete: privileged || hasDelete,
            Share: (privileged || hasShare) && published,
            Publish: (privileged || hasEdit) && !published,
            Archive: (privileged || hasEdit) && published,
            Grant: privileged);
    }
}
