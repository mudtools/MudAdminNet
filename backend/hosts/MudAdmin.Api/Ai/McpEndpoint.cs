using System.Text.Json;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MudAdmin.Api.Ai;

/// <summary>
/// MCP Streamable HTTP 端点（docs §5.8）：
/// 协议解析/方法分发/工具调用全部交给 ModelContextProtocol SDK（<see cref="McpServer"/> +
/// <see cref="StreamableHttpServerTransport"/>），本类只做 ASP.NET Core 适配（会话、请求流、SSE 回写、鉴权）。
/// 会话语义：
/// <list type="bullet">
/// <item>initialize（无会话头）→ 新建会话并回写 <c>Mcp-Session-Id</c> 响应头；</item>
/// <item>携带会话头 → 复用同一 transport/server（空闲 30 分钟回收）；未知会话返回 404；</item>
/// <item>无会话头的非 initialize 请求 → 一次性无状态处理（兼容简单客户端/探针）；</item>
/// <item>DELETE /mcp → 终止会话，返回 204。</item>
/// </list>
/// </summary>
public static class McpEndpoint
{
    /// <summary>端点路径</summary>
    public const string Path = "/mcp";

    /// <summary>单次请求处理超时（秒）</summary>
    private const int RequestTimeoutSeconds = 60;

    /// <summary>映射 /mcp（POST 会话请求、DELETE 终止会话、GET 不支持）</summary>
    public static RouteGroupBuilder MapMudAdminMcp(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Path);
        group.MapPost("", HandlePostAsync);
        group.MapDelete("", HandleDeleteAsync);
        group.MapGet("", HandleGetAsync);
        return group;
    }

    private static async Task HandlePostAsync(HttpContext context, McpSessionStore sessions,
        McpToolsetFactory toolset, ILoggerFactory loggerFactory)
    {
        if (!context.Request.HasJsonContentType())
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));

        string raw;
        string? method;
        try
        {
            using var document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: timeout.Token);
            raw = document.RootElement.GetRawText();
            method = document.RootElement.TryGetProperty("method", out var methodElement)
                ? methodElement.GetString()
                : null;
        }
        catch (JsonException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        JsonRpcMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<JsonRpcMessage>(raw, McpJsonUtilities.DefaultOptions);
        }
        catch (JsonException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (message is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        await sessions.SweepAsync();

        var sessionId = context.Request.Headers[McpSessionStore.SessionHeader].ToString();
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            var existing = sessions.Get(sessionId);
            if (existing is null)
            {
                // 会话已过期/不存在：按规范让客户端重新 initialize
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await WriteSessionResponseAsync(existing, message, context, timeout.Token);
            return;
        }

        var options = toolset.Create(context.RequestServices);
        if (string.Equals(method, "initialize", StringComparison.Ordinal))
        {
            var created = sessions.Create(options);
            context.Response.Headers[McpSessionStore.SessionHeader] = created.Id;
            await WriteSessionResponseAsync(created, message, context, timeout.Token);
            return;
        }

        // 兼容模式：无会话头的非 initialize 请求一次性处理，不建立会话
        await WriteTransientResponseAsync(options, message, context, loggerFactory, timeout.Token);
    }

    private static async Task HandleDeleteAsync(HttpContext context, McpSessionStore sessions)
    {
        var sessionId = context.Request.Headers[McpSessionStore.SessionHeader].ToString();
        var removed = await sessions.RemoveAsync(sessionId);
        context.Response.StatusCode = removed ? StatusCodes.Status204NoContent : StatusCodes.Status404NotFound;
    }

    /// <summary>MCP 不使用 GET（服务端主动推送流未启用）</summary>
    private static IResult HandleGetAsync()
        => Results.Json(new
        {
            jsonrpc = "2.0",
            error = new { code = -32600, message = "Use POST /mcp (Streamable HTTP)" }
        }, statusCode: StatusCodes.Status405MethodNotAllowed);

    /// <summary>在会话上处理一次请求（同一会话串行写入）</summary>
    private static async Task WriteSessionResponseAsync(McpSessionStore.SessionEntry entry, JsonRpcMessage message,
        HttpContext context, CancellationToken ct)
    {
        await entry.Gate.WaitAsync(ct);
        try
        {
            entry.LastAccessTicks = Environment.TickCount64;
            await WriteResponseAsync(entry.Transport, message, context, ct);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    /// <summary>一次性无状态处理（transport/server 用后即弃）</summary>
    private static async Task WriteTransientResponseAsync(McpServerOptions options, JsonRpcMessage message,
        HttpContext context, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var transport = new StreamableHttpServerTransport(loggerFactory) { Stateless = true };
        var server = McpServer.Create(transport, options, loggerFactory, context.RequestServices);
        _ = server.RunAsync(ct);

        try
        {
            await WriteResponseAsync(transport, message, context, ct);
        }
        finally
        {
            await transport.DisposeAsync();
        }
    }

    /// <summary>写响应：SDK 输出 SSE 文本；通知类请求（无回写）返回 202</summary>
    private static async Task WriteResponseAsync(StreamableHttpServerTransport transport, JsonRpcMessage message,
        HttpContext context, CancellationToken ct)
    {
        await using var buffer = new MemoryStream();
        var hasResponse = await transport.HandlePostRequestAsync(message, buffer, ct);

        if (!hasResponse || buffer.Length == 0)
        {
            context.Response.StatusCode = StatusCodes.Status202Accepted;
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers["X-Accel-Buffering"] = "no";

        buffer.Position = 0;
        await buffer.CopyToAsync(context.Response.Body, ct);
    }
}
