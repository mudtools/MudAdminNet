using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.AI.Tools;

public sealed class SysAiMcpServerTests
{
    [Theory]
    [InlineData("mcp-docs")]
    [InlineData("docs_01")]
    [InlineData("0")]
    public void 合法名称应通过校验(string name)
    {
        Assert.True(SysAiMcpServer.IsValidName(name));
        Assert.Equal(name, SysAiMcpServer.NormalizeName($"  {name}  "));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-docs")]
    [InlineData("_docs")]
    [InlineData("Docs")]
    [InlineData("docs server")]
    [InlineData("docs.server")]
    public void 非法名称应被拒绝(string? name)
    {
        Assert.False(SysAiMcpServer.IsValidName(name));
        Assert.Throws<DomainException>(() => SysAiMcpServer.NormalizeName(name));
    }

    [Fact]
    public void 端点状态与长度限制应符合约束()
    {
        Assert.Equal("https://example.com/mcp", SysAiMcpServer.NormalizeEndpoint("  https://example.com/mcp  "));
        Assert.Throws<DomainException>(() => SysAiMcpServer.NormalizeEndpoint("/mcp"));
        Assert.Throws<DomainException>(() => SysAiMcpServer.NormalizeEndpoint("ftp://example.com/mcp"));
        Assert.Throws<DomainException>(() => SysAiMcpServer.NormalizeEndpoint($"https://example.com/{new string('a', 500)}"));
        Assert.Throws<DomainException>(() => SysAiMcpServer.Create(new string('a', 51), "https://example.com/mcp",
            null, null, null));

        var server = SysAiMcpServer.Create("mcp-docs", "http://example.com/mcp", null, null, null);
        Assert.Equal(SystemConstants.Normal, server.Status);
        server.ChangeStatus(SystemConstants.Disable);
        Assert.Equal(SystemConstants.Disable, server.Status);
        Assert.Throws<DomainException>(() => server.ChangeStatus("2"));
    }

    [Fact]
    public void 请求头应确定性序列化且详情只暴露名称()
    {
        const string secret = "Bearer top-secret-value";
        var server = SysAiMcpServer.Create("mcp-docs", "https://example.com/mcp",
            new Dictionary<string, string> { ["X-Token"] = secret, ["Authorization"] = "Bearer token" },
            null, null);

        Assert.Equal("""{"Authorization":"Bearer token","X-Token":"Bearer top-secret-value"}""",
            server.HeadersJson);
        Assert.Equal(["Authorization", "X-Token"], SysAiMcpServer.ParseHeaderNames(server.HeadersJson));

        var vo = new SysAiMcpServerVo { HeaderNames = SysAiMcpServer.ParseHeaderNames(server.HeadersJson) };
        var response = JsonSerializer.Serialize(vo);
        Assert.DoesNotContain(secret, response);
        Assert.DoesNotContain("Bearer token", response);
        Assert.DoesNotContain("HeadersJson", response);
    }

    [Fact]
    public void 修改请求头时应区分保持替换与清空()
    {
        var original = new Dictionary<string, string> { ["Authorization"] = "Bearer original" };
        var server = SysAiMcpServer.Create("mcp-docs", "https://example.com/mcp", original, null, null);
        var before = server.HeadersJson;

        server.UpdateDetails(null, null, null, false, null, null);
        Assert.Equal(before, server.HeadersJson);

        server.UpdateDetails(null, null, new Dictionary<string, string>(), false, null, null);
        Assert.Null(server.HeadersJson);

        server.UpdateDetails(null, null, original, false, null, null);
        Assert.Equal(before, server.HeadersJson);
        server.UpdateDetails(null, null, new Dictionary<string, string> { ["X-New"] = "ignored" }, true, null, null);
        Assert.Null(server.HeadersJson);
        Assert.Null(SysAiMcpServer.NormalizeHeaders(null));
        Assert.Null(SysAiMcpServer.NormalizeHeaders(new Dictionary<string, string>()));
    }

    [Fact]
    public void 请求头数量键值长度与正文长度应受限()
    {
        var tooMany = Enumerable.Range(0, SysAiMcpServer.MaxHeaderCount + 1)
            .ToDictionary(index => $"X-{index}", _ => "v");
        Assert.Throws<DomainException>(() => SysAiMcpServer.SerializeHeaders(tooMany));
        Assert.Throws<DomainException>(() => SysAiMcpServer.SerializeHeaders(
            new Dictionary<string, string> { [new string('k', SysAiMcpServer.MaxHeaderNameLength + 1)] = "v" }));
        Assert.Throws<DomainException>(() => SysAiMcpServer.SerializeHeaders(
            new Dictionary<string, string> { ["X-Test"] = new string('v', SysAiMcpServer.MaxHeaderValueLength + 1) }));
        Assert.Throws<DomainException>(() => SysAiMcpServer.SerializeHeaders(
            new Dictionary<string, string>
            {
                ["Authorization"] = "Bearer one",
                ["authorization"] = "Bearer two"
            }));
        Assert.Throws<DomainException>(() => SysAiMcpServer.SerializeHeaders(
            new Dictionary<string, string>
            {
                ["X-One"] = new string('a', 4_500),
                ["X-Two"] = new string('b', 4_500)
            }));
    }

    [Fact]
    public void 请求头校验异常不得回显键或值()
    {
        const string secret = "super-secret-header-value";
        var failures = new Action[]
        {
            () => SysAiMcpServer.SerializeHeaders(new Dictionary<string, string> { ["Authorization"] = $"{secret}\r\nInjected: yes" }),
            () => SysAiMcpServer.SerializeHeaders(new Dictionary<string, string> { [$"X {secret}"] = "value" }),
            () => SysAiMcpServer.SerializeHeaders(new Dictionary<string, string> { ["X-Test"] = new string('s', 1_001) + secret }),
            () => SysAiMcpServer.ParseHeaders($$"""{"X-Test":{{secret}}}"""),
            () => SysAiMcpServer.ParseHeaders("""{"Authorization":123}"""),
            () => SysAiMcpServer.ParseHeaders($$"""{"X-Test":"{{secret}}",}""")
        };

        foreach (var failure in failures)
        {
            var exception = Assert.Throws<DomainException>(failure);
            Assert.DoesNotContain(secret, exception.Message);
            Assert.DoesNotContain("Authorization", exception.Message);
        }
    }

    [Fact]
    public void 持久化请求头仅允许字符串对象且重新执行保存侧限制()
    {
        Assert.Empty(SysAiMcpServer.ParseHeaders(null));
        Assert.Throws<DomainException>(() => SysAiMcpServer.ParseHeaders("[]"));
        Assert.Throws<DomainException>(() => SysAiMcpServer.ParseHeaders("null"));
        Assert.Throws<DomainException>(() => SysAiMcpServer.ParseHeaders("not-json"));
        Assert.Throws<DomainException>(() => SysAiMcpServer.ParseHeaders("""{"X-Test":null}"""));
    }

    [Fact]
    public void stdio传输应保存命令参数与环境变量且端点为空()
    {
        var server = SysAiMcpServer.Create("mcp-local", "https://ignored.example/mcp", null, null, null,
            SysAiMcpServer.TransportStdio, " npx ", ["-y", "@modelcontextprotocol/server-filesystem"],
            new Dictionary<string, string> { ["API_KEY"] = "secret", ["DEBUG"] = "1" });

        Assert.Equal(SysAiMcpServer.TransportStdio, server.TransportType);
        Assert.Equal(string.Empty, server.Endpoint);
        Assert.Equal("npx", server.Command);
        Assert.Equal(["-y", "@modelcontextprotocol/server-filesystem"],
            SysAiMcpServer.ParseArguments(server.ArgumentsJson));
        Assert.Equal("""{"API_KEY":"secret","DEBUG":"1"}""", server.EnvironmentJson);
        Assert.Equal(["API_KEY", "DEBUG"], SysAiMcpServer.ParseEnvironmentNames(server.EnvironmentJson));
    }

    [Fact]
    public void stdio缺少命令应拒绝且非stdio不保留命令()
    {
        Assert.Throws<DomainException>(() => SysAiMcpServer.Create("mcp-local", null, null, null, null,
            SysAiMcpServer.TransportStdio));

        var server = SysAiMcpServer.Create("mcp-docs", "https://example.com/mcp", null, null, null,
            SysAiMcpServer.TransportSse, "npx", ["-y"], new Dictionary<string, string> { ["A"] = "1" });
        Assert.Null(server.Command);
        Assert.Equal(SysAiMcpServer.TransportSse, server.TransportType);
        Assert.NotNull(server.EnvironmentJson);
    }

    [Fact]
    public void 从stdio切回HTTP应清理命令并保留端点()
    {
        var server = SysAiMcpServer.Create("mcp-local", null, null, null, null,
            SysAiMcpServer.TransportStdio, "npx", ["-y"], new Dictionary<string, string> { ["A"] = "1" });

        server.UpdateDetails(null, "https://example.com/mcp", null, false, null, null,
            SysAiMcpServer.TransportAuto, "ignored", ["-y"], null);

        Assert.Equal(SysAiMcpServer.TransportAuto, server.TransportType);
        Assert.Null(server.Command);
        Assert.Equal("https://example.com/mcp", server.Endpoint);
    }

    [Fact]
    public void 非法传输类型与环境变量应拒绝()
    {
        Assert.Throws<DomainException>(() => SysAiMcpServer.NormalizeTransport("websocket"));
        Assert.Throws<DomainException>(() => SysAiMcpServer.NormalizeEnvironment(
            new Dictionary<string, string> { ["1BAD"] = "v" }));
        Assert.Throws<DomainException>(() => SysAiMcpServer.NormalizeEnvironment(
            new Dictionary<string, string> { ["A"] = "line1\nline2" }));
        Assert.Throws<DomainException>(() => SysAiMcpServer.SerializeArguments(
            [new string('a', SysAiMcpServer.MaxArgumentLength + 1)]));
    }
}
