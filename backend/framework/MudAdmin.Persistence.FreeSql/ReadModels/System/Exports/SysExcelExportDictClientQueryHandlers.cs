using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 导出实现：复用各模块分页 Handler（PageQuery 默认 PageSize=int.MaxValue 即查全部），
// 因此数据权限、默认排序、筛选语义与列表完全一致；导出列由响应 Vo 上的 [ExcelColumn] 声明。

/// <summary>字典类型导出 Handler</summary>
public sealed class GetSysDictTypeExportQueryHandler(GetSysDictTypePageQueryHandler inner)
    : IQueryHandler<GetSysDictTypeExportQuery, IReadOnlyList<SysDictTypeVo>>
{
    public async ValueTask<IReadOnlyList<SysDictTypeVo>> Handle(GetSysDictTypeExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysDictTypePageQuery(new PageQuery(), query.DictName, query.DictType,
            query.Keyword), cancellationToken);
        return page.Rows.ToList();
    }
}

/// <summary>字典数据导出 Handler</summary>
public sealed class GetSysDictDataExportQueryHandler(GetSysDictDataPageQueryHandler inner)
    : IQueryHandler<GetSysDictDataExportQuery, IReadOnlyList<SysDictDataVo>>
{
    public async ValueTask<IReadOnlyList<SysDictDataVo>> Handle(GetSysDictDataExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysDictDataPageQuery(new PageQuery(), query.DictSort, query.DictLabel,
            query.DictType, query.Keyword), cancellationToken);
        return page.Rows.ToList();
    }
}

/// <summary>客户端导出 Handler</summary>
public sealed class GetSysClientExportQueryHandler(GetSysClientPageQueryHandler inner)
    : IQueryHandler<GetSysClientExportQuery, IReadOnlyList<SysClientVo>>
{
    public async ValueTask<IReadOnlyList<SysClientVo>> Handle(GetSysClientExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysClientPageQuery(new PageQuery(), query.ClientId, query.ClientKey,
            query.DeviceType, query.Status, query.Keyword), cancellationToken);
        return page.Rows.ToList();
    }
}
