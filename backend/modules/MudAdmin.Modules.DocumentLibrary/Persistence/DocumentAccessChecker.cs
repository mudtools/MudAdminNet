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
/// 文档可见性唯一实现：所有者 + 统一资源授权（sys_resource_grant）做加法，
/// 查看/下载再与部门数据范围做 OR 兜底；写动作只认所有者或显式授权。
/// </summary>
public sealed class DocumentAccessChecker(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IResourceGrantService grants,
    IResourceAccessContextFactory accessContextFactory) : IDocumentAccessChecker
{
    private const string PermissionKey = "document:list";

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
        var grantedIds = await grants.GetGrantedResourceIdsAsync(
            descriptor, context, DocumentResourceAccess.ToActionBit(action), ct);

        // 写动作（编辑/发布/归档/删除/分享）必须由所有者或显式授权：不叠加数据范围。
        if (!DocumentResourceAccess.IsReadAction(action))
        {
            return select.Where(a => a.OwnerId == userId || grantedIds.Contains(a.Id));
        }

        // 查看/下载：所有者、显式授权、部门数据范围三者取并集；
        // 数据范围谓词为 null 表示不受限（超管/全部数据/无参与角色），此时直接放行。
        var deptPredicate = await DataPermissionPredicate.BuildAsync<Document>(currentUser, dataScope,
            a => a.OwnerDeptId, a => a.OwnerId, PermissionKey, ct);
        if (deptPredicate is null)
        {
            return select;
        }
        var predicate = PredicateCombinator.Or<Document>(
            a => a.OwnerId == userId || grantedIds.Contains(a.Id),
            deptPredicate);
        // 回收站场景（includeDeleted）下，"我删除的"文档恒对我可见：
        // 删除动作允许非所有者凭授权执行，若可见性只看所有者/数据范围，
        // 会出现"删完就看不见、无法恢复"的断链，故按 DeletedBy 兜底并集。
        if (includeDeleted)
        {
            predicate = PredicateCombinator.Or(predicate, a => a.DeletedBy == userId);
        }
        return select.Where(predicate);
    }

    public Task EnsureAclManagerAsync(LoginUser user, Document document, CancellationToken ct = default)
    {
        if (!user.IsSuperAdmin && document.OwnerId != user.UserId)
        {
            throw new NotPermissionException("只有超级管理员或文档所有者可以管理授权");
        }
        return Task.CompletedTask;
    }
}
