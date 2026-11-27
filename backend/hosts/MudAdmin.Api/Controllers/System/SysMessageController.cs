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
[ClientAccess("admin,biz", "pc,app")]
public sealed class SysMessageController(IMediator mediator) : ControllerBase
{
    /// <summary>当前用户消息盒子（GET /resource/message/box；按分类分页返回）</summary>
    [OperLog("消息盒子", BusinessType.Other, Action = "查询消息盒子", Target = "站内消息")]
    [HttpGet("box")]
    public async Task<R<SysMessageBoxVo>> GetBox(
        [FromQuery(Name = "category")] string? category,
        [FromQuery(Name = "pageNum")] int pageNum,
        [FromQuery(Name = "pageSize")] int pageSize,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysMessageBoxQuery(
            string.IsNullOrWhiteSpace(category) ? "notice" : category,
            pageNum <= 0 ? 1 : pageNum,
            pageSize <= 0 ? 20 : pageSize), ct));

    /// <summary>单条消息已读（PUT /resource/message/read/{messageId}）；重复调用幂等</summary>
    [OperLog("消息已读", BusinessType.Update, Action = "标记消息已读", Target = "站内消息", TargetRouteKey = "messageId")]
    [HttpPut("read/{messageId:long}")]
    public async Task<R<bool>> MarkRead(long messageId, CancellationToken ct)
        => R.Ok(await mediator.Send(new MarkSysMessageReadCommand(messageId), ct));

    /// <summary>批量消息已读（POST /resource/message/read/batch）；重复调用幂等</summary>
    [OperLog("消息已读", BusinessType.Update, Action = "批量标记消息已读", Target = "站内消息")]
    [HttpPost("read/batch")]
    public async Task<R<int>> BatchMarkRead([FromBody] SysMessageReadBatchBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new BatchMarkSysMessageReadCommand(body), ct));
}
