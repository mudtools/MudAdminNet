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
/// 消息记录控制器（对应源 SysMessageController，/resource/message；登录即可访问）。
/// </summary>
[ApiController]
[Route("resource/message")]
[Authorize]
public sealed class SysMessageController(IMediator mediator) : ControllerBase
{
    /// <summary>当前用户消息盒子（GET /resource/message/box；按 system/notice/workflow 分组）</summary>
    [OperLog("消息盒子", BusinessType.Other, Action = "查询消息盒子", Target = "站内消息")]
    [HttpGet("box")]
    public async Task<R<SysMessageBoxVo>> GetBox(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysMessageBoxQuery(), ct));
}
