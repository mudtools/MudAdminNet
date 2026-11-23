using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 岗位读侧实现：
/// 1) 部门下岗位计数（源 countPostByDeptId，部门删除前置校验，无数据权限）；
/// 2) 给定岗位的可见数量（源 selectPostCount，用户授权岗位时的数据权限校验）。
/// </summary>
public sealed class SysPostReader(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ISysPostReader
{
    public async Task<long> CountByDeptAsync(long deptId, CancellationToken ct = default)
    {
        var select = fsql.Select<SysPost>();
        return await select.Where(a => a.DeptId == deptId).CountAsync(ct);
    }

    public async Task<long> CountVisibleAsync(IReadOnlyCollection<long> postIds, CancellationToken ct = default)
    {
        var idArray = postIds as long[] ?? postIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var select = fsql.Select<SysPost>();
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:post:list", ct);
        return await select.Where(a => idArray.Contains(a.PostId)).CountAsync(ct);
    }
}
