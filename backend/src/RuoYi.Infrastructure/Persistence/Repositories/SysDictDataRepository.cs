using FreeSql;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 字典数据仓储实现（对应源 SysDictDataMapper + 字典类型服务的子表联动）。
/// 约束与 SysConfigRepository 一致：事务经 <see cref="DbSession"/> 显式传递（IDbTransaction 重载，
/// 不依赖线程本地）；sys_dict_data 无 del_flag（物理删除）亦无 Version 列（不做乐观锁 CAS）。
/// 无数据权限（源端字典列表无 @DataPermission）。
/// </summary>
public sealed class SysDictDataRepository(IFreeSql fsql, DbSession session, IUnitOfWork unitOfWork) : ISysDictDataRepository
{
    public async Task<SysDictData?> GetAsync(long dictCode, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.DictCode == dictCode).FirstAsync(ct);

    public async Task<IReadOnlyList<SysDictData>> GetByIdsAsync(IReadOnlyCollection<long> dictCodes, CancellationToken ct = default)
    {
        var codeArray = dictCodes as long[] ?? dictCodes.ToArray();
        if (codeArray.Length == 0)
        {
            return [];
        }
        return await ScopedSelect().Where(a => codeArray.Contains(a.DictCode)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SysDictData>> LoadByTypeAsync(string dictType, CancellationToken ct = default)
        => await ScopedSelect()
            .Where(a => a.DictType == dictType)
            .OrderBy(a => a.DictSort)
            .OrderBy(a => a.DictCode)
            .ToListAsync(ct);

    public async Task<bool> ExistsByTypeAsync(string dictType, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.DictType == dictType).AnyAsync(ct);

    public async Task<bool> ExistsByValueAsync(string dictType, string dictValue, long? excludeCode = null, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.DictType == dictType && a.DictValue == dictValue);
        if (excludeCode.HasValue)
        {
            select = select.Where(a => a.DictCode != excludeCode.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysDictData entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(SysDictData entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.DictSort, entity.DictSort)
            .Set(a => a.DictLabel, entity.DictLabel)
            .Set(a => a.DictValue, entity.DictValue)
            .Set(a => a.DictType, entity.DictType)
            .Set(a => a.CssClass, entity.CssClass)
            .Set(a => a.ListClass, entity.ListClass)
            .Set(a => a.IsDefault, entity.IsDefault)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.DictCode == entity.DictCode)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        unitOfWork.Track(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> dictCodes, CancellationToken ct = default)
    {
        var codeArray = dictCodes as long[] ?? dictCodes.ToArray();
        if (codeArray.Length == 0)
        {
            return 0;
        }

        return await Delete()
            .Where(a => codeArray.Contains(a.DictCode))
            .ExecuteAffrowsAsync(ct);
    }

    private IInsert<SysDictData> Insert(SysDictData entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysDictData> Update()
        => session.Transaction is null ? fsql.Update<SysDictData>() : session.Transaction.Update<SysDictData>();

    private IDelete<SysDictData> Delete()
        => session.Transaction is null ? fsql.Delete<SysDictData>() : session.Transaction.Delete<SysDictData>();

    private ISelect<SysDictData> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysDictData>() : session.Transaction.Select<SysDictData>();
}