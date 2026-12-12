using System.Net;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Context;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 可信代理链回归（docs/需求说明-02-组织机构权限架构.md P0，离线直接驱动）：
/// 核心不变量——业务代码只读 Connection.RemoteIpAddress，X-Forwarded-For 只经
/// ForwardedHeaders 中间件（Web:KnownProxies 非空才启用）从右向左剥离可信代理还原，
/// 客户端伪造的 XFF 首段不再污染登录日志/限流分区/IP 白名单。
/// </summary>
[Trait("Category", "Component")]
public class ForwardedHeadersTests
{
    private sealed class StaticAccessor(HttpContext context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private sealed class StaticOptions(Microsoft.AspNetCore.Builder.ForwardedHeadersOptions value)
        : IOptions<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>
    {
        public Microsoft.AspNetCore.Builder.ForwardedHeadersOptions Value { get; } = value;
    }

    /// <summary>构造直连地址为 loopback 的请求上下文（模拟 TestServer/本机直连）</summary>
    private static DefaultHttpContext DirectContext()
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        return http;
    }

    /// <summary>与 Program.cs 一致的显式 options 构造：清空 KnownIPNetworks，避免默认 loopback/保留网段被信任
    /// （.NET 10 起 ForwardedHeadersOptions 位于 Microsoft.AspNetCore.Builder）</summary>
    private static Microsoft.AspNetCore.Builder.ForwardedHeadersOptions OptionsWithProxies(
        params string[] proxies)
    {
        var options = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
        };
        options.KnownIPNetworks.Clear();
        foreach (var proxy in proxies)
        {
            if (proxy.Contains('/'))
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxy));
            }
            else
            {
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            }
        }

        return options;
    }

    private static async Task<DefaultHttpContext> RunThroughForwardedHeadersAsync(
        Microsoft.AspNetCore.Builder.ForwardedHeadersOptions options, DefaultHttpContext http)
    {
        // .NET 10 构造顺序：next → loggerFactory → options；处理方法名为 Invoke
        var middleware = new ForwardedHeadersMiddleware(
            _ => Task.CompletedTask, NullLoggerFactory.Instance, new StaticOptions(options));
        await middleware.Invoke(http);
        return http;
    }

    [Fact]
    public async Task 未配置可信代理时伪造XFF应被完全忽略()
    {
        // KnownProxies 为空 → Program.cs 不启用 ForwardedHeaders，业务代码只读 RemoteIpAddress
        var http = DirectContext();
        http.Request.Headers["X-Forwarded-For"] = "9.9.9.9";
        var accessor = new HttpClientInfoAccessor(new StaticAccessor(http));

        Assert.Equal("127.0.0.1", accessor.Ip);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task 配置可信代理时XFF首段伪造应取尾段真实值()
    {
        // 直连 127.0.0.1 为可信代理（模拟入口反向代理）：XFF 尾段是代理追加的真实客户端 IP，
        // 首段为攻击者可控值，ForwardedHeaders 从右向左剥离后只取尾段
        var http = DirectContext();
        http.Request.Headers["X-Forwarded-For"] = "9.9.9.9, 5.6.7.8";

        await RunThroughForwardedHeadersAsync(OptionsWithProxies("127.0.0.1"), http);

        Assert.Equal(IPAddress.Parse("5.6.7.8"), http.Connection.RemoteIpAddress);
        Assert.Equal("5.6.7.8", new HttpClientInfoAccessor(new StaticAccessor(http)).Ip);
    }

    [Fact]
    public async Task 直连地址不在可信代理清单时XFF应被丢弃()
    {
        // KnownProxies 只信任 10.0.0.1，实际直连 127.0.0.1：来源不可信，XFF 整体忽略
        var http = DirectContext();
        http.Request.Headers["X-Forwarded-For"] = "9.9.9.9, 5.6.7.8";

        await RunThroughForwardedHeadersAsync(OptionsWithProxies("10.0.0.1"), http);

        Assert.Equal(IPAddress.Loopback, http.Connection.RemoteIpAddress);
        Assert.Equal("127.0.0.1", new HttpClientInfoAccessor(new StaticAccessor(http)).Ip);
    }

    [Fact]
    public async Task 可信代理清单支持网段形式()
    {
        var http = DirectContext();
        http.Request.Headers["X-Forwarded-For"] = "9.9.9.9, 5.6.7.8";

        await RunThroughForwardedHeadersAsync(OptionsWithProxies("127.0.0.0/8"), http);

        Assert.Equal(IPAddress.Parse("5.6.7.8"), http.Connection.RemoteIpAddress);
    }
}
