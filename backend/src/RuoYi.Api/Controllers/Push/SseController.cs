using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Authentication;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Push;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Api.Controllers.Push;

/// <summary>
/// SSE 推送控制器（对应源 ruoyi-common-push 的 SseController，路由 ${message.path:/resource/message}）：
/// 长连接经 EventSource 建立（token 走 Query，源端同语义）；connector/close 均要求已登录。
/// 会话登记与管理在 <see cref="SseSessionManager"/>（含跨节点 Redis 主题订阅与心跳）。
/// </summary>
[ApiController]
[Route("resource/message")]
[Authorize]
public sealed class SseController(SseSessionManager sessionManager, ICurrentUser currentUser) : ControllerBase
{
    /// <summary>
    /// 建立当前登录用户的 SSE 连接（GET /resource/message，text/event-stream）。
    /// 保持连接直至客户端断开/请求取消；心跳与推送由 <see cref="SseSessionManager"/> 写入。
    /// </summary>
    [SseEndpoint]
    [HttpGet]
    public async Task Connect(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var token = AuthenticationExtensions.ExtractToken(Request) ?? string.Empty;
        var client = await SseClient.BeginAsync(Response, ct);
        await sessionManager.ConnectAsync(userId, token, client, ct);

        try
        {
            // 挂起本请求直至连接被客户端关闭/被踢/请求取消；心跳保活由后台循环负责
            await Task.Delay(Timeout.InfiniteTimeSpan, HttpContext.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // 客户端断开属正常路径
        }
        finally
        {
            await sessionManager.DisconnectAsync(userId, token, CancellationToken.None);
        }
    }

    /// <summary>关闭当前登录用户的 SSE 连接（GET /resource/message/close，对应源 SseController.close）</summary>
    [HttpGet("close")]
    public R<object?> Close()
    {
        if (currentUser.UserId is { } userId)
        {
            var token = AuthenticationExtensions.ExtractToken(Request) ?? string.Empty;
            _ = sessionManager.DisconnectAsync(userId, token);
        }
        return R.Ok();
    }
}