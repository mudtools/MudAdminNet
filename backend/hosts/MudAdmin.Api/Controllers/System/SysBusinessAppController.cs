using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 业务应用目录（/system/business-app）：管理端治理接口 + 业务端“我的应用”。
/// 菜单与可见范围由服务端强制执行；发布/下架使用版本 CAS 防止表单停留期间覆盖他人修改。
/// </summary>
[ApiController]
[OperLog("业务应用")]
[Route("system/business-app")]
[Authorize]
public sealed class SysBusinessAppController(IMediator mediator) : ControllerBase
{
    /// <summary>我的应用（GET /system/business-app/my；登录即可访问）</summary>
    [OperLog("业务应用", BusinessType.Query, Action = "查询我的应用", Target = "业务应用")]
    [HttpGet("my")]
    [ClientAccess("admin,biz", "pc,app")]
    public async Task<R<IReadOnlyList<SysBusinessAppVo>>> My(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetMySysBusinessAppsQuery(), ct));

    /// <summary>业务应用分页（GET /system/business-app）</summary>
    [OperLog("业务应用", BusinessType.Query, Action = "查询业务应用列表", Target = "业务应用")]
    [HttpGet]
    [RequirePermission("system:business-app:list")]
    public async Task<R<PageResult<SysBusinessAppVo>>> List([FromQuery] SysBusinessAppBo app,
        [FromQuery] PageQuery page, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysBusinessAppPageQuery(page, app.Code, app.Name, app.Status, keyword), ct));

    /// <summary>业务应用详情（GET /system/business-app/{id}）</summary>
    [OperLog("业务应用", BusinessType.Query, Action = "查询业务应用详情", Target = "业务应用",
        TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("system:business-app:query", "system:business-app:edit")]
    public async Task<R<SysBusinessAppVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysBusinessAppQuery(id), ct));

    /// <summary>新增业务应用（POST /system/business-app）</summary>
    [HttpPost]
    [RequirePermission("system:business-app:add")]
    [OperLog("业务应用", BusinessType.Insert, Action = "新增业务应用", Target = "业务应用")]
    public async Task<R<object?>> Add([FromBody] SysBusinessAppBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysBusinessAppCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改业务应用（PUT /system/business-app/{id}）</summary>
    [HttpPut("{id:long}")]
    [RequirePermission("system:business-app:edit")]
    [OperLog("业务应用", BusinessType.Update, Action = "修改业务应用", Target = "业务应用", TargetRouteKey = "id")]
    public async Task<R<object?>> Edit(long id, [FromBody] SysBusinessAppBo body, CancellationToken ct)
    {
        body.Id = id;
        await mediator.Send(new UpdateSysBusinessAppCommand(body), ct);
        return R.Ok();
    }

    /// <summary>替换业务应用菜单（PUT /system/business-app/{id}/menus）</summary>
    [HttpPut("{id:long}/menus")]
    [RequirePermission("system:business-app:edit")]
    [OperLog("业务应用", BusinessType.Update, Action = "配置业务应用菜单", Target = "业务应用", TargetRouteKey = "id")]
    public async Task<R<object?>> UpdateMenus(long id, [FromBody] SysBusinessAppMenusBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysBusinessAppMenusCommand(id, body), ct);
        return R.Ok();
    }

    /// <summary>发布业务应用（POST /system/business-app/{id}/publish）</summary>
    [HttpPost("{id:long}/publish")]
    [RequirePermission("system:business-app:publish")]
    [OperLog("业务应用", BusinessType.Update, Action = "发布业务应用", Target = "业务应用", TargetRouteKey = "id")]
    public async Task<R<object?>> Publish(long id, [FromBody] SysBusinessAppVersionBo body, CancellationToken ct)
    {
        await mediator.Send(new PublishSysBusinessAppCommand(id, body.Version), ct);
        return R.Ok();
    }

    /// <summary>下架业务应用（POST /system/business-app/{id}/offline）</summary>
    [HttpPost("{id:long}/offline")]
    [RequirePermission("system:business-app:publish")]
    [OperLog("业务应用", BusinessType.Update, Action = "下架业务应用", Target = "业务应用", TargetRouteKey = "id")]
    public async Task<R<object?>> Offline(long id, [FromBody] SysBusinessAppVersionBo body, CancellationToken ct)
    {
        await mediator.Send(new OfflineSysBusinessAppCommand(id, body.Version), ct);
        return R.Ok();
    }

    /// <summary>删除业务应用（DELETE /system/business-app/{ids}；逗号分隔，仅未发布且无菜单）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("system:business-app:remove")]
    [OperLog("业务应用", BusinessType.Delete, Action = "删除业务应用", Target = "业务应用", TargetRouteKey = "ids")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysBusinessAppCommand(IdListUtils.ParseLongIds(ids)), ct);
        return R.Ok();
    }
}
