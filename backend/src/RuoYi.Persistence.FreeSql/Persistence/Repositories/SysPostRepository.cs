using FreeSql;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Security;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Abstractions.Persistence.DataPermission;

namespace RuoYi.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 岗位仓储实现（对应源 SysPostMapper：dept_id + create_by 数据权限）。
/// 事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递；
/// 更新按 Version 乐观锁 CAS（W8/B7），逻辑删除改 del_flag。
/// 写操作前叠加数据权限：不可见行等价于不存在（防 IDOR）。
/// </summary>
public sealed class SysPostRepository(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ISysPostRepository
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

    public async Task<int> PurgeDeletedAsync(string postCode, CancellationToken ct = default)
        => await fsql.Delete<SysPost>().DisableGlobalFilter()
            .Where(a => a.PostCode == postCode && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);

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
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysPost entity, CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(entity.PostId, ct))
        {
            return false;
        }

        // W8/B7：按 Version 乐观锁 CAS（0 行 = 版本冲突或行不存在，由调用方转 ConcurrencyConflictException）
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var affected = await Update()
            .Set(a => a.DeptId, entity.DeptId)
            .Set(a => a.PostCode, entity.PostCode)
            .Set(a => a.PostName, entity.PostName)
            .Set(a => a.PostCategory, entity.PostCategory)
            .Set(a => a.PostSort, entity.PostSort)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.Version, nextVersion)
            .Where(a => a.PostId == entity.PostId && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        AggregateEvents.MarkSaved(entity);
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
        => fsql.Insert(entity);

    private IUpdate<SysPost> Update()
        => fsql.Update<SysPost>();

    private ISelect<SysPost> ScopedSelect()
        => fsql.Select<SysPost>();
}
