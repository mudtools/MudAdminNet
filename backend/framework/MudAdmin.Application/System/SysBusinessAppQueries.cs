using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

/// <summary>业务应用分页（对应 GET /system/business-app）。</summary>
public sealed record GetSysBusinessAppPageQuery(
    PageQuery Page,
    string? Code,
    string? Name,
    string? Status,
    string? Keyword) : IQuery<PageResult<SysBusinessAppVo>>;

/// <summary>业务应用详情（对应 GET /system/business-app/{id}）。</summary>
public sealed record GetSysBusinessAppQuery(long Id) : IQuery<SysBusinessAppVo?>;

/// <summary>
/// 我的应用（对应 GET /system/business-app/my）：只返回已发布、当前用户可见且至少有一个可用菜单的应用；
/// 可见范围与角色菜单权限取交集，超管不绕过业务应用范围。
/// </summary>
public sealed record GetMySysBusinessAppsQuery : IQuery<IReadOnlyList<SysBusinessAppVo>>;
