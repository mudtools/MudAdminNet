namespace MudAdmin.Api.Push;

/// <summary>SSE 连接身份（建连时由控制器从请求上下文解析一次，之后只读）。</summary>
/// <param name="UserId">连接所属用户（会话表一级键）</param>
/// <param name="Token">连接所属访问令牌（会话撤销按它精确匹配）</param>
/// <param name="ConnectionId">连接标识（前端每个标签页恒定、重连复用 → 幂等替换；缺省退化为 Token）</param>
/// <param name="CreatedAt">建立时刻（连接数超限时按它淘汰最早连接）</param>
public sealed record SseConnectionIdentity(long UserId, string Token, string ConnectionId, DateTimeOffset CreatedAt);

/// <summary>
/// 单条 SSE 连接（对应源 SseEmitter + SseEmitterSessionManager 的连接态）：
/// 帧格式 <c>[id: 消息ID]\n[event: 名称]\ndata: 负载\n\n</c>，注释帧输出 <c>: 注释\n\n</c>。
/// <para>
/// 生命周期：每个连接自持一个"关闭令牌"（<see cref="_lifetime"/>）。踢线、会话撤销、写失败、
/// 客户端断开、宿主停机都只做一件事 —— 发关闭信号（<see cref="Close"/> / <see cref="CloseAsync"/>），
/// 控制器在 <see cref="WaitForCloseAsync"/> 上收口并让本次 HTTP 请求自然结束。
/// 因此"关闭连接"与"结束请求"不再依赖对响应流的跨线程 Dispose。
/// </para>
/// <para>
/// 写帧一律使用连接自身令牌（与请求中止联动），不使用调用方 CancellationToken：
/// 业务命令被取消时不得写出半帧，也不得因此把健康连接判死。
/// 心跳（后台循环）、主题推送（Redis 订阅线程）、关闭帧可能并发写同一连接，内部用信号量串行化。
/// </para>
/// </summary>
public sealed class SseClient : IAsyncDisposable
{
    private readonly HttpResponse _response;
    private readonly CancellationToken _requestAborted;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;

    /// <summary>连接关闭令牌：取消即代表本连接不再写出任何帧</summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>关闭信号（RunContinuationsAsynchronously：避免在 Redis 订阅线程上同步续体）</summary>
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private SseClient(HttpResponse response, SseConnectionIdentity identity, CancellationToken requestAborted)
    {
        _response = response;
        _requestAborted = requestAborted;
        UserId = identity.UserId;
        Token = identity.Token;
        ConnectionId = identity.ConnectionId;
        CreatedAt = identity.CreatedAt;
    }

    /// <summary>连接所属用户</summary>
    public long UserId { get; }

    /// <summary>连接所属访问令牌（撤销联动按它精确匹配，见 <c>CloseByTokenAsync</c>）</summary>
    public string Token { get; }

    /// <summary>连接标识（同一标签页恒定；用于幂等重连与多标签并存）</summary>
    public string ConnectionId { get; }

    /// <summary>建立时刻（连接数超限时淘汰基准）</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>是否已进入关闭状态（关闭后一切写帧直接返回 false）</summary>
    public bool IsClosed => _lifetime.IsCancellationRequested;

    /// <summary>
    /// 初始化 SSE 响应头并返回可写客户端（对应源 prepareSseResponse）。
    /// </summary>
    /// <param name="response">当前 HTTP 响应</param>
    /// <param name="requestAborted">请求中止令牌（<c>HttpContext.RequestAborted</c>），与关闭令牌联动用于中断写入</param>
    /// <param name="identity">连接身份</param>
    /// <param name="ct">仅用于首帧刷新的建连令牌</param>
    public static async Task<SseClient> BeginAsync(HttpResponse response, SseConnectionIdentity identity, CancellationToken requestAborted, CancellationToken ct = default)
    {
        response.ContentType = "text/event-stream; charset=utf-8";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
        await response.Body.FlushAsync(ct);
        return new SseClient(response, identity, requestAborted);
    }

