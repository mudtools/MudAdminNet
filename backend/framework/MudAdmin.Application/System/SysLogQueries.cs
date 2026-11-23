using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/System/SysLogQueryHandlers.cs。

/// <summary>
/// 操作日志分页（对应源 GET /monitor/operlog/list）：
/// title 模糊、businessType/businessTypes、operName/operIp 模糊、status 等值、操作时间区间；默认 oper_id 降序。
/// </summary>
public sealed record GetSysOperLogPageQuery(
    PageQuery Page,
    string? Title,
    int? BusinessType,
    int[]? BusinessTypes,
    string? OperName,
    string? OperIp,
    int? Status,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword,
    string? Action = null,
    string? TraceId = null) : IQuery<PageResult<SysOperLogVo>>;

/// <summary>
/// 登录日志分页（对应源 GET /monitor/loginInfo/list）：
/// userName/ipaddr 模糊、clientKey/deviceType/status 等值、访问时间区间；默认 info_id 降序。
/// </summary>
public sealed record GetSysLoginInfoPageQuery(
    PageQuery Page,
    string? UserName,
    string? ClientKey,
    string? DeviceType,
    string? Ipaddr,
    string? Status,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<PageResult<SysLoginInfoVo>>;
