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

/// <summary>菜单下拉树（对应源 GET /system/menu/treeselect；节点含 menuType/icon/visible/status），Domain 与列表口径一致</summary>
public sealed record GetSysMenuTreeSelectQuery(
    string? MenuName,
    string? Visible,
    string? Status,
    string? MenuType,
    long? ParentId,
    string? Domain = null) : IQuery<IReadOnlyList<SysMenuTreeVo>>;

/// <summary>
/// 角色菜单授权树（GET /system/role/{roleId}/menu-tree；checkedKeys + menus）。
/// Domain 为授权页签所属域（admin/biz，必填）：树与 checkedKeys 同时按域裁剪，另一域授权不进入该页签。
/// AuthorizationView=true 时返回本域全量目录（只含菜单名/权限标识等配置元数据），
/// 供委派管理员给他人授权自己未见过的菜单；菜单管理页仍为 false，按操作者自身授权裁剪。
/// </summary>
public sealed record GetRoleMenuTreeSelectQuery(long RoleId, string? Domain = null, bool AuthorizationView = false)
    : IQuery<SysRoleMenuTreeVo>;

/// <summary>当前用户动态路由（对应源 GET /system/menu/getRouters）</summary>
public sealed record GetRoutersQuery : IQuery<IReadOnlyList<RouterVo>>;
