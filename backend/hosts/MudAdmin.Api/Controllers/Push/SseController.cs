using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Authentication;
using MudAdmin.Api.Push;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Push;

/// <summary>
/// SSE 推送控制器（对应源端 SseController，路由 <c>/resource/message</c>）：
/// 长连接由前端以 <c>fetch</c> 流式读取建立，访问令牌走 <c>Authorization</c> 请求头
/// （不再拼进 URL，避免 JWT 落进反代/APM 访问日志）；
/// <c>clientid</c> / <c>connectionId</c> 为非敏感标识，走 Query 传参。
/// <para>
/// 本端点只做三件事：解析身份 → 登记会话 → 等待连接被关闭（唯一退出点）。
/// 踢线、会话撤销、心跳、跨节点广播全部由 <see cref="SseSessionManager"/> 发信号，
/// 控制器收口后请求自然结束，不在后台线程 Dispose 响应流。
/// </para>
/// </summary>
[ApiController]
[Route("resource/message")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class SseController(SseSessionManager sessionManager, LoginWelcomeNotifier welcomeNotifier,
    ICurrentUser currentUser, TimeProvider timeProvider) : ControllerBase
{
    /// <summary>
    /// 建立当前登录用户的 SSE 连接（GET /resource/message，text/event-stream）。
    /// </summary>
    /// <param name="connectionId">
    /// 连接标识（前端每标签页生成一次，重连复用）：同一标识重连幂等替换旧连接，不同标识并存（多标签互不踢线）。
    /// 缺省时退化为按令牌登记（同一令牌只保留一条连接）。
    /// </param>
    /// <param name="ct">请求中止令牌（客户端断开/服务停机）</param>
    [SseEndpoint]
    [SkipXss]
    [HttpGet]
    [RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.User,
        Message = "推送连接建立过于频繁")]
    public async Task Connect([FromQuery] string? connectionId, CancellationToken ct)
    {
        // 关闭推送时不得写 SSE 响应头：抛业务异常由 GlobalExceptionFilter 输出 R 错误体（HTTP 200）
        if (!sessionManager.Enabled)
        {
            throw new ServiceException("推送功能未启用");
        }

        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var token = AuthenticationExtensions.ExtractToken(Request);
        if (string.IsNullOrEmpty(token))
        {
            throw new NotLoginException();
        }

        var identity = new SseConnectionIdentity(userId, token, NormalizeConnectionId(connectionId) ?? token,
            timeProvider.GetUtcNow());
        await using var client = await SseClient.BeginAsync(Response, identity, ct, ct);

        // 客户端断开（关页面/断网）与服务端关闭归一：都只取消连接令牌，由等待点收口
        await using var aborted = ct.Register(static state => ((SseClient)state!).Close(), client);
        try
        {
            await sessionManager.ConnectAsync(client, ct);
            // 登录欢迎消息：票据一次性消费，命中后经主题跨节点投递（失败静默，不影响连接）。
            // 顺序不可颠倒 —— 会话必须先登记，投递才可能命中本连接。
            await welcomeNotifier.TryDeliverAsync(userId, currentUser.ClientId, ct);
            await client.WaitForCloseAsync();
        }
        finally
        {
            await sessionManager.DisconnectAsync(client, ct);
        }
    }

    /// <summary>
    /// 规整连接标识：仅接受 <c>[A-Za-z0-9_-]{1,64}</c>（防脏键与日志注入），非法或缺省返回 null。
    /// </summary>
    private static string? NormalizeConnectionId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.Length is > 0 and <= 64
               && trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? trimmed
            : null;
    }
}
