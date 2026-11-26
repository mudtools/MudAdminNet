using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/System/SysClientQueryHandlers.cs。

/// <summary>
/// 客户端分页（对应源 GET /system/client/list）：
/// clientId/clientKey 模糊、deviceType/status 等值；默认 id 升序 + 前端排序列。
/// </summary>
public sealed record GetSysClientPageQuery(
    PageQuery Page,
    string? ClientId,
    string? ClientKey,
    string? DeviceType,
    string? Status,
    string? Keyword,
    string? Domain = null) : IQuery<PageResult<SysClientVo>>;

/// <summary>客户端详情（对应源 GET /system/client/{id}；规则串同时输出列表）</summary>
public sealed record GetSysClientQuery(long Id) : IQuery<SysClientVo?>;
