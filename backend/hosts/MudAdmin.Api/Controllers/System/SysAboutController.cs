using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 关于/服务信息控制器（/system/about）。
/// 只返回产品标识、版本与宿主运行时，登录即可查看，因此不挂权限码；
/// 进程/CPU/磁盘/依赖健康等运行指标仍由 /monitor/server/info（权限 monitor:admin:list）承担。
/// </summary>
[ApiController]
[Route("system/about")]
[Authorize]
public sealed class SysAboutController(IMediator mediator, IHostEnvironment hostEnvironment) : ControllerBase
{
    /// <summary>后端服务信息（GET /system/about）</summary>
    [OperLog("系统信息", BusinessType.Query, Action = "查看后端服务信息", Target = "系统信息")]
    [HttpGet]
    public async Task<R<AboutInfoVo>> Info(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAboutInfoQuery(hostEnvironment.EnvironmentName), ct));
}
