using System.Net;
using System.Text;
using System.Text.Json;

namespace MudAdmin.ContractTests;

/// <summary>
/// MCP 端点契约（POST /mcp，Streamable HTTP + JSON-RPC）：
/// 用 ModelContextProtocol SDK 处理协议，断言 initialize/tools/list/tools/call 的报文结构
/// 与通知类请求的 202 语义（对应 docs §5.8）。
/// </summary>
public sealed class McpEndpointTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    private const string InitializeJson =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"contract-test","version":"1.0.0"}}}""";

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    /// <summary>POST 并解析 SSE 的 data 行（SDK 以 text/event-stream 返回单条消息）</summary>
    private async Task<JsonElement> PostAsync(string body)
    {
        var (payload, _) = await PostWithSessionAsync(body, sessionId: null);
        return payload;
    }

    /// <summary>带会话头 POST，返回 (载荷, 响应头里的 Mcp-Session-Id)</summary>
    private async Task<(JsonElement Payload, string? SessionId)> PostWithSessionAsync(string body, string? sessionId)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = Json(body) };
        if (sessionId is not null)
        {
            request.Headers.TryAddWithoutValidation(SessionHeader, sessionId);
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        var responseSession = response.Headers.TryGetValues(SessionHeader, out var values)
            ? values.FirstOrDefault()
            : null;

        var text = await response.Content.ReadAsStringAsync();
        var data = text.Split('\n')
            .FirstOrDefault(line => line.StartsWith("data: ", StringComparison.Ordinal));
        Assert.NotNull(data);
        return (JsonDocument.Parse(data!["data: ".Length..]).RootElement.Clone(), responseSession);
    }

    private const string SessionHeader = "Mcp-Session-Id";

    [Fact]
    public async Task 初始化应返回协议版本与服务信息()
    {
        var payload = await PostAsync(InitializeJson);

        Assert.Equal("2.0", payload.GetProperty("jsonrpc").GetString());
        var result = payload.GetProperty("result");
        Assert.Equal("2024-11-05", result.GetProperty("protocolVersion").GetString());
        Assert.Equal("mudadmin-net", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.True(result.GetProperty("capabilities").TryGetProperty("tools", out _));
    }

    [Fact]
    public async Task 工具清单应包含内置工具()
    {
        var payload = await PostAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");

        var names = payload.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString())
            .ToList();

        Assert.Contains("get_current_user", names);
        Assert.Contains("get_server_time", names);
    }

    [Fact]
    public async Task 调用服务端时间工具应返回内容()
    {
        var payload = await PostAsync(
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_server_time","arguments":{}}}""");

        var result = payload.GetProperty("result");
        // SDK 仅在失败时输出 isError=true，成功时该字段可省略
        Assert.False(result.TryGetProperty("isError", out var isError) && isError.GetBoolean());
        var text = result.GetProperty("content")[0].GetProperty("text").GetString();
        Assert.NotNull(text);
        Assert.Contains("iso", text);
    }

    [Fact]
    public async Task 未登录调用当前用户工具应返回提示()
    {
        var payload = await PostAsync(
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_current_user","arguments":{}}}""");

        var text = payload.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        Assert.Contains("未绑定登录用户", text);
    }

    [Fact]
    public async Task 初始化应分配会话id且可跨请求复用()
    {
        var (_, sessionId) = await PostWithSessionAsync(InitializeJson, sessionId: null);
        Assert.False(string.IsNullOrWhiteSpace(sessionId));

        // 带会话头调用 tools/list：复用同一会话，工具仍可解析（Scoped 服务按当前请求注入）
        var (listPayload, echoed) = await PostWithSessionAsync(
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""", sessionId);
        Assert.Null(echoed);

        var names = listPayload.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString())
            .ToList();
        Assert.Contains("get_server_time", names);

        var (callPayload, _) = await PostWithSessionAsync(
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_current_user","arguments":{}}}""",
            sessionId);
        Assert.Contains("未绑定登录用户",
            callPayload.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task 未知会话应返回404()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = Json("""{"jsonrpc":"2.0","id":9,"method":"tools/list","params":{}}""")
        };
        request.Headers.TryAddWithoutValidation(SessionHeader, "not-exists");

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task 删除会话后不可复用()
    {
        var (_, sessionId) = await PostWithSessionAsync(InitializeJson, sessionId: null);
        Assert.NotNull(sessionId);

        using var client = factory.CreateClient();
        using var delete = new HttpRequestMessage(HttpMethod.Delete, "/mcp");
        delete.Headers.TryAddWithoutValidation(SessionHeader, sessionId);
        using var deleteResponse = await client.SendAsync(delete);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = Json("""{"jsonrpc":"2.0","id":10,"method":"tools/list","params":{}}""")
        };
        request.Headers.TryAddWithoutValidation(SessionHeader, sessionId);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task 通知类请求应返回202()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/mcp",
            Json("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task 非JSON请求应返回415()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/mcp", new StringContent("hello", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }
}