    /// <summary>
    /// 建立"无身份"的独立流（AI 流式对话等请求内短流）：复用同一套帧写出与串行化逻辑，
    /// 但不参与推送会话登记（不踢线、不心跳、不跨节点广播）。
    /// </summary>
    public static Task<SseClient> BeginStreamAsync(HttpResponse response, CancellationToken requestAborted,
        CancellationToken ct = default)
        => BeginAsync(response, new SseConnectionIdentity(0, string.Empty, string.Empty, DateTimeOffset.MinValue), requestAborted, ct);

    /// <summary>等待本连接被关闭（踢线 / 撤销 / 写失败 / 客户端断开 / 宿主停机）——控制器唯一退出点</summary>
    public Task WaitForCloseAsync() => _closed.Task;

    /// <summary>
    /// 发送关闭帧后结束本连接（幂等）。事件名/负载为 null 时只发关闭信号、不写帧，
    /// 用于"客户端已断开/宿主停机"等无法再写的场景。
    /// </summary>
    public async Task CloseAsync(string? eventName, string? data)
    {
        if (IsClosed)
        {
            return;
        }

        if (eventName is not null)
        {
            await TryWriteAsync($"event: {eventName}\ndata: {data}\n\n");
        }

        Close();
    }

    /// <summary>发出关闭信号（幂等、无阻塞）：取消连接令牌并完成 <see cref="WaitForCloseAsync"/></summary>
    public void Close()
    {
        _closed.TrySetResult();
        if (!_lifetime.IsCancellationRequested)
        {
            try
            {
                _lifetime.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 令牌源已释放：无需处理
            }
        }
    }

    /// <summary>请求收口后等待在途写帧退出，再释放连接令牌与写帧信号量。</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Close();
        await _gate.WaitAsync();
        try
        {
            _lifetime.Dispose();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    /// <summary>发送注释帧（connected/heartbeat，对应源 SseEmitter.event().comment）；失败返回 false 不抛异常</summary>
    public Task<bool> SendCommentAsync(string comment) => TryWriteAsync($": {comment}\n\n");

    /// <summary>发送命名事件（data 为 JSON 字符串，对应源 SseEmitter.event().name().data()）</summary>
    public Task<bool> SendEventAsync(string eventName, string data)
        => TryWriteAsync($"event: {eventName}\ndata: {data}\n\n");

    /// <summary>
    /// 发送业务消息帧；<paramref name="messageId"/> 非空时同时写出 SSE <c>id:</c> 字段，
    /// 供前端断线重连后按消息 ID 去重（服务端不做重放，见实施方案 §5.3）。
    /// </summary>
    public Task<bool> SendMessageAsync(string json, long? messageId)
        => TryWriteAsync(messageId is null
            ? $"event: {PushFrame.BusinessEvent}\ndata: {json}\n\n"
            : $"id: {messageId}\nevent: {PushFrame.BusinessEvent}\ndata: {json}\n\n");

    /// <summary>
    /// 串行写帧：关闭后/写失败一律返回 false（不抛异常），写失败视为连接失效并发出关闭信号。
    /// </summary>
    private async Task<bool> TryWriteAsync(string frame)
    {
        if (IsClosed)
        {
            return false;
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, _requestAborted);
            await _gate.WaitAsync(linked.Token);
            try
            {
                if (IsClosed)
                {
                    return false;
                }

                await _response.WriteAsync(frame, linked.Token);
                await _response.Body.FlushAsync(linked.Token);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException
                                       or ObjectDisposedException or InvalidOperationException)
        {
            // 对端已断开/流已关闭：连接作废，交给控制器收口（不向业务侧抛异常）
            Close();
            return false;
        }
    }
}

/// <summary>SSE 线协议常量（前后端约定的帧名）。</summary>
public static class PushFrame
{
    /// <summary>业务消息事件名（data 为 PushPayload 的 camelCase JSON）</summary>
    public const string BusinessEvent = "message";

    /// <summary>踢线事件名（同 connectionId 重连或超出连接上限）</summary>
    public const string KickedEvent = "kicked";

    /// <summary>会话撤销事件名（强踢/登出/停用/改密/令牌过期）</summary>
    public const string RevokedEvent = "revoked";
}
