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
/// 部门控制器（对应源 SysDeptController，/system/dept 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;；权限码与源 @SaCheckPermission 一致；
/// 数据范围/名称唯一/下级与用户岗位占用等规则在 Application/Domain 层。
/// </summary>
[ApiController]
[OperLog("部门管理")]
[Route("system/dept")]
[Authorize]
public sealed class SysDeptController(IMediator mediator) : ControllerBase
{
    /// <summary>查询部门列表（GET /system/dept/list；源端不分页，返回扁平列表）</summary>
    [OperLog("部门管理", BusinessType.Query, Action = "查询部门列表", Target = "部门")]
    [HttpGet("list")]
    [RequirePermission("system:dept:list")]
    public async Task<R<IReadOnlyList<SysDeptVo>>> List(
        [FromQuery] SysDeptBo dept,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptListQuery(dept.DeptId, dept.ParentId, dept.DeptName,
            dept.DeptCategory, dept.Status, dept.BelongDeptId, QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    // 说明：源端 SysDeptController 无 /export 端点（部门为树形结构，前端不提供导出），故此处不实现。

    /// <summary>查询部门列表（排除指定节点及其后代；GET /system/dept/list/exclude/{deptId}）</summary>
    [OperLog("部门管理", BusinessType.Query, Action = "查询部门列表（排除节点）", Target = "部门", TargetRouteKey = "deptId")]
    [HttpGet("list/exclude/{deptId:long}")]
    [RequirePermission("system:dept:list")]
    public async Task<R<IReadOnlyList<SysDeptVo>>> ExcludeChild(long deptId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptExcludeChildQuery(deptId), ct));

    /// <summary>根据部门编号获取详细信息（GET /system/dept/{deptId}；含数据范围校验与 parentName）</summary>
    [OperLog("部门管理", BusinessType.Query, Action = "查询部门详情", Target = "部门", TargetRouteKey = "deptId")]
    [HttpGet("{deptId:long}")]
    [RequirePermission("system:dept:query")]
    public async Task<R<SysDeptVo?>> GetInfo(long deptId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptQuery(deptId), ct));

    /// <summary>新增部门（POST /system/dept；同父级名称唯一 + 父部门必须正常）</summary>
    [HttpPost]
    [RequirePermission("system:dept:add")]
    [OperLog("部门管理", BusinessType.Insert, Action = "新增部门", Target = "部门")]
    public async Task<R<object?>> Add([FromBody] SysDeptBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysDeptCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改部门（PUT /system/dept；数据范围 + 祖级列表级联 + 父级自动启用）</summary>
    [HttpPut]
    [RequirePermission("system:dept:edit")]
    [OperLog("部门管理", BusinessType.Update, Action = "修改部门", Target = "部门")]
    public async Task<R<object?>> Edit([FromBody] SysDeptBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysDeptCommand(body), ct);
        return R.Ok();
    }

    /// <summary>
    /// 删除部门（DELETE /system/dept/{deptId}）：
    /// 默认部门/存在下级/存在用户/存在岗位 → 警告码 601（源 R.warn）。
    /// </summary>
    [HttpDelete("{deptId:long}")]
    [RequirePermission("system:dept:remove")]
    [OperLog("部门管理", BusinessType.Delete, Action = "删除部门", Target = "部门", TargetRouteKey = "deptId")]
    public async Task<R<object?>> Remove(long deptId, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysDeptCommand(deptId), ct);
        return R.Ok();
    }

    /// <summary>部门选择框列表（GET /system/dept/optionselect；仅正常状态，deptIds 可选）</summary>
    [OperLog("部门管理", BusinessType.Query, Action = "查询部门选项", Target = "部门")]
    [HttpGet("optionselect")]
    [RequirePermission("system:dept:query")]
    public async Task<R<IReadOnlyList<SysDeptVo>>> Optionselect([FromQuery] long[]? deptIds, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptOptionsQuery(deptIds), ct));
}
