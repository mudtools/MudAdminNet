using System.Linq.Expressions;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;

namespace MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;

/// <summary>数据权限谓词构建入口：与 ApplyDataPermissionAsync 使用同一套参与角色与子查询缓存实现。</summary>
public static class DataPermissionPredicate
{
    public static Task<Expression<Func<T, bool>>?> BuildAsync<T>(
        ICurrentUser currentUser,
        IDataScopeService dataScopeService,
        Expression<Func<T, long?>> deptIdSelector,
        Expression<Func<T, long?>> userIdSelector,
        string? permissionKey = null,
        CancellationToken ct = default) where T : class
        => DataPermissionExtensions.BuildAsync(currentUser, dataScopeService, deptIdSelector, userIdSelector,
            permissionKey, ct);
}
