using FreeSql;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 字典类型仓储实现（对应源 SysDictTypeMapper）。
/// 约束与 SysConfigRepository 一致：事务经 <see cref="DbSession"/> 显式传递（IDbTransaction 重载，
/// 不依赖线程本地）；sys_dict_type 无 del_flag（物理删除）亦无 Version 列（不做乐观锁 CAS）。
/// 无数据权限（源端字典列表无 @DataPermission）。
/// </summary>
public sealed class SysDictTypeRepository(IFreeSql fsql, DbSession session, IUnitOfWork unitOfWork) : ISysDictTypeRepository
{
    public async Task<SysDictType?> GetAsync(long dictId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.DictId == dictId).FirstAsync(ct);

    public async Task<IReadOnlyList<SysDictType>> GetByIdsAsync(IReadOnlyCollection<long> dictIds, CancellationToken ct = default)
    {
        var idArray = dictIds as long[] ?? dictIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await ScopedSelect().Where(a => idArray.Contains(a.DictId)).ToListAsync(ct);
    }

    public async Task<bool> ExistsByTypeAsync(string dictType, long? excludeId = null, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.DictType == dictType);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.DictId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysDictType entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(SysDictType entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.DictName, entity.DictName)
            .Set(a => a.DictType, entity.DictType)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.DictId == entity.DictId)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        unitOfWork.Track(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> dictIds, CancellationToken ct = default)
    {
        var idArray = dictIds as long[] ?? dictIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await Delete()
            .Where(a => idArray.Contains(a.DictId))
            .ExecuteAffrowsAsync(ct);
    }

    private IInsert<SysDictType> Insert(SysDictType entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysDictType> Update()
        => session.Transaction is null ? fsql.Update<SysDictType>() : session.Transaction.Update<SysDictType>();

    private IDelete<SysDictType> Delete()
        => session.Transaction is null ? fsql.Delete<SysDictType>() : session.Transaction.Delete<SysDictType>();

    private ISelect<SysDictType> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysDictType>() : session.Transaction.Select<SysDictType>();
}