using FreeSql;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 字典数据读侧实现（对应源 selectDictDataByType 的查询投影）：
/// 只负责"按类型查列表并投影 VO"，不含缓存策略（缓存由 DictService 与字典 CRUD 用例负责）。
/// 排序与源一致：dict_sort 升序、dict_code 升序。
/// 事务可见性：Scoped IFreeSql 为 UnitOfWorkManager 代理，存在工作单元时自动加入其事务，
/// 保证写用例在同一事务内回填缓存时能读到未提交的新增/改名结果。
/// </summary>
public sealed class SysDictDataReader(IFreeSql fsql) : ISysDictDataReader
{
    public async Task<IReadOnlyList<SysDictDataVo>> GetByTypeAsync(string dictType, CancellationToken ct = default)
        => await Select()
            .Where(a => a.DictType == dictType)
            .OrderBy(a => a.DictSort)
            .OrderBy(a => a.DictCode)
            .ToListAsync(a => new SysDictDataVo
            {
                DictCode = a.DictCode,
                DictSort = a.DictSort,
                DictLabel = a.DictLabel,
                DictValue = a.DictValue,
                DictType = a.DictType,
                CssClass = a.CssClass,
                ListClass = a.ListClass,
                IsDefault = a.IsDefault,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, ct);

    private ISelect<SysDictData> Select()
        => fsql.Select<SysDictData>();
}
