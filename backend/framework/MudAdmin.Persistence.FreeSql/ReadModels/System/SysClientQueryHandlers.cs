using FreeSql;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 客户端分页 Handler（对应源 queryPageList）：
/// clientId/clientKey 模糊、deviceType/status 等值；默认 id 升序 + 前端排序列。
/// </summary>
public sealed class GetSysClientPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysClientPageQuery, PageResult<SysClientVo>>
{
    public async ValueTask<PageResult<SysClientVo>> Handle(GetSysClientPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysClient>()
            .WhereIf(!string.IsNullOrEmpty(query.ClientId), a => a.ClientId!.Contains(query.ClientId!))
            .WhereIf(!string.IsNullOrEmpty(query.ClientKey), a => a.ClientKey!.Contains(query.ClientKey!))
            .WhereIf(!string.IsNullOrEmpty(query.DeviceType), a => a.DeviceType == query.DeviceType)
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrEmpty(query.Domain), a => a.Domain == query.Domain)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.ClientId!.Contains(query.Keyword!) ||
                a.ClientKey!.Contains(query.Keyword!) ||
                a.AccessPath!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.Id);
        foreach (var order in OrderByMapper.Map<SysClient>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize).ToListAsync(cancellationToken);
        return PageResult.Build(rows.Select(SysClientMapper.Map).ToList(), total);
    }
}

/// <summary>客户端详情 Handler（对应源 queryById + fillClientRuleFields）</summary>
public sealed class GetSysClientQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysClientQuery, SysClientVo?>
{
    public async ValueTask<SysClientVo?> Handle(GetSysClientQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysClient>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        return entity is null ? null : SysClientMapper.Map(entity);
    }
}

/// <summary>客户端实体 → VO（规则串同时拆分出列表，对应源 fillClientRuleFields）</summary>
internal static class SysClientMapper
{
    public static SysClientVo Map(SysClient entity) => new()
    {
        Id = entity.Id,
        ClientId = entity.ClientId,
        ClientKey = entity.ClientKey,
        ClientSecret = entity.ClientSecret,
        GrantType = entity.GrantType,
        GrantTypeList = SysClient.SplitRules(entity.GrantType),
        DeviceType = entity.DeviceType,
        AccessPath = entity.AccessPath,
        AccessPathList = SysClient.SplitRules(entity.AccessPath, SysClient.NormalizeAccessPath),
        IpWhitelist = entity.IpWhitelist,
        IpWhitelistList = SysClient.SplitRules(entity.IpWhitelist),
        ActiveTimeout = entity.ActiveTimeout,
        Timeout = entity.Timeout,
        Status = entity.Status,
        Domain = entity.Domain,
        MinClientVersion = entity.MinClientVersion
    };
}
