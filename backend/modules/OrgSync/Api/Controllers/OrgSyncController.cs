using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Dtos;
using MudAdmin.Modules.OrgSync.ReadModels;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.OrgSync.Controllers;

/// <summary>
/// 第三方组织与用户同步（/system/org-sync/*）。
/// 契约：显式 R&lt;T&gt;；权限码 system:orgSync:list|edit|remove|run；
/// 凭据只经部署注入，视图对象不下发 appId/appSecret。
/// </summary>
[ApiController]
[Route("system/org-sync")]
[Authorize]
public sealed class OrgSyncController(IMediator mediator) : ControllerBase
{
    /// <summary>同步源列表</summary>
    [HttpGet("sources")]
    [RequirePermission("system:orgSync:list")]
    [OperLog("查询同步源列表", BusinessType.Query, Action = "查询", Target = "组织同步")]
    public async Task<R<IReadOnlyList<OrgSyncSourceVo>>> ListSources(
        [FromQuery] bool? enabledOnly, CancellationToken ct)
        => R.Ok(await mediator.Send(new ListOrgSyncSourcesQuery(enabledOnly), ct));

    /// <summary>同步源详情</summary>
    [HttpGet("sources/{id:long}")]
    [RequirePermission("system:orgSync:list")]
    [OperLog("查询同步源详情", BusinessType.Query, Action = "查询", Target = "组织同步")]
    public async Task<R<OrgSyncSourceVo?>> GetSource(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetOrgSyncSourceQuery(id), ct));

    /// <summary>新增同步源</summary>
    [HttpPost("sources")]
    [RequirePermission("system:orgSync:edit")]
    [OperLog("新增同步源", BusinessType.Insert, Action = "新增", Target = "组织同步", IsSaveRequestData = false)]
    public async Task<R<long>> CreateSource([FromBody] OrgSyncSourceBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateOrgSyncSourceCommand(body), ct));

    /// <summary>修改同步源（含启用状态与同步范围）</summary>
    [HttpPut("sources/{id:long}")]
    [RequirePermission("system:orgSync:edit")]
    [OperLog("修改同步源", BusinessType.Update, Action = "修改", Target = "组织同步", IsSaveRequestData = false)]
    public async Task<R<long>> UpdateSource(long id, [FromBody] OrgSyncSourceBo body, CancellationToken ct)
    {
        return R.Ok(await mediator.Send(new UpdateOrgSyncSourceCommand(body with { Id = id }), ct));
    }

    /// <summary>更新同步范围（开关与部门范围，不触碰凭据）</summary>
    [HttpPut("sources/{id:long}/scopes")]
    [RequirePermission("system:orgSync:edit")]
    [OperLog("修改同步范围", BusinessType.Update, Action = "修改范围", Target = "组织同步")]
    public async Task<R<bool>> UpdateScopes(long id, [FromBody] OrgSyncScopeBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateOrgSyncSourceScopesCommand(id, body.SyncDepts, body.SyncUsers,
            body.ScopeConfig), ct));

    /// <summary>删除同步源（级联绑定由实现方处理）</summary>
    [HttpDelete("sources/{ids}")]
    [RequirePermission("system:orgSync:remove")]
    [OperLog("删除同步源", BusinessType.Delete, Action = "删除", Target = "组织同步", TargetRouteKey = "ids")]
    public async Task<R<int>> DeleteSources(string ids, CancellationToken ct)
    {
        var deleted = 0;
        foreach (var id in IdListUtils.ParseLongIds(ids))
        {
            if (await mediator.Send(new DeleteOrgSyncSourceCommand(id), ct))
            {
                deleted++;
            }
        }
        return R.Ok(deleted);
    }

    /// <summary>连通性探针（只验凭据，不拉数据、不写库）</summary>
    [HttpPost("sources/{id:long}/probe")]
    [RequirePermission("system:orgSync:edit")]
    [OperLog("同步源连通性探针", BusinessType.Query, Action = "探针", Target = "组织同步")]
    public async Task<R<object?>> Probe(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new ProbeOrgSyncSourceCommand(id), ct));

    /// <summary>试运行（只出计划摘要，不写任何表）</summary>
    [HttpPost("sources/{id:long}/dry-run")]
    [RequirePermission("system:orgSync:run")]
    [RepeatSubmit(IntervalSeconds = 5)]
    [OperLog("试运行组织同步", BusinessType.Other, Action = "试运行", Target = "组织同步")]
    public async Task<R<OrgSyncRunResult>> DryRun(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new TriggerOrgSyncRunCommand(id, DryRun: true), ct));

    /// <summary>立即执行（真实写入，按块事务）</summary>
    [HttpPost("sources/{id:long}/run")]
    [RequirePermission("system:orgSync:run")]
    [RepeatSubmit(IntervalSeconds = 5)]
    [OperLog("执行组织同步", BusinessType.Update, Action = "执行", Target = "组织同步")]
    public async Task<R<OrgSyncRunResult>> Run(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new TriggerOrgSyncRunCommand(id, DryRun: false), ct));

    /// <summary>运行记录分页</summary>
    [HttpGet("runs")]
    [RequirePermission("system:orgSync:list")]
    [OperLog("查询同步运行记录", BusinessType.Query, Action = "查询", Target = "组织同步")]
    public async Task<R<PageResult<OrgSyncRunVo>>> ListRuns(
        [FromQuery] long? sourceId, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 10,
        CancellationToken ct = default)
        => R.Ok(await mediator.Send(new ListOrgSyncRunsQuery(sourceId, pageNum, pageSize), ct));

    /// <summary>运行详情</summary>
    [HttpGet("runs/{id:long}")]
    [RequirePermission("system:orgSync:list")]
    [OperLog("查询同步运行详情", BusinessType.Query, Action = "查询", Target = "组织同步")]
    public async Task<R<OrgSyncRunVo?>> GetRun(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetOrgSyncRunDetailQuery(id), ct));

    /// <summary>运行明细（异常排查入口）</summary>
    [HttpGet("runs/{id:long}/items")]
    [RequirePermission("system:orgSync:list")]
    [OperLog("查询同步运行明细", BusinessType.Query, Action = "查询", Target = "组织同步")]
    public async Task<R<IReadOnlyList<OrgSyncItemLogVo>>> ListRunItems(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new ListOrgSyncItemLogsQuery(id), ct));
}
