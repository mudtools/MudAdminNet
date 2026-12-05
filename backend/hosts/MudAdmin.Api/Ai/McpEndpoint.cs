using System.Globalization;
using System.Security.Claims;
using System.Text.Json;

using Microsoft.AspNetCore.Authorization;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using MudAdmin.Api.Contracts.Models;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Api.Ai;

/// <summary>
/// MCP Streamable HTTP 端点（docs/需求说明-01-系统基础设施.md）：
/// 协议解析/方法分发/工具调用全部交给 ModelContextProtocol SDK（<see cref="McpServer"/> +
/// <see cref="StreamableHttpServerTransport"/>），本类只做 ASP.NET Core 适配（会话、请求流、SSE 回写、鉴权）。
/// 会话语义：
/// <list type="bullet">
/// <item>initialize（无会话头）→ 新建会话并回写 <c>Mcp-Session-Id</c> 响应头；</item>
/// <item>携带会话头 → 仅会话所属登录用户可复用同一 transport/server（空闲 30 分钟回收）；未知或跨用户会话返回 404；</item>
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
        if (!TryGetUserId(context.User, out var userId)
            || context.Items[TokenConstants.LoginUserKey] is not LoginUser loginUser)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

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
            var existing = sessions.Get(sessionId, userId);
            if (existing is null)
            {
                // 会话已过期/不存在：按规范让客户端重新 initialize
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (!await WriteSessionResponseAsync(existing, message, context, timeout.Token))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
            return;
        }

        if (string.Equals(method, "initialize", StringComparison.Ordinal))
        {
            if (!IsValidInitialize(raw))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            McpSessionStore.SessionEntry created;
            try
            {
                created = await sessions.Create(loginUser, timeout.Token);
            }
            catch (McpSessionLimitException)
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return;
            }
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[McpSessionStore.SessionHeader] = created.Id;
                return Task.CompletedTask;
            });
            try
            {
                if (!await WriteSessionResponseAsync(created, message, context, timeout.Token))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    await sessions.RemoveAsync(created.Id, userId);
                }
            }
            catch
            {
                await sessions.RemoveAsync(created.Id, userId);
                throw;
            }
            return;
        }

        // 兼容模式：无会话头的非 initialize 请求一次性处理，不建立会话
        var options = toolset.Create(context.RequestServices, loginUser);
        await WriteTransientResponseAsync(options, message, context, loggerFactory, timeout.Token);
    }

    private static bool IsValidInitialize(string raw)
    {
        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        return root.TryGetProperty("params", out var parameters)
               && parameters.ValueKind == JsonValueKind.Object
               && parameters.TryGetProperty("protocolVersion", out var protocolVersion)
               && protocolVersion.ValueKind == JsonValueKind.String
               && !string.IsNullOrWhiteSpace(protocolVersion.GetString())
               && parameters.TryGetProperty("capabilities", out var capabilities)
               && capabilities.ValueKind == JsonValueKind.Object
               && parameters.TryGetProperty("clientInfo", out var clientInfo)
               && clientInfo.ValueKind == JsonValueKind.Object
               && clientInfo.TryGetProperty("name", out var name)
               && name.ValueKind == JsonValueKind.String
               && !string.IsNullOrWhiteSpace(name.GetString())
               && clientInfo.TryGetProperty("version", out var version)
               && version.ValueKind == JsonValueKind.String
               && !string.IsNullOrWhiteSpace(version.GetString());
    }

    private static async Task HandleDeleteAsync(HttpContext context, McpSessionStore sessions)
    {
        if (!TryGetUserId(context.User, out var userId))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        var sessionId = context.Request.Headers[McpSessionStore.SessionHeader].ToString();
        var removed = await sessions.RemoveAsync(sessionId, userId);
        context.Response.StatusCode = removed ? StatusCodes.Status204NoContent : StatusCodes.Status404NotFound;
    }

    private static bool TryGetUserId(ClaimsPrincipal user, out long userId)
    {
        userId = 0;
        var value = user.FindFirst(TokenConstants.UserIdClaim)?.Value;
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out userId) && userId > 0;
    }

    /// <summary>MCP 不使用 GET（服务端主动推送流未启用）</summary>
    private static IResult HandleGetAsync()
        => Results.Json(new
        {
            jsonrpc = "2.0",
            error = new { code = -32600, message = "Use POST /mcp (Streamable HTTP)" }
        }, statusCode: StatusCodes.Status405MethodNotAllowed);

    /// <summary>在会话上处理一次请求（同一会话串行写入）</summary>
    private static async Task<bool> WriteSessionResponseAsync(McpSessionStore.SessionEntry entry,
        JsonRpcMessage message, HttpContext context, CancellationToken ct)
    {
        await entry.Gate.WaitAsync(ct);
        try
        {
            if (entry.IsDisposed)
            {
                return false;
            }
            entry.LastAccessTicks = Environment.TickCount64;
            await WriteResponseAsync(entry.Transport, message, context, ct);
            return true;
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
        var runTask = server.RunAsync(ct);

        try
        {
            await WriteResponseAsync(transport, message, context, ct);
        }
        finally
        {
            try
            {
                await transport.DisposeAsync();
            }
            finally
            {
                try
                {
                    await runTask;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                }
            }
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
