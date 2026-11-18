using FreeSql;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Security;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Persistence.DataPermission;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 岗位仓储实现（对应源 SysPostMapper：dept_id + create_by 数据权限）。
/// 事务经 <see cref="DbSession"/> 显式传递（IDbTransaction 重载，不依赖线程本地）；
/// sys_post 无 Version 列（不做 CAS），逻辑删除改 del_flag。
/// 写操作前叠加数据权限：不可见行等价于不存在（防 IDOR）。
/// </summary>
public sealed class SysPostRepository(
    IFreeSql fsql,
    DbSession session,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IUnitOfWork unitOfWork) : ISysPostRepository
{
    private const string PermissionKey = "system:post:list";

    public async Task<SysPost?> GetAsync(long postId, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.PostId == postId);
        select = await ApplyPermissionsAsync(select, ct);
        return await select.FirstAsync(ct);
    }

    public async Task<IReadOnlyList<SysPost>> GetByIdsAsync(IReadOnlyCollection<long> postIds,
        CancellationToken ct = default)
    {
        var idArray = postIds as long[] ?? postIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }

        var select = ScopedSelect().Where(a => idArray.Contains(a.PostId));
        select = await ApplyPermissionsAsync(select, ct);
        return await select.ToListAsync(ct);
    }

    public async Task<bool> ExistsByCodeAsync(string postCode, long? excludeId = null, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.PostCode == postCode);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.PostId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<bool> ExistsByNameAsync(string postName, long deptId, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.PostName == postName && a.DeptId == deptId);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.PostId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysPost entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(SysPost entity, CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(entity.PostId, ct))
        {
            return false;
        }

        var affected = await Update()
            .Set(a => a.DeptId, entity.DeptId)
            .Set(a => a.PostCode, entity.PostCode)
            .Set(a => a.PostName, entity.PostName)
            .Set(a => a.PostCategory, entity.PostCategory)
            .Set(a => a.PostSort, entity.PostSort)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.PostId == entity.PostId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        unitOfWork.Track(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> postIds, CancellationToken ct = default)
    {
        var idArray = postIds as long[] ?? postIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var select = ScopedSelect().Where(a => idArray.Contains(a.PostId));
        select = await ApplyPermissionsAsync(select, ct);
        var visibleIds = (await select.ToListAsync(a => a.PostId, ct)).ToArray();
        if (visibleIds.Length == 0)
        {
            return 0;
        }

        return await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => visibleIds.Contains(a.PostId))
            .ExecuteAffrowsAsync(ct);
    }

    private async Task<bool> IsVisibleAsync(long postId, CancellationToken ct)
    {
        var select = ScopedSelect().Where(a => a.PostId == postId);
        select = await ApplyPermissionsAsync(select, ct);
        return await select.AnyAsync(ct);
    }

    private Task<ISelect<SysPost>> ApplyPermissionsAsync(ISelect<SysPost> select, CancellationToken ct)
        => select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, PermissionKey, ct);

    private IInsert<SysPost> Insert(SysPost entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysPost> Update()
        => session.Transaction is null ? fsql.Update<SysPost>() : session.Transaction.Update<SysPost>();

    private ISelect<SysPost> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysPost>() : session.Transaction.Select<SysPost>();
}
