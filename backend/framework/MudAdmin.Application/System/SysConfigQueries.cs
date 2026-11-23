using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;


/// <summary>分页查询（对应源 GET /system/config/list；筛选 + params[beginTime]/params[endTime] 时间区间）</summary>
public sealed record GetSysConfigPageQuery(
    PageQuery Page,
    string? ConfigName,
    string? ConfigType,
    string? ConfigKey,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<PageResult<SysConfigVo>>;

/// <summary>单条详情（对应源 GET /system/config/{configId}）</summary>
public sealed record GetSysConfigQuery(long ConfigId) : IQuery<SysConfigVo?>;

/// <summary>按键名取参数值（对应源 GET /system/config/configKey/{configKey}；缓存优先，空值兜底）</summary>
public sealed record GetConfigByKeyQuery(string ConfigKey) : IQuery<string?>;