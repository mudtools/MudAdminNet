using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 社会化关系控制器（对应源 SysSocialController，/system/social）。
/// 源端仅暴露"当前登录用户的绑定列表"，无权限注解（登录即可）。
/// </summary>
[ApiController]
[Route("system/social")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class SysSocialController(IMediator mediator) : ControllerBase
{
    /// <summary>当前用户社会化账号绑定列表（GET /system/social/list）</summary>
    [OperLog("账号授权", BusinessType.Query, Action = "查询社交绑定", Target = "第三方账号")]
    [HttpGet("list")]
    public async Task<R<IReadOnlyList<SysSocialVo>>> List(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysSocialListQuery(), ct));
}
