using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Application.System;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Controllers.System;

/// <summary>
/// 消息记录控制器（对应源 SysMessageController，/resource/message；登录即可访问）。
/// </summary>
[ApiController]
[Route("resource/message")]
[Authorize]
public sealed class SysMessageController(IMediator mediator) : ControllerBase
{
    /// <summary>当前用户消息盒子（GET /resource/message/box；按 system/notice/workflow 分组）</summary>
    [HttpGet("box")]
    public async Task<R<SysMessageBoxVo>> GetBox(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysMessageBoxQuery(), ct));
}
