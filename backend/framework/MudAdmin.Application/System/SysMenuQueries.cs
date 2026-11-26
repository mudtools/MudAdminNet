using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 查询菜单列表（对应源 GET /system/menu/list）：
/// 超管返回全量；普通用户按"角色-菜单"关联过滤（仅角色正常）。筛选：menuName 模糊、visible/status/menuType/parentId 等值。
/// </summary>
public sealed record GetSysMenuListQuery(
    string? MenuName,
    string? Visible,
    string? Status,
    string? MenuType,
    long? ParentId,
    string? Keyword,
    string? Domain = null,
    long? BusinessAppId = null,
    bool? Mobile = null) : IQuery<IReadOnlyList<SysMenuVo>>;

/// <summary>菜单详情（对应源 GET /system/menu/{menuId}）</summary>
public sealed record GetSysMenuQuery(long MenuId) : IQuery<SysMenuVo?>;

/// <summary>菜单下拉树（对应源 GET /system/menu/treeselect；节点含 menuType/icon/visible/status）</summary>
public sealed record GetSysMenuTreeSelectQuery(
    string? MenuName,
    string? Visible,
    string? Status,
    string? MenuType,
    long? ParentId) : IQuery<IReadOnlyList<SysMenuTreeVo>>;

/// <summary>角色菜单树（对应源 GET /system/menu/roleMenuTreeselect/{roleId}；checkedKeys + menus）</summary>
public sealed record GetRoleMenuTreeSelectQuery(long RoleId) : IQuery<SysRoleMenuTreeVo>;

/// <summary>当前用户动态路由（对应源 GET /system/menu/getRouters）</summary>
public sealed record GetRoutersQuery : IQuery<IReadOnlyList<RouterVo>>;
