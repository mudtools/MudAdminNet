using System.Globalization;
using System.Net;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Runtime;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools;
using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.ContractTests;

/// <summary>
/// 外部 MCP 工具来源：通过数据库目录端口注入测试服务，覆盖真实协议回环、
/// 空目录、停用清理、逐服务故障降级与配置版本隔离。
/// </summary>
public sealed class McpClientToolSourceTests(McpApiHostFactory factory) : IClassFixture<McpApiHostFactory>
{
    private sealed class StubFactory(HttpClient client) : IOutboundHttpClient
    {
        public HttpClient Client { get; set; } = client;

        public HttpClient CreateClient(string clientKey) => Client;
    }

    private sealed class StubDirectory : IAiMcpServerDirectory
    {
        public IReadOnlyList<AiMcpServerConnection> Servers { get; set; } = [];

        public Task<IReadOnlyList<AiMcpServerConnection>> ListEnabledAsync(CancellationToken ct = default)
            => Task.FromResult(Servers);
    }

    private sealed class StubOptions : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue { get; set; } = new();

        public AiOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<AiOptions, string?> listener) => null;
    }

    private sealed class BlockingDirectory : IAiMcpServerDirectory
    {
        public IReadOnlyList<AiMcpServerConnection> Servers { get; set; } = [];
        public TaskCompletionSource FirstEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public async Task<IReadOnlyList<AiMcpServerConnection>> ListEnabledAsync(CancellationToken ct = default)
        {
            var call = Interlocked.Increment(ref _calls);
            var snapshot = Servers;
            if (call == 1)
            {
                FirstEntered.TrySetResult();
                await ReleaseFirst.Task.WaitAsync(ct);
            }
            else if (call == 2)
            {
                SecondEntered.TrySetResult();
            }
            return snapshot;
        }
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    private sealed class SourceScope : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        public McpClientToolSource Source { get; }
        public StubFactory Factory { get; }

        public SourceScope(HttpClient client, IAiMcpServerDirectory directory)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IAiMcpServerDirectory>(directory);
            _provider = services.BuildServiceProvider();
            Factory = new StubFactory(client);
            Source = new McpClientToolSource(
                new ServiceScopePortResolver(_provider.GetRequiredService<IServiceScopeFactory>()),
                Factory, NullLoggerFactory.Instance, new StubOptions());
        }

        public async ValueTask DisposeAsync()
        {
            await Source.DisposeAsync();
            _provider.Dispose();
        }
    }

    private static AiMcpServerConnection Connection(long id, string name, string endpoint, int version = 1)
        => new(id, name, endpoint, new Dictionary<string, string>(), version);

    [Fact]
    public async Task 应连接MCP服务并列出并调用工具()
    {
        using var client = McpApiHostFactory.CreateClient(factory, userId: 101);
        var directory = new StubDirectory
        {
            Servers = [Connection(1001, "loopback", new Uri(client.BaseAddress!, "/mcp").ToString())]
        };
        await using var scope = new SourceScope(client, directory);

        var tools = await scope.Source.GetToolsAsync();

        var timeTool = tools.Single(tool => tool.Name == "get_server_time");
        var result = await timeTool.InvokeAsync(new AIFunctionArguments());
        Assert.Contains("iso", result?.ToString());
    }

    [Fact]
    public async Task 未配置或已全部停用时应返回空且不再暴露旧工具()
    {
        var handler = new CountingHandler();
        using var client = new HttpClient(handler);
        var directory = new StubDirectory();
        await using var scope = new SourceScope(client, directory);
        Assert.Empty(await scope.Source.GetToolsAsync());
        Assert.Equal(0, handler.Calls);

        directory.Servers = [Connection(1001, "removed", "http://127.0.0.1:1/mcp")];
        Assert.Empty(await scope.Source.GetToolsAsync());
        var failedCalls = handler.Calls;
        Assert.True(failedCalls > 0);

        directory.Servers = [];
        Assert.Empty(await scope.Source.GetToolsAsync());
        Assert.Equal(failedCalls, handler.Calls);
    }

    [Fact]
    public async Task 停用后同配置版本重新启用必须重新发现工具()
    {
        using var loopback = new McpApiHostFactory();
        using var client = McpApiHostFactory.CreateClient(loopback, userId: 101);
        var first = Connection(1001, "toggle", new Uri(client.BaseAddress!, "/mcp").ToString());
        var directory = new StubDirectory { Servers = [first] };
        await using var scope = new SourceScope(client, directory);

        Assert.Single(await scope.Source.GetToolsByServerAsync());
        directory.Servers = [];
        Assert.Empty(await scope.Source.GetToolsByServerAsync());

        using var failedClient = new HttpClient(new CountingHandler());
        scope.Factory.Client = failedClient;
        directory.Servers = [first with { Endpoint = "http://127.0.0.1:1/mcp" }];
        Assert.Empty(await scope.Source.GetToolsByServerAsync());
    }

    [Fact]
    public async Task 远端不可用时应降级为空工具集()
    {
        using var client = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:1/"), Timeout = TimeSpan.FromSeconds(3) };
        var directory = new StubDirectory
        {
            Servers = [Connection(1001, "down", "http://127.0.0.1:1/mcp")]
        };
        await using var scope = new SourceScope(client, directory);

        Assert.Empty(await scope.Source.GetToolsByServerAsync());
    }

    [Fact]
    public async Task 探针应返回真实协议信息且隐藏失败请求细节()
    {
        using var client = McpApiHostFactory.CreateClient(factory, userId: 101);
        var probe = new McpServerProbe(new StubFactory(client), NullLoggerFactory.Instance,
            NullLogger<McpServerProbe>.Instance);

        var connected = await probe.ProbeAsync(new SysAiMcpServerProbeBo
        {
            Endpoint = new Uri(client.BaseAddress!, "/mcp").ToString(),
            Headers = new Dictionary<string, string> { ["X-Token"] = "probe-secret" },
        });

        Assert.True(connected.Connected);
        Assert.Equal("mudadmin-net", connected.ServerName);
        Assert.Equal(2, connected.ToolCount);

        var handler = new CountingHandler();
        using var failedClient = new HttpClient(handler);
        var failedProbe = new McpServerProbe(new StubFactory(failedClient), NullLoggerFactory.Instance,
            NullLogger<McpServerProbe>.Instance);
        var failed = await failedProbe.ProbeAsync(new SysAiMcpServerProbeBo
        {
            Endpoint = "http://127.0.0.1:1/mcp?token=probe-secret",
            Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer probe-secret" },
        });

        Assert.False(failed.Connected);
        Assert.NotNull(failed.ErrorMessage);
        Assert.DoesNotContain("probe-secret", failed.ErrorMessage);
        Assert.DoesNotContain("127.0.0.1", failed.ErrorMessage);
    }

    [Fact]
    public async Task 目录快照与缓存清理必须在同一门内按顺序线性执行()
    {
        using var loopback = new McpApiHostFactory();
        using var client = McpApiHostFactory.CreateClient(loopback, userId: 101);
        var endpoint = new Uri(client.BaseAddress!, "/mcp").ToString();
        var directory = new BlockingDirectory { Servers = [Connection(1001, "first", endpoint)] };
        await using var scope = new SourceScope(client, directory);

        var firstTask = scope.Source.GetToolsByServerAsync();
        await directory.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        directory.Servers = [Connection(1002, "second", endpoint)];
        var secondTask = scope.Source.GetToolsByServerAsync();
        var secondEnteredEarly = false;
        try
        {
            await directory.SecondEntered.Task.WaitAsync(TimeSpan.FromMilliseconds(100));
            secondEnteredEarly = true;
        }
        catch (TimeoutException)
        {
        }
        directory.ReleaseFirst.TrySetResult();

        var first = await firstTask;
        var second = await secondTask;
        Assert.False(secondEnteredEarly);
        Assert.Equal("1001", Assert.Single(first).ServerId);
        Assert.Equal("1002", Assert.Single(second).ServerId);
    }

    [Fact]
    public async Task 单服务故障只回退同版本缓存且配置版本按服务隔离()
    {
        using var loopback = new McpApiHostFactory();
        using var client = McpApiHostFactory.CreateClient(loopback, userId: 101);
        var endpoint = new Uri(client.BaseAddress!, "/mcp").ToString();
        var first = Connection(1001, "first", endpoint);
        var second = Connection(1002, "second", endpoint);
        var directory = new StubDirectory { Servers = [first, second] };
        await using var scope = new SourceScope(client, directory);

        var initial = await scope.Source.GetToolsByServerAsync();
        Assert.Equal(2, initial.Count);

        loopback.Dispose();
        var degraded = await scope.Source.GetToolsByServerAsync();
        Assert.Equal([1001, 1002], degraded.Select(group =>
            long.Parse(group.ServerId, CultureInfo.InvariantCulture)).Order());
        Assert.All(degraded, group => Assert.Contains(group.Tools, tool => tool.Name == "get_server_time"));

        directory.Servers = [first with { Version = 2 }, second];
        var changedVersion = await scope.Source.GetToolsByServerAsync();
        var group = Assert.Single(changedVersion);
        Assert.Equal("1002", group.ServerId);
    }

    /// <summary>：EnabledTools 勾选过滤，且改动勾选无需升级版本号即可生效。</summary>
    [Fact]
    public async Task 按勾选清单过滤工具且清单变化立即生效()
    {
        using var loopback = new McpApiHostFactory();
        using var client = McpApiHostFactory.CreateClient(loopback, userId: 101);
        var endpoint = new Uri(client.BaseAddress!, "/mcp").ToString();
        var directory = new StubDirectory
        {
            Servers = [Connection(1001, "filtered", endpoint) with { EnabledTools = ["get_server_time"] }]
        };
        await using var scope = new SourceScope(client, directory);

        var filtered = Assert.Single(await scope.Source.GetToolsByServerAsync());
        Assert.Equal("1001", filtered.ServerId);
        Assert.Single(filtered.Tools);
        Assert.Equal("get_server_time", filtered.Tools[0].Name);

        // 仅改勾选（版本号不变）也应重新发现，缓存键必须包含工具清单
        directory.Servers = [Connection(1001, "filtered", endpoint) with { EnabledTools = ["get_current_user"] }];
        var switched = Assert.Single(await scope.Source.GetToolsByServerAsync());
        Assert.Equal(["get_current_user"], switched.Tools.Select(tool => tool.Name).ToArray());

        // 清空勾选恢复全量暴露
        directory.Servers = [Connection(1001, "filtered", endpoint)];
        var all = Assert.Single(await scope.Source.GetToolsByServerAsync());
        Assert.Equal(2, all.Tools.Count);
    }
}
