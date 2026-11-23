using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;

using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Resource;

/// <summary>
/// 对象存储配置控制器（对应源 SysOssConfigController，/resource/oss/config 路由 1:1 复刻）。
/// 默认配置以 status=Y 标识；changeStatus 会先把全部置 N 再把目标置 Y（源端语义）。
/// </summary>
[ApiController]
[OperLog("对象存储配置")]
[Route("resource/oss/config")]
[Authorize]
public sealed class SysOssConfigController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询配置列表（GET /resource/oss/config/list）</summary>
    [OperLog("对象存储配置", BusinessType.Other, Action = "查询配置列表", Target = "对象存储配置")]
    [HttpGet("list")]
    [RequirePermission("system:ossConfig:list")]
    public async Task<R<PageResult<SysOssConfigVo>>> List([FromQuery] SysOssConfigBo bo, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOssConfigPageQuery(page, bo.ConfigKey, bo.BucketName, bo.Status,
            keyword), ct));

    /// <summary>配置详情（GET /resource/oss/config/{ossConfigId}）</summary>
    [OperLog("对象存储配置", BusinessType.Other, Action = "查询配置详情", Target = "对象存储配置", TargetRouteKey = "ossConfigId")]
    [HttpGet("{ossConfigId:long}")]
    [RequirePermission("system:ossConfig:list")]
    public async Task<R<SysOssConfigVo?>> GetInfo(long ossConfigId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOssConfigQuery(ossConfigId), ct));

    /// <summary>新增配置（POST /resource/oss/config）</summary>
    [HttpPost]
    [RequirePermission("system:ossConfig:add")]
    [OperLog("对象存储配置", BusinessType.Insert, Action = "新增存储配置", Target = "存储配置")]
    public async Task<R<object?>> Add([FromBody] SysOssConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysOssConfigCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改配置（PUT /resource/oss/config）</summary>
    [HttpPut]
    [RequirePermission("system:ossConfig:edit")]
    [OperLog("对象存储配置", BusinessType.Update, Action = "修改存储配置", Target = "存储配置")]
    public async Task<R<object?>> Edit([FromBody] SysOssConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysOssConfigCommand(body), ct);
        return R.Ok();
    }

    /// <summary>切换默认配置（PUT /resource/oss/config/changeStatus）</summary>
    [HttpPut("changeStatus")]
    [RequirePermission("system:ossConfig:edit")]
    [OperLog("对象存储配置", BusinessType.Update, Action = "存储配置状态变更", Target = "存储配置")]
    public async Task<R<object?>> ChangeStatus([FromBody] SysOssConfigBo body, CancellationToken ct)
    {
        await mediator.Send(new ChangeSysOssConfigStatusCommand(body), ct);
        return R.Ok();
    }

    /// <summary>批量删除配置（DELETE /resource/oss/config/{ossConfigIds}，逗号分隔）</summary>
    [HttpDelete("{ossConfigIds}")]
    [RequirePermission("system:ossConfig:remove")]
    [OperLog("对象存储配置", BusinessType.Delete, Action = "删除存储配置", Target = "存储配置", TargetRouteKey = "ossConfigIds")]
    public async Task<R<object?>> Remove([FromRoute] string ossConfigIds, CancellationToken ct)
    {
        var ids = IdListUtils.ParseLongIds(ossConfigIds);
        await mediator.Send(new DeleteSysOssConfigCommand(ids), ct);
        return R.Ok();
    }
}
