using Microsoft.AspNetCore.Http;

namespace RuoYi.Api.Push;

/// <summary>
/// 单条 SSE 连接的响应封装（对应源 SseEmitter）：
/// 帧格式 `[event: 名称]data: 负载\n\n`；`SendCommentAsync` 输出 `: 注释\n\n`。
/// 心跳（后台循环）与消息推送（Redis 订阅线程）可能并发写同一连接，内部用信号量串行化，
/// 避免 .NET 响应流并发写冲突。
/// </summary>
public sealed class SseClient : IDisposable
{
    private readonly HttpResponse _response;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private SseClient(HttpResponse response) => _response = response;

    /// <summary>
    /// 初始化 SSE 响应头并返回可写客户端（对应源 prepareSseResponse）。
    /// </summary>
    public static async Task<SseClient> BeginAsync(HttpResponse response, CancellationToken ct)
    {
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
        await response.Body.FlushAsync(ct);
        return new SseClient(response);
    }

    /// <summary>发送注释帧（connected/heartbeat/disconnected，对应源 SseEmitter.event().comment）</summary>
    public Task SendCommentAsync(string comment, CancellationToken ct = default)
        => WriteAsync($": {comment}\n\n", ct);

    /// <summary>发送命名事件（data 为 JSON 字符串，对应源 SseEmitter.event().name().data()）</summary>
    public Task SendEventAsync(string name, string data, CancellationToken ct = default)
        => WriteAsync($"event: {name}\ndata: {data}\n\n", ct);

    public void Dispose() => _gate.Dispose();

    private async Task WriteAsync(string frame, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await _response.WriteAsync(frame, ct);
            await _response.Body.FlushAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }
}