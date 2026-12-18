using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>字典类型导出 Handler</summary>
public sealed class GetSysDictTypeExportQueryHandler(GetSysDictTypePageQueryHandler inner)
    : IQueryHandler<GetSysDictTypeExportQuery, IReadOnlyList<SysDictTypeExportVo>>
{
    public async ValueTask<IReadOnlyList<SysDictTypeExportVo>> Handle(GetSysDictTypeExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysDictTypePageQuery(new PageQuery(), query.DictName, query.DictType,
            query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysDictTypeExportVo
        {
            DictId = a.DictId,
            DictName = a.DictName,
            DictType = a.DictType,
            Remark = a.Remark,
            CreateTime = a.CreateTime
        }).ToList();
    }
}

/// <summary>字典数据导出 Handler</summary>
public sealed class GetSysDictDataExportQueryHandler(GetSysDictDataPageQueryHandler inner)
    : IQueryHandler<GetSysDictDataExportQuery, IReadOnlyList<SysDictDataExportVo>>
{
    public async ValueTask<IReadOnlyList<SysDictDataExportVo>> Handle(GetSysDictDataExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysDictDataPageQuery(new PageQuery(), query.DictSort, query.DictLabel,
            query.DictType, query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysDictDataExportVo
        {
            DictCode = a.DictCode,
            DictSort = a.DictSort,
            DictLabel = a.DictLabel,
            DictValue = a.DictValue,
            DictType = a.DictType,
            Remark = a.Remark,
            CreateTime = a.CreateTime
        }).ToList();
    }
}

/// <summary>客户端导出 Handler</summary>
public sealed class GetSysClientExportQueryHandler(GetSysClientPageQueryHandler inner)
    : IQueryHandler<GetSysClientExportQuery, IReadOnlyList<SysClientExportVo>>
{
    public async ValueTask<IReadOnlyList<SysClientExportVo>> Handle(GetSysClientExportQuery query,
        CancellationToken cancellationToken)
    {
        var page = await inner.Handle(new GetSysClientPageQuery(new PageQuery(), query.ClientId, query.ClientKey,
            query.DeviceType, query.Status, query.Keyword), cancellationToken);

        return page.Rows.Select(a => new SysClientExportVo
        {
            Id = a.Id,
            ClientId = a.ClientId,
            ClientKey = a.ClientKey,
            ClientSecret = a.ClientSecret,
            GrantType = a.GrantType,
            DeviceType = a.DeviceType,
            AccessPath = a.AccessPath,
            IpWhitelist = a.IpWhitelist,
            ActiveTimeout = a.ActiveTimeout,
            Timeout = a.Timeout,
            Status = a.Status
        }).ToList();
    }
}
