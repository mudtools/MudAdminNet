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
/// 部门仓储实现（对应源 SysDeptMapper）。
/// 读模型语义对齐源端：<see cref="GetAsync"/>/<see cref="GetByIdsAsync"/> 不叠加数据权限
/// （源 deptMapper.selectById 无 @DataPermission），数据范围由用例显式调用 <see cref="IsVisibleAsync"/>；
/// 事务经 <see cref="DbSession"/> 显式传递；逻辑删除改 del_flag。
/// </summary>
public sealed class SysDeptRepository(
    IFreeSql fsql,
    DbSession session,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IUnitOfWork unitOfWork) : ISysDeptRepository
{
    private const string PermissionKey = "system:dept:list";

    public async Task<SysDept?> GetAsync(long deptId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.DeptId == deptId).FirstAsync(ct);

    public async Task<IReadOnlyList<SysDept>> GetByIdsAsync(IReadOnlyCollection<long> deptIds,
        CancellationToken ct = default)
    {
        var idArray = deptIds as long[] ?? deptIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await ScopedSelect().Where(a => idArray.Contains(a.DeptId)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SysDept>> GetDescendantsAsync(long deptId, CancellationToken ct = default)
    {
        // 源端 find_in_set(deptId, ancestors)：先按 LIKE 粗筛，再按祖级列表精确匹配（避免 id=1 命中 10/21）
        var token = deptId.ToString();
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

    public async Task AddAsync(SysDept entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(SysDept entity, CancellationToken ct = default)
    {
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
            .Where(a => a.DeptId == entity.DeptId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        unitOfWork.Track(entity);
        return true;
    }

    public async Task<int> DeleteAsync(long deptId, CancellationToken ct = default)
        => await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => a.DeptId == deptId)
            .ExecuteAffrowsAsync(ct);

    private IInsert<SysDept> Insert(SysDept entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysDept> Update()
        => session.Transaction is null ? fsql.Update<SysDept>() : session.Transaction.Update<SysDept>();

    private ISelect<SysDept> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysDept>() : session.Transaction.Select<SysDept>();
}
