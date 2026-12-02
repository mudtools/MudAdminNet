using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Persistence;

/// <summary>文档可见性唯一实现：所有者、ACL 与部门数据权限在此组合，列表和单文档操作共用。</summary>
public sealed class DocumentAccessChecker(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : IDocumentAccessChecker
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
        if (!includeDeleted)
        {
            select = select.Where(a => a.DelFlag == "0");
        }
        if (user.IsSuperAdmin)
        {
            return select;
        }
        if (user.UserId is not { } userId)
        {
            return select.Where(a => false);
        }

        var roleIds = user.Roles.Where(a => a.Status == "0").Select(a => a.RoleId).Distinct().ToArray();
        var permissionQuery = fsql.Select<DocumentPermission>().Where(a => a.DocumentId > 0);
        switch (action)
        {
            case DocumentActions.View:
                permissionQuery = permissionQuery.Where(a => a.CanView);
                break;
            case DocumentActions.Download:
                permissionQuery = permissionQuery.Where(a => a.CanDownload);
                break;
            // 发布/归档在 ACL 矩阵中归属"编辑"动作：授权编辑者可以在草稿/归档之间切换状态。
            case DocumentActions.Edit:
            case DocumentActions.Publish:
            case DocumentActions.Archive:
                permissionQuery = permissionQuery.Where(a => a.CanEdit);
                break;
            case DocumentActions.Delete:
                permissionQuery = permissionQuery.Where(a => a.CanDelete);
                break;
            case DocumentActions.Share:
                permissionQuery = permissionQuery.Where(a => a.CanShare);
                break;
            default:
                permissionQuery = permissionQuery.Where(a => false);
                break;
        }

        permissionQuery = permissionQuery.Where(a =>
            (a.SubjectType == DocumentPermissionSubjects.User && a.SubjectId == userId)
            || (a.SubjectType == DocumentPermissionSubjects.Dept && a.SubjectId == user.DeptId)
            || (a.SubjectType == DocumentPermissionSubjects.Role && roleIds.Contains(a.SubjectId)));
        var aclDocumentIds = await permissionQuery.Distinct().ToListAsync(a => a.DocumentId, ct);

        // 仅查看/下载允许部门数据权限兜底；写动作必须由所有者或显式 ACL 授予。
        if (action is DocumentActions.View or DocumentActions.Download)
        {
            select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
                a => a.OwnerDeptId, a => a.OwnerId, PermissionKey, ct);
        }

        return select.Where(a => a.OwnerId == userId || aclDocumentIds.Contains(a.Id));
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
