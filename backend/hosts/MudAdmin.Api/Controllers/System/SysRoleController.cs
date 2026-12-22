using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Pdf;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;


using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 角色控制器（/system/role 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;；权限码与源 @SaCheckPermission 一致；
/// 内置角色保护/数据范围/已分配校验在 Application/Domain 层。
/// </summary>
[ApiController]
[OperLog("角色管理")]
[Route("system/role")]
[Authorize]
public sealed class SysRoleController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IPdfExporter pdfExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询角色列表（GET /system/role/list）</summary>
    [OperLog("角色管理", BusinessType.Query, Action = "查询角色列表", Target = "角色")]
    [HttpGet("list")]
    [RequirePermission("system:role:list")]
    public async Task<R<PageResult<SysRoleVo>>> List(
        [FromQuery] SysRoleBo role,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysRolePageQuery(page, role.RoleId, role.RoleName, role.RoleKey,
            role.Status, QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    /// <summary>导出角色（POST /system/role/export；筛选条件走 query，数据权限照常生效）</summary>
    [HttpPost("export")]
    [RequirePermission("system:role:export")]
    [OperLog("角色管理", BusinessType.Export, Action = "导出角色", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] SysRoleBo role,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysRoleExportQuery(role.RoleId, role.RoleName, role.RoleKey,
            role.Status, QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "角色数据", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("角色数据"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>导出角色 PDF（POST /system/role/exportPdf；筛选与数据权限与 Excel 一致）</summary>
    [HttpPost("exportPdf")]
    [RequirePermission("system:role:export")]
    [OperLog("角色管理", BusinessType.Export, Action = "导出角色PDF", IsSaveResponseData = false)]
    public async Task<FileContentResult> ExportPdf([FromQuery] SysRoleBo role,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetSysRoleExportQuery(role.RoleId, role.RoleName, role.RoleKey,
            role.Status, QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct);
        var content = await pdfExporter.ExportAsync(rows, "角色数据", ct);
        var file = new PdfFile(content, exportNaming.Timestamped("角色数据"));
        return File(file.Content, PdfFile.ContentType, file.FileName);
    }

    /// <summary>根据角色编号获取详细信息（GET /system/role/{roleId}；含数据范围校验）</summary>
    [OperLog("角色管理", BusinessType.Query, Action = "查询角色详情", Target = "角色", TargetRouteKey = "roleId")]
    [HttpGet("{roleId:long}")]
    [RequirePermission("system:role:query")]
    public async Task<R<SysRoleVo?>> GetInfo(long roleId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysRoleQuery(roleId), ct));

    /// <summary>新增角色（POST /system/role；内置标识符保护 + 名称/权限字符唯一 + 菜单授权）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("system:role:add")]
    [OperLog("角色管理", BusinessType.Insert, Action = "新增角色", Target = "角色")]
    public async Task<R<object?>> Add([FromBody] SysRoleBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysRoleCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改角色基础信息（PUT /system/role；不含菜单与数据权限）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("system:role:edit")]
    [OperLog("角色管理", BusinessType.Update, Action = "修改角色", Target = "角色")]
    public async Task<R<object?>> Edit([FromBody] SysRoleBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysRoleCommand(body), ct);
        return R.Ok();
    }

    /// <summary>
    /// 按域重建角色菜单授权（PUT /system/role/menus；返回新版本号供前端回写）。
    /// 只替换 body.domain 域的关联，另一域既有授权不受影响。
    /// </summary>
    [HttpPut("menus")]
    [RepeatSubmit]
    [RequirePermission("system:role:edit")]
    [OperLog("角色管理", BusinessType.Grant, Action = "分配菜单权限", Target = "角色")]
    public async Task<R<int>> EditMenus([FromBody] SysRoleMenusBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateSysRoleMenusCommand(body), ct));

    /// <summary>修改角色数据权限（PUT /system/role/data-scope；返回新版本号供前端回写）</summary>
    [HttpPut("data-scope")]
    [RepeatSubmit]
    [RequirePermission("system:role:edit")]
    [OperLog("角色管理", BusinessType.Grant, Action = "分配数据权限", Target = "角色")]
    public async Task<R<int>> EditDataScope([FromBody] SysRoleDataScopeBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateSysRoleDataScopeCommand(body), ct));

    /// <summary>修改角色状态（PUT /system/role/changeStatus；已分配禁止停用）</summary>
    [HttpPut("changeStatus")]
    [RepeatSubmit]
    [RequirePermission("system:role:edit")]
    [OperLog("角色管理", BusinessType.Update, Action = "角色状态变更", Target = "角色")]
    public async Task<R<object?>> ChangeStatus([FromBody] SysRoleBo body, CancellationToken ct)
    {
        await mediator.Send(new ChangeSysRoleStatusCommand(body), ct);
        return R.Ok();
    }

    /// <summary>删除角色（DELETE /system/role/{roleIds}，逗号分隔；内置/已分配角色禁止删除）</summary>
    [HttpDelete("{roleIds}")]
    [RequirePermission("system:role:remove")]
    [OperLog("角色管理", BusinessType.Delete, Action = "删除角色", Target = "角色", TargetRouteKey = "roleIds")]
    public async Task<R<object?>> Remove([FromRoute] string roleIds, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysRoleCommand(IdListUtils.ParseLongIds(roleIds)), ct);
        return R.Ok();
    }

    /// <summary>角色选择框列表（GET /system/role/optionselect；仅正常状态）</summary>
    [OperLog("角色管理", BusinessType.Query, Action = "查询角色选项", Target = "角色")]
    [HttpGet("optionselect")]
    [RequirePermission("system:role:query")]
    public async Task<R<IReadOnlyList<SysRoleVo>>> Optionselect([FromQuery] long[]? roleIds, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysRoleOptionsQuery(roleIds), ct));

    /// <summary>
    /// 角色菜单授权树（GET /system/role/{roleId}/menu-tree?domain=；授权视图返回本域全量目录）。
    /// 配角色不应要求菜单管理权限，故从 /system/menu/roleMenuTreeselect 迁到角色域。
    /// </summary>
    [OperLog("角色管理", BusinessType.Query, Action = "查询角色菜单树", Target = "角色", TargetRouteKey = "roleId")]
    [HttpGet("{roleId:long}/menu-tree")]
    [RequirePermission("system:role:query")]
    public async Task<R<SysRoleMenuTreeVo>> MenuTree(long roleId, [FromQuery] string? domain, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetRoleMenuTreeSelectQuery(roleId, domain, AuthorizationView: true), ct));

    /// <summary>角色部门树（GET /system/role/deptTree/{roleId}；checkedKeys + depts）</summary>
    [OperLog("角色管理", BusinessType.Query, Action = "查询角色部门树", Target = "角色", TargetRouteKey = "roleId")]
    [HttpGet("deptTree/{roleId:long}")]
    [RequirePermission("system:role:query")]
    public async Task<R<SysRoleDeptTreeVo>> RoleDeptTreeselect(long roleId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysRoleDeptTreeQuery(roleId), ct));

    /// <summary>查询已分配用户角色列表（GET /system/role/authUser/allocatedList）</summary>
    [OperLog("角色管理", BusinessType.Query, Action = "查询已分配用户", Target = "角色")]
    [HttpGet("authUser/allocatedList")]
    [RequirePermission("system:role:list")]
    public async Task<R<PageResult<SysUserVo>>> AllocatedList(
        [FromQuery] SysUserBo user,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysUserAllocatedPageQuery(page, user.UserName, user.NickName,
            user.Status, user.PhoneNumber, user.RoleId, keyword), ct));

    /// <summary>查询未分配用户角色列表（GET /system/role/authUser/unallocatedList）</summary>
    [OperLog("角色管理", BusinessType.Query, Action = "查询未分配用户", Target = "角色")]
    [HttpGet("authUser/unallocatedList")]
    [RequirePermission("system:role:list")]
    public async Task<R<PageResult<SysUserVo>>> UnallocatedList(
        [FromQuery] SysUserBo user,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysUserUnallocatedPageQuery(page, user.UserName, user.NickName,
            user.Status, user.PhoneNumber, user.RoleId, keyword), ct));

    /// <summary>取消授权用户（PUT /system/role/authUser/cancel）</summary>
    [HttpPut("authUser/cancel")]
    [RequirePermission("system:role:edit")]
    [OperLog("角色管理", BusinessType.Grant, Action = "取消用户授权", Target = "角色")]
    public async Task<R<object?>> CancelAuthUser([FromBody] SysUserRoleBo body, CancellationToken ct)
    {
        await mediator.Send(new CancelSysUserAuthCommand(body.UserId, body.RoleId), ct);
        return R.Ok();
    }

    /// <summary>批量取消授权用户（PUT /system/role/authUser/cancelAll?roleId=&amp;userIds=）</summary>
    [HttpPut("authUser/cancelAll")]
    [RequirePermission("system:role:edit")]
    [OperLog("角色管理", BusinessType.Grant, Action = "批量取消用户授权", Target = "角色", TargetRouteKey = "roleId")]
    public async Task<R<object?>> CancelAuthUserAll([FromQuery] long roleId, [FromQuery] long[]? userIds,
        CancellationToken ct)
    {
        await mediator.Send(new CancelAllSysUserAuthCommand(roleId, userIds ?? []), ct);
        return R.Ok();
    }

    /// <summary>批量选择用户授权（PUT /system/role/authUser/selectAll?roleId=&amp;userIds=）</summary>
    [HttpPut("authUser/selectAll")]
    [RequirePermission("system:role:edit")]
    [OperLog("角色管理", BusinessType.Grant, Action = "批量授权用户", Target = "角色", TargetRouteKey = "roleId")]
    public async Task<R<object?>> SelectAuthUserAll([FromQuery] long roleId, [FromQuery] long[]? userIds,
        CancellationToken ct)
    {
        await mediator.Send(new SelectAllSysUserAuthCommand(roleId, userIds ?? []), ct);
        return R.Ok();
    }

}
