using FreeSql;

using Mediator;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 ISelect→DTO 直出；应用层只保留 Query 定义。

/// <summary>
/// 参数配置分页 Handler（对应源 selectPageConfigList）：
/// 名称/键名模糊、类型等值、创建时间区间（beginTime 取当天起、endTime 取当天止）、默认按 config_id 升序。
/// 无数据权限（源端该列表无 @DataPermission）。
/// </summary>
public sealed class GetSysConfigPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysConfigPageQuery, PageResult<SysConfigVo>>
{
    public async ValueTask<PageResult<SysConfigVo>> Handle(GetSysConfigPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysConfig>()
            .WhereIf(!string.IsNullOrEmpty(query.ConfigName), a => a.ConfigName!.Contains(query.ConfigName!))
            .WhereIf(!string.IsNullOrEmpty(query.ConfigType), a => a.ConfigType == query.ConfigType)
            .WhereIf(!string.IsNullOrEmpty(query.ConfigKey), a => a.ConfigKey!.Contains(query.ConfigKey!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.ConfigName!.Contains(query.Keyword!) ||
                a.ConfigKey!.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        // 源端默认 orderByAsc(config_id)；前端携带排序列时叠加（OrderByMapper 白名单校验）
        select = select.OrderBy(a => a.ConfigId);
        foreach (var order in OrderByMapper.Map<SysConfig>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysConfigVo
            {
                ConfigId = a.ConfigId,
                ConfigName = a.ConfigName,
                ConfigKey = a.ConfigKey,
                ConfigValue = a.ConfigValue,
                ConfigType = a.ConfigType,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>参数配置详情 Handler（对应源 selectConfigById）</summary>
public sealed class GetSysConfigQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysConfigQuery, SysConfigVo?>
{
    public async ValueTask<SysConfigVo?> Handle(GetSysConfigQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysConfig>().Where(a => a.ConfigId == query.ConfigId).FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        return new SysConfigVo
        {
            ConfigId = entity.ConfigId,
            ConfigName = entity.ConfigName,
            ConfigKey = entity.ConfigKey,
            ConfigValue = entity.ConfigValue,
            ConfigType = entity.ConfigType,
            Remark = entity.Remark,
            CreateTime = entity.CreateTime
        };
    }
}

/// <summary>
/// 按键名取参数值 Handler（对应源 selectConfigByKey + @Cacheable）：
/// 缓存优先（sys_config:{key}）；未命中 → 查询库 → 回填缓存；未找到返回空串（源 ObjectUtils 兜底语义）。
/// </summary>
public sealed class GetConfigByKeyQueryHandler(IFreeSql fsql, ICacheStore cache)
    : IQueryHandler<GetConfigByKeyQuery, string?>
{
    public async ValueTask<string?> Handle(GetConfigByKeyQuery query, CancellationToken cancellationToken)
    {
        var cacheKey = CacheConstants.SysConfigKey + query.ConfigKey;

        // 缓存优先（对应源 @Cacheable(cacheNames=SYS_CONFIG, key=configKey)）
        var cached = await cache.GetAsync<string?>(cacheKey, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var entity = await fsql.Select<SysConfig>().Where(a => a.ConfigKey == query.ConfigKey).FirstAsync(cancellationToken);
        var value = entity?.ConfigValue ?? string.Empty;
        await cache.SetAsync(cacheKey, value, null, cancellationToken);
        return value;
    }
}