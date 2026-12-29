using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Client;

using MudAdmin.AI;
using MudAdmin.AI.Runtime;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Domain.AI;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Tools;
using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.AI.Tools;

/// <summary>
/// MCP 传输选择（docs/需求说明-05-AI.md）：
/// HTTP 三类映射到 SDK 的 HttpClientTransport，stdio 要求开关 + 命令白名单。
/// </summary>
public sealed class McpClientTransportTests
{
    private static McpClientToolSource CreateSource(AiMcpStdioOptions? stdio = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions
        {
            Mcp = new AiMcpOptions { Stdio = stdio ?? new AiMcpStdioOptions() }
        });
        return new McpClientToolSource(Substitute.For<IScopedPortResolver>(),
            Substitute.For<IOutboundHttpClient>(), NullLoggerFactory.Instance, monitor);
    }

    private static AiMcpServerConnection Connection(string transportType, string? command = null) => new(
        1, "test", "https://example.com/mcp", new Dictionary<string, string>(), 1,
        transportType, command);

    [Theory]
    [InlineData(SysAiMcpServer.TransportAuto)]
    [InlineData(SysAiMcpServer.TransportStreamableHttp)]
    [InlineData(SysAiMcpServer.TransportSse)]
    public void HTTP传输应映射为SDK客户端传输(string transportType)
    {
        var transport = CreateSource().CreateTransport(Connection(transportType), new HttpClient());

        Assert.IsType<HttpClientTransport>(transport);
    }

    [Fact]
    public void stdio未启用应拒绝()
    {
        var source = CreateSource(new AiMcpStdioOptions { Enabled = false });

        Assert.Throws<InvalidOperationException>(
            () => source.CreateTransport(Connection(SysAiMcpServer.TransportStdio, "npx"), new HttpClient()));
    }

    [Fact]
    public void stdio命令不在白名单应拒绝()
    {
        var source = CreateSource(new AiMcpStdioOptions
        {
            Enabled = true,
            AllowedCommands = ["npx"]
        });

        Assert.Throws<InvalidOperationException>(
            () => source.CreateTransport(Connection(SysAiMcpServer.TransportStdio, "bash"), new HttpClient()));
    }

    [Fact]
    public void 白名单stdio命令应创建子进程传输()
    {
        var source = CreateSource(new AiMcpStdioOptions
        {
            Enabled = true,
            AllowedCommands = ["npx"]
        });

        var transport = source.CreateTransport(
            Connection(SysAiMcpServer.TransportStdio, "npx"), new HttpClient());

        Assert.IsType<StdioClientTransport>(transport);
    }
}
