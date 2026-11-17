using FreeSql;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Security;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Persistence;
using RuoYi.Infrastructure.Persistence.DataPermission;

namespace RuoYi.Infrastructure.ReadModels.System;

/// <summary>
/// 岗位读侧实现：
/// 1) 部门下岗位计数（源 countPostByDeptId，部门删除前置校验，无数据权限）；
/// 2) 给定岗位的可见数量（源 selectPostCount，用户授权岗位时的数据权限校验）。
/// </summary>
public sealed class SysPostReader(
    IFreeSql fsql,
    DbSession session,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ISysPostReader
{
    public async Task<long> CountByDeptAsync(long deptId, CancellationToken ct = default)
    {
        var select = session.Transaction is null ? fsql.Select<SysPost>() : session.Transaction.Select<SysPost>();
        return await select.Where(a => a.DeptId == deptId).CountAsync(ct);
    }

    public async Task<long> CountVisibleAsync(IReadOnlyCollection<long> postIds, CancellationToken ct = default)
    {
        var idArray = postIds as long[] ?? postIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var select = session.Transaction is null ? fsql.Select<SysPost>() : session.Transaction.Select<SysPost>();
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:post:list", ct);
        return await select.Where(a => idArray.Contains(a.PostId)).CountAsync(ct);
    }
}
