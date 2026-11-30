using System.Net;
using System.Text;
using System.Text.Json;

using MudAdmin.Api.Ai;

namespace MudAdmin.ContractTests;

/// <summary>
/// MCP 端点契约（POST /mcp，Streamable HTTP + JSON-RPC）：
/// 锁定真实 JWT 鉴权、用户绑定的有状态会话，以及仅内置只读工具暴露的协议边界。
/// </summary>
public sealed class McpEndpointTests(McpApiHostFactory factory) : IClassFixture<McpApiHostFactory>
{
    private const string InitializeJson =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"contract-test","version":"1.0.0"}}}""";

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private async Task<JsonElement> PostAsync(string body, long userId = 101)
    {
        var (payload, _) = await PostWithSessionAsync(body, sessionId: null, userId);
        return payload;
    }

    private async Task<(JsonElement Payload, string? SessionId)> PostWithSessionAsync(string body,
        string? sessionId, long userId = 101)
    {
        using var client = McpApiHostFactory.CreateClient(factory, userId);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = Json(body) };
        if (sessionId is not null)
        {
            request.Headers.TryAddWithoutValidation(SessionHeader, sessionId);
        }

        using var response = await client.SendAsync(request);
        var errorText = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"MCP 请求失败：status={(int)response.StatusCode} body={errorText}");
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        var responseSession = response.Headers.TryGetValues(SessionHeader, out var values)
            ? values.FirstOrDefault()
            : null;

        var text = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.Content.Headers.ContentType?.MediaType == "text/event-stream",
            $"MCP 响应类型异常：status={(int)response.StatusCode} type={response.Content.Headers.ContentType} body={text}");
        var data = Assert.IsType<string>(text.Split('\n')
            .FirstOrDefault(line => line.StartsWith("data: ", StringComparison.Ordinal)));
        return (JsonElement.Parse(data["data: ".Length..]).Clone(), responseSession);
    }

    private const string SessionHeader = "Mcp-Session-Id";

    private static JsonElement ParseToolJson(string text)
    {
        var payload = JsonSerializer.Deserialize<JsonElement>(text);
        return payload.ValueKind == JsonValueKind.String
            ? JsonSerializer.Deserialize<JsonElement>(payload.GetString()!)
            : payload;
    }

    [Fact]
    public async Task 匿名请求必须被认证管道拒绝()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/mcp", Json(InitializeJson));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(401, body.RootElement.GetProperty("code").GetInt32());
        Assert.False(response.Headers.Contains(SessionHeader));
    }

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
    public async Task 工具清单只能包含内置只读工具()
    {
        var payload = await PostAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");

        var names = payload.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["get_current_user", "get_server_time"], names);
    }

    [Fact]
    public async Task 调用服务端时间工具应返回内容()
    {
        var payload = await PostAsync(
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_server_time","arguments":{}}}""");

        var result = payload.GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out var isError) && isError.GetBoolean());
        var text = result.GetProperty("content")[0].GetProperty("text").GetString();
        Assert.NotNull(text);
        Assert.Contains("iso", text);
    }

    [Fact]
    public async Task 当前用户工具应返回令牌所属用户()
    {
        var payload = await PostAsync(
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_current_user","arguments":{}}}""",
            userId: 202);

        var text = payload.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        var user = ParseToolJson(text!);
        Assert.Equal(202, user.GetProperty("userId").GetInt64());
    }

    [Fact]
    public async Task 初始化应分配会话id且可由所属用户跨请求复用()
    {
        var (_, sessionId) = await PostWithSessionAsync(InitializeJson, sessionId: null, userId: 303);
        Assert.False(string.IsNullOrWhiteSpace(sessionId));

        var (listPayload, echoed) = await PostWithSessionAsync(
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""", sessionId, userId: 303);
        Assert.Null(echoed);

        var names = listPayload.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString())
            .ToList();
        Assert.Contains("get_server_time", names);

        var (callPayload, _) = await PostWithSessionAsync(
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_current_user","arguments":{}}}""",
            sessionId, userId: 303);
        var text = callPayload.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        var user = ParseToolJson(text!);
        Assert.Equal(303, user.GetProperty("userId").GetInt64());
    }

    [Fact]
    public async Task 未知或跨用户会话必须返回404且不得被跨用户删除()
    {
        var (_, sessionId) = await PostWithSessionAsync(InitializeJson, sessionId: null, userId: 404);
        Assert.NotNull(sessionId);

        using var otherClient = McpApiHostFactory.CreateClient(factory, userId: 405);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = Json("""{"jsonrpc":"2.0","id":9,"method":"tools/list","params":{}}""")
        };
        request.Headers.TryAddWithoutValidation(SessionHeader, sessionId);
        using var response = await otherClient.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var delete = new HttpRequestMessage(HttpMethod.Delete, "/mcp");
        delete.Headers.TryAddWithoutValidation(SessionHeader, sessionId);
        using var deleteResponse = await otherClient.SendAsync(delete);
        Assert.Equal(HttpStatusCode.NotFound, deleteResponse.StatusCode);

        var (_, stillValid) = await PostWithSessionAsync(
            """{"jsonrpc":"2.0","id":10,"method":"tools/list","params":{}}""", sessionId, userId: 404);
        Assert.Null(stillValid);
    }

    [Fact]
    public async Task 删除会话后不可复用()
    {
        var (_, sessionId) = await PostWithSessionAsync(InitializeJson, sessionId: null);
        Assert.NotNull(sessionId);

        using var client = McpApiHostFactory.CreateClient(factory, userId: 101);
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
    public async Task 同一用户会话数达到上限后应返回429()
    {
        using var client = McpApiHostFactory.CreateClient(factory, userId: 506);
        for (var i = 0; i < McpSessionStore.MaxSessionsPerUser; i++)
        {
            using var response = await client.PostAsync("/mcp", Json(InitializeJson));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var limited = await client.PostAsync("/mcp", Json(InitializeJson));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.False(limited.Headers.Contains(SessionHeader));
    }

    [Fact]
    public async Task 无效初始化不得创建会话或占用配额()
    {
        using var client = McpApiHostFactory.CreateClient(factory, userId: 508);
        const string invalidInitialize =
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{}}}""";
        using var invalid = await client.PostAsync("/mcp", Json(invalidInitialize));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.False(invalid.Headers.Contains(SessionHeader));

        for (var i = 0; i < McpSessionStore.MaxSessionsPerUser; i++)
        {
            using var response = await client.PostAsync("/mcp", Json(InitializeJson));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var limited = await client.PostAsync("/mcp", Json(InitializeJson));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task 并发删除同一会话只能成功一次()
    {
        var (_, sessionId) = await PostWithSessionAsync(InitializeJson, sessionId: null, userId: 507);
        Assert.NotNull(sessionId);
        using var first = McpApiHostFactory.CreateClient(factory, userId: 507);
        using var second = McpApiHostFactory.CreateClient(factory, userId: 507);
        using var firstDelete = new HttpRequestMessage(HttpMethod.Delete, "/mcp");
        using var secondDelete = new HttpRequestMessage(HttpMethod.Delete, "/mcp");
        firstDelete.Headers.TryAddWithoutValidation(SessionHeader, sessionId);
        secondDelete.Headers.TryAddWithoutValidation(SessionHeader, sessionId);

        var responses = await Task.WhenAll(first.SendAsync(firstDelete), second.SendAsync(secondDelete));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], responses
            .Select(response => response.StatusCode).OrderBy(status => status));
    }

    [Fact]
    public async Task 通知类请求应返回202()
    {
        using var client = McpApiHostFactory.CreateClient(factory, userId: 101);
        using var response = await client.PostAsync("/mcp",
            Json("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task 非JSON请求应返回415()
    {
        using var client = McpApiHostFactory.CreateClient(factory, userId: 101);
        using var response = await client.PostAsync("/mcp", new StringContent("hello", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }
}
