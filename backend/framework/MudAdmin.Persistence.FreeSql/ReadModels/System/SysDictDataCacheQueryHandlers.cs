using Mediator;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 按字典类型取字典数据 Handler
/// 委托 <see cref="IDictService"/>（缓存优先 → 库兜底 → 回填），无数据返回空列表。
/// </summary>
public sealed class GetDictDataByTypeQueryHandler(IDictService dictService)
    : IQueryHandler<GetDictDataByTypeQuery, IReadOnlyList<SysDictDataVo>>
{
    public async ValueTask<IReadOnlyList<SysDictDataVo>> Handle(GetDictDataByTypeQuery query, CancellationToken cancellationToken)
        => await dictService.GetDictDataByTypeAsync(query.DictType, cancellationToken);
}

/// <summary>
/// 按多个字典类型批量取字典数据 Handler
/// 委托 <see cref="IDictService"/>（缓存优先 → 批量回源 → 回填），按类型分组、空类型返回空列表。
/// </summary>
public sealed class GetDictDataByTypesQueryHandler(IDictService dictService)
    : IQueryHandler<GetDictDataByTypesQuery, IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>>
{
    public async ValueTask<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>> Handle(
        GetDictDataByTypesQuery query, CancellationToken cancellationToken)
        => await dictService.GetDictDataByTypesAsync(query.DictTypes, cancellationToken);
}
