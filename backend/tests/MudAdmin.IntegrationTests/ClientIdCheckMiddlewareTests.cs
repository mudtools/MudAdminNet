using System.Security.Claims;
using System.Text;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.Pipeline;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.IntegrationTests;

/// <summary>
/// clientid 必传语义回归（auth-security-remediation-plan S3/S4.2，离线直接驱动）：
/// 核心不变量——已认证请求且 token 含 clientid claim 时，header/Query 均缺失即拒绝
/// （对齐源端 SecurityConfig"必传"语义）；SSE EventSource 走 Query 传参放行；
/// 策略读取失败按 ClientCheck:FailOpen 决定放行/拒绝。
/// </summary>
public class ClientIdCheckMiddlewareTests
{
    private sealed class FakeClientInfo(string? ip) : IClientInfo
    {
        public string? Ip { get; } = ip;

        public string? Browser => null;

        public string? Os => null;
    }

    private sealed class FakeClientPolicyReader(ClientPolicy? policy) : IClientPolicyReader
    {
        public Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
            => Task.FromResult(policy);
    }

    private sealed class ThrowingPolicyReader : IClientPolicyReader
    {
        public Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
            => throw new InvalidOperationException("目录库暂时不可用");
    }

    private static ClientIdCheckMiddleware Build(
        Action? onCalled = null, bool failOpen = true)
        => new(_ =>
        {
            onCalled?.Invoke();
            return Task.CompletedTask;
        }, NullLogger<ClientIdCheckMiddleware>.Instance,
            Options.Create(new ClientCheckOptions { FailOpen = failOpen }));

    /// <summary>已认证上下文：token 含 clientid=client-a claim</summary>
    private static DefaultHttpContext AuthedContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/system/user/list";
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(TokenConstants.ClientIdClaim, "client-a")], "test"));
        return context;
    }

    private static HttpContext WithPolicyReader(HttpContext context, IClientPolicyReader reader)
    {
        context.RequestServices = new ServiceCollection().AddSingleton(reader).BuildServiceProvider();
        return context;
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body, Encoding.UTF8).ReadToEndAsync();
    }

    [Fact]
    public async Task 已认证请求缺失clientid应拒绝()
    {
        var called = false;
        var context = AuthedContext();

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(null)), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端id不能为空", await ReadBodyAsync(context));
        Assert.Contains("403", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task 缺失header但Query携带一致clientid应放行()
    {
        // SSE EventSource 无法携带自定义 header，走 Query 传参（前端 message.ts 已追加 clientid query）
        var called = false;
        var context = AuthedContext();
        context.Request.Query = new QueryCollection(
            new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
            {
                [TokenConstants.ClientId] = "client-a"
            });

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(null)), new FakeClientInfo("10.0.0.1"));

        Assert.True(called);
    }

    [Fact]
    public async Task 携带不一致clientid应拒绝()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-b";

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(null)), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端id无效", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task 匿名请求应跳过校验()
    {
        var called = false;
        var context = new DefaultHttpContext();
        context.Request.Path = "/auth/login";
        context.Response.Body = new MemoryStream();

        await Build(() => called = true).InvokeAsync(context, new FakeClientInfo("10.0.0.1"));

        Assert.True(called);
    }

    [Fact]
    public async Task Token无clientid声明应跳过校验()
    {
        var called = false;
        var context = new DefaultHttpContext();
        context.Request.Path = "/system/user/list";
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "1")], "test"));

        await Build(() => called = true).InvokeAsync(context, new FakeClientInfo("10.0.0.1"));

        Assert.True(called);
    }

    [Fact]
    public async Task 策略读取失败且FailOpen为真应放行()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-a";

        await Build(() => called = true, failOpen: true).InvokeAsync(
            WithPolicyReader(context, new ThrowingPolicyReader()), new FakeClientInfo("10.0.0.1"));

        Assert.True(called);
    }

    [Fact]
    public async Task 策略读取失败且FailOpen为假应拒绝()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-a";

        await Build(() => called = true, failOpen: false).InvokeAsync(
            WithPolicyReader(context, new ThrowingPolicyReader()), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端策略校验暂不可用", await ReadBodyAsync(context));
    }
}