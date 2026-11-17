using Mediator;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Api.Contracts.Querying;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysConfigQueryHandlers.cs —— 允许 FreeSql ISelect→DTO 直出，
// ORM 类型不得出现在应用层。

/// <summary>分页查询（对应源 GET /system/config/list；筛选 + params[beginTime]/params[endTime] 时间区间）</summary>
public sealed record GetSysConfigPageQuery(
    PageQuery Page,
    string? ConfigName,
    string? ConfigType,
    string? ConfigKey,
    DateTime? BeginTime,
    DateTime? EndTime) : IQuery<PageResult<SysConfigVo>>;

/// <summary>单条详情（对应源 GET /system/config/{configId}）</summary>
public sealed record GetSysConfigQuery(long ConfigId) : IQuery<SysConfigVo?>;

/// <summary>按键名取参数值（对应源 GET /system/config/configKey/{configKey}；缓存优先，空值兜底）</summary>
public sealed record GetConfigByKeyQuery(string ConfigKey) : IQuery<string?>;