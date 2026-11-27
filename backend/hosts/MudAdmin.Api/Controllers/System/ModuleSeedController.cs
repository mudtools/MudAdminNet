using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Filters;
using MudAdmin.Application.Install;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 模块数据（种子）管理：查看各模块最近一次同步登记，手工触发只补缺同步。
/// 安装向导与启动自动补种使用同一实现；同步不会覆盖已有数据或删除菜单。
/// </summary>
[ApiController]
[OperLog("模块数据")]
[Route("system/module-seed")]
[Authorize]
public sealed class ModuleSeedController(IModuleSeedService moduleSeed, IDemoDataService demoData) : ControllerBase
{
    /// <summary>模块种子登记列表（GET /system/module-seed/list）</summary>
    [OperLog("模块数据", BusinessType.Other, Action = "查询模块登记", Target = "模块数据")]
    [HttpGet("list")]
    [RequirePermission("system:moduleSeed:list")]
    public async Task<R<IReadOnlyList<ModuleSeedVo>>> List(CancellationToken ct)
        => R.Ok(await moduleSeed.ListAsync(ct));

    /// <summary>同步核心与已启用模块的种子数据（POST /system/module-seed/sync）</summary>
    [HttpPost("sync")]
    [RequirePermission("system:moduleSeed:sync")]
    [OperLog("模块数据", BusinessType.Other, Action = "同步模块数据", Target = "模块数据")]
    public async Task<R<ModuleSeedSyncResultVo>> Sync(CancellationToken ct)
        => R.Ok(await moduleSeed.SyncAsync(ct));

    /// <summary>
    /// 导入演示数据（POST /system/module-seed/demo-data）：部门/岗位/演示角色与账号/示例菜单/示例流程/示例单据规则。
    /// 幂等，可重复调用；只补缺，不覆盖用户已有修改。
    /// </summary>
    [HttpPost("demo-data")]
    [RequirePermission("system:moduleSeed:sync")]
    [OperLog("模块数据", BusinessType.Other, Action = "导入演示数据", Target = "模块数据")]
    public async Task<R<DemoDataResultVo>> ImportDemoData(CancellationToken ct)
        => R.Ok(await demoData.ImportAsync(ct));
}
