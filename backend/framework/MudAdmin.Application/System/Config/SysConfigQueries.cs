using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;


/// <summary>分页查询（筛选 + params[beginTime]/params[endTime] 时间区间）</summary>
public sealed record GetSysConfigPageQuery(
    PageQuery Page,
    string? ConfigName,
    string? ConfigType,
    string? ConfigKey,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<PageResult<SysConfigVo>>;

/// <summary>单条详情</summary>
public sealed record GetSysConfigQuery(long ConfigId) : IQuery<SysConfigVo?>;

public sealed record GetConfigByKeyQuery(string ConfigKey) : IQuery<string?>;

/// <summary>参数配置导出</summary>
public sealed record GetSysConfigExportQuery(string? ConfigName, string? ConfigType, string? ConfigKey,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<IReadOnlyList<SysConfigVo>>;
