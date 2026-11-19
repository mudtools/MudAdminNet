using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using RuoYi.Infrastructure.Ai;
using RuoYi.SharedKernel.Options;

namespace RuoYi.ContractTests;

/// <summary>
/// 外部 MCP 工具来源（MCP 客户端，docs §5.8）：
/// 用测试宿主自己的客户端回环连接到本服务的 /mcp，验证「连接 → 列举工具 → 调用工具」全链路，
/// 以及远端不可用时不影响本地对话（返回空工具集）。
/// </summary>
public sealed class McpClientToolSourceTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private static McpClientToolSource Source(HttpClient client, params AiMcpServerOptions[] servers)
        => new(new FakeOptionsMonitor<AiOptions>(new AiOptions { McpServers = [.. servers] }),
            new StubFactory(client), NullLoggerFactory.Instance);

    [Fact]
    public async Task 应连接MCP服务并列出并调用工具()
    {
        var client = factory.CreateClient();
        var source = Source(client, new AiMcpServerOptions
        {
            Name = "loopback",
            Endpoint = new Uri(client.BaseAddress!, "/mcp").ToString(),
        });

        var tools = await source.GetToolsAsync();

        var timeTool = tools.Single(tool => tool.Name == "get_server_time");
        var result = await timeTool.InvokeAsync(new AIFunctionArguments());
        Assert.Contains("iso", result?.ToString());

        await source.DisposeAsync();
    }

    [Fact]
    public async Task 未配置服务时应返回空且不发请求()
    {
        var source = Source(factory.CreateClient());
        Assert.Empty(await source.GetToolsAsync());
        await source.DisposeAsync();
    }

    [Fact]
    public async Task 远端不可用时应降级为空工具集()
    {
        using var client = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:1/"), Timeout = TimeSpan.FromSeconds(3) };
        var source = Source(client, new AiMcpServerOptions { Name = "down", Endpoint = "http://127.0.0.1:1/mcp" });

        Assert.Empty(await source.GetToolsAsync());
        await source.DisposeAsync();
    }
}
