using System.Text.Json;

using Microsoft.Extensions.Options;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace RuoYi.Api.Ai;

/// <summary>
/// MCP Streamable HTTP 端点（POST /mcp，docs §5.8）：
/// 报文解析/协议分发/工具调用全部交给 ModelContextProtocol SDK（<see cref="McpServer"/> +
/// <see cref="StreamableHttpServerTransport"/>），本类只做 ASP.NET Core 适配（读请求流、回写 SSE、鉴权）。
/// 采用无状态模式（<see cref="StreamableHttpServerTransport.Stateless"/>）：每个请求独立建传输，
/// 不做 session 续接——工具为只读查询，满足当前 AI 助手与调试用途。
/// </summary>
public static class McpEndpoint
{
    /// <summary>端点路径</summary>
    public const string Path = "/mcp";

    /// <summary>单次请求处理超时（秒）</summary>
    private const int RequestTimeoutSeconds = 60;

    /// <summary>映射 POST /mcp（鉴权由调用方按配置追加）</summary>
    public static IEndpointConventionBuilder MapRuoYiMcp(this IEndpointRouteBuilder endpoints)
        => endpoints.MapPost(Path, HandleAsync);

    private static async Task HandleAsync(HttpContext context, IOptions<McpServerOptions> options,
        ILoggerFactory loggerFactory)
    {
        if (!context.Request.HasJsonContentType())
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));

        JsonRpcMessage? message;
        try
        {
            using var document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: timeout.Token);
            message = JsonSerializer.Deserialize<JsonRpcMessage>(document.RootElement.GetRawText(),
                McpJsonUtilities.DefaultOptions);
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

        var transport = new StreamableHttpServerTransport(loggerFactory) { Stateless = true };
        var server = McpServer.Create(transport, options.Value, loggerFactory, context.RequestServices);
        _ = server.RunAsync(timeout.Token);

        await using var buffer = new MemoryStream();
        var hasResponse = await transport.HandlePostRequestAsync(message, buffer, timeout.Token);

        // 通知类请求（无 id）SDK 不回写内容，按 MCP 规范返回 202
        if (!hasResponse || buffer.Length == 0)
        {
            context.Response.StatusCode = StatusCodes.Status202Accepted;
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";

        buffer.Position = 0;
        await buffer.CopyToAsync(context.Response.Body, timeout.Token);
    }
}
