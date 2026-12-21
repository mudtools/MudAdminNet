using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 部门仓储实现。
/// 读模型语义
/// （源 deptMapper.selectById 无 @DataPermission），数据范围由用例显式调用 <see cref="IsVisibleAsync"/>；
/// 事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递；逻辑删除改 del_flag。
/// </summary>
public sealed class SysDeptRepository(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : ISysDeptRepository
{
    private const string PermissionKey = "system:dept:list";

    public async Task<SysDept?> GetAsync(long deptId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.DeptId == deptId).FirstAsync(ct);

    public async Task<IReadOnlyList<SysDept>> GetByIdsAsync(IReadOnlyCollection<long> deptIds,
        CancellationToken ct = default)
    {
        var idArray = deptIds.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await ScopedSelect().Where(a => idArray.Contains(a.DeptId)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SysDept>> ListAsync(CancellationToken ct = default)
        => await ScopedSelect().OrderBy(a => a.ParentId).OrderBy(a => a.OrderNum).ToListAsync(ct);

    public async Task<IReadOnlyList<SysDept>> GetDescendantsAsync(long deptId, CancellationToken ct = default)
    {
        // 源端 find_in_set(deptId, ancestors)：先按 LIKE 粗筛，再按祖级列表精确匹配（避免 id=1 命中 10/21）
        var token = deptId.ToString(CultureInfo.InvariantCulture);
        var candidates = await ScopedSelect()
            .Where(a => a.Ancestors!.Contains(token))
            .ToListAsync(ct);

        return candidates
            .Where(a => SysDept.ParseAncestors(a.Ancestors).Contains(deptId))
            .ToList();
    }

    public async Task<bool> ExistsByNameAsync(string deptName, long parentId, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.DeptName == deptName && a.ParentId == parentId);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.DeptId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<bool> IsVisibleAsync(long deptId, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.DeptId == deptId);
        select = await select.ApplyDeptDataPermissionAsync(currentUser, dataScope, a => a.DeptId, PermissionKey, ct);
        return await select.AnyAsync(ct);
    }

    public async Task<bool> IsUsableAsync(long deptId, CancellationToken ct = default)
    {
        var select = ScopedSelect()
            .Where(a => a.DeptId == deptId && a.Status == SystemConstants.Normal);
        select = await select.ApplyDeptDataPermissionAsync(currentUser, dataScope, a => a.DeptId, PermissionKey, ct);
        return await select.AnyAsync(ct);
    }

    public async Task<int> PurgeDeletedAsync(long parentId, string deptName, CancellationToken ct = default)
        => await fsql.Delete<SysDept>().DisableGlobalFilter()
            .Where(a => a.ParentId == parentId && a.DeptName == deptName && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);

    public async Task AddAsync(SysDept entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysDept entity, CancellationToken ct = default)
    {
        // 按 Version 乐观锁 CAS（0 行 = 版本冲突或行不存在，由调用方转 ConcurrencyConflictException）
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var affected = await Update()
            .Set(a => a.ParentId, entity.ParentId)
            .Set(a => a.Ancestors, entity.Ancestors)
            .Set(a => a.DeptName, entity.DeptName)
            .Set(a => a.DeptCategory, entity.DeptCategory)
            .Set(a => a.OrderNum, entity.OrderNum)
            .Set(a => a.Leader, entity.Leader)
            .Set(a => a.Phone, entity.Phone)
            .Set(a => a.Email, entity.Email)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Version, nextVersion)
            .Where(a => a.DeptId == entity.DeptId && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(long deptId, CancellationToken ct = default)
        => await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => a.DeptId == deptId)
            .ExecuteAffrowsAsync(ct);

    private IInsert<SysDept> Insert(SysDept entity)
        => fsql.Insert(entity);

    private IUpdate<SysDept> Update()
        => fsql.Update<SysDept>();

    private ISelect<SysDept> ScopedSelect()
        => fsql.Select<SysDept>();
}
