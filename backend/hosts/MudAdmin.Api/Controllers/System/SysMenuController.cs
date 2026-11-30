using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Filters;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;

using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 菜单控制器（对应源 SysMenuController，/system/menu 路由 1:1 复刻）。
/// getRouters 供登录后动态路由使用（无权限注解）；其余端点权限码与源 @SaCheckPermission 一致
/// （源端另叠加 @SaCheckRole(superadmin)，由全局权限过滤器对超管放行等价实现）。
/// </summary>
[ApiController]
[OperLog("菜单管理")]
[Route("system/menu")]
[Authorize]
public sealed class SysMenuController(IMediator mediator) : ControllerBase
{
    /// <summary>
    /// 获取当前用户路由信息（GET /system/menu/getRouters）。
    /// 三端共用：pc 两端取全量导航，APP（deviceType=app）由 Handler 按 Mobile 标记剪枝，
    /// 因此设备类型必须放行 app，否则 APP 入口目录拿不到数据。
    /// </summary>
    [OperLog("菜单管理", BusinessType.Query, Action = "查询当前用户路由", Target = "菜单")]
    [HttpGet("getRouters")]
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<IReadOnlyList<RouterVo>>> GetRouters(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetRoutersQuery(), ct));

    /// <summary>查询菜单列表（GET /system/menu/list；超管全量，普通用户按角色过滤）</summary>
    [OperLog("菜单管理", BusinessType.Query, Action = "查询菜单列表", Target = "菜单")]
    [HttpGet("list")]
    [RequirePermission("system:menu:list")]
    public async Task<R<IReadOnlyList<SysMenuVo>>> List([FromQuery] SysMenuBo menu,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysMenuListQuery(menu.MenuName, menu.Visible, menu.Status,
            menu.MenuType, menu.ParentId, keyword, menu.Domain, menu.BusinessAppId, menu.Mobile), ct));

    /// <summary>根据菜单编号获取详细信息（GET /system/menu/{menuId}）</summary>
    [OperLog("菜单管理", BusinessType.Query, Action = "查询菜单详情", Target = "菜单", TargetRouteKey = "menuId")]
    [HttpGet("{menuId:long}")]
    [RequirePermission("system:menu:query")]
    public async Task<R<SysMenuVo?>> GetInfo(long menuId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysMenuQuery(menuId), ct));

    /// <summary>获取菜单下拉树列表（GET /system/menu/treeselect；domain 与列表口径一致）</summary>
    [OperLog("菜单管理", BusinessType.Query, Action = "查询菜单树", Target = "菜单")]
    [HttpGet("treeselect")]
    [RequirePermission("system:menu:query")]
    public async Task<R<IReadOnlyList<SysMenuTreeVo>>> Treeselect([FromQuery] SysMenuBo menu, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysMenuTreeSelectQuery(menu.MenuName, menu.Visible, menu.Status,
            menu.MenuType, menu.ParentId, menu.Domain), ct));

    /// <summary>加载对应角色菜单列表树（GET /system/menu/roleMenuTreeselect/{roleId}?domain=；domain 必填，按域裁剪树与勾选集合）</summary>
    [OperLog("菜单管理", BusinessType.Query, Action = "查询角色菜单树", Target = "菜单", TargetRouteKey = "roleId")]
    [HttpGet("roleMenuTreeselect/{roleId:long}")]
    [RequirePermission("system:menu:query")]
    public async Task<R<SysRoleMenuTreeVo>> RoleMenuTreeselect(long roleId, [FromQuery] string? domain,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetRoleMenuTreeSelectQuery(roleId, domain), ct));

    /// <summary>新增菜单（POST /system/menu；名称唯一 + 外链地址 + 路由唯一）</summary>
    [HttpPost]
    [RequirePermission("system:menu:add")]
    [OperLog("菜单管理", BusinessType.Insert, Action = "新增菜单", Target = "菜单")]
    public async Task<R<object?>> Add([FromBody] SysMenuBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysMenuCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改菜单（PUT /system/menu；上级不能选自己 + 路由唯一）</summary>
    [HttpPut]
    [RequirePermission("system:menu:edit")]
    [OperLog("菜单管理", BusinessType.Update, Action = "修改菜单", Target = "菜单")]
    public async Task<R<object?>> Edit([FromBody] SysMenuBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysMenuCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除菜单（DELETE /system/menu/{menuId}；子菜单/已分配 → 警告码 601）</summary>
    [HttpDelete("{menuId:long}")]
    [RequirePermission("system:menu:remove")]
    [OperLog("菜单管理", BusinessType.Delete, Action = "删除菜单", Target = "菜单", TargetRouteKey = "menuId")]
    public async Task<R<object?>> Remove(long menuId, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysMenuCommand(menuId), ct);
        return R.Ok();
    }

    /// <summary>批量级联删除菜单（DELETE /system/menu/cascade/{menuIds}，逗号分隔）</summary>
    [HttpDelete("cascade/{menuIds}")]
    [RequirePermission("system:menu:remove")]
    [OperLog("菜单管理", BusinessType.Delete, Action = "级联删除菜单", Target = "菜单", TargetRouteKey = "menuIds")]
    public async Task<R<object?>> CascadeRemove([FromRoute] string menuIds, CancellationToken ct)
    {
        var ids = IdListUtils.ParseLongIds(menuIds);
        await mediator.Send(new DeleteSysMenuCascadeCommand(ids), ct);
        return R.Ok();
    }
}
