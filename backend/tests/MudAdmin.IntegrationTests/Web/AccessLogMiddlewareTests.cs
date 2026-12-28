using System.Net;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Middleware;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 访问日志中间件测试：验证每请求一条摘要、HTTP 200 业务错误识别、未捕获异常记录、豁免前缀不误伤。
/// </summary>
[Trait("Category", "Component")]
public sealed class AccessLogMiddlewareTests
{
    [Fact]
    public async Task 正常请求应输出一条含完整字段的Information摘要()
    {
        using var harness = new Harness();
        var context = BuildContext("GET", "/system/user/list");
        context.Items[TokenConstants.LoginUserKey] = new LoginUser { Username = "admin" };

        await harness.RunAsync(context);

        var evt = Assert.Single(harness.Events);
        Assert.Equal(LogEventLevel.Information, evt.Level);
        Assert.Equal("GET", Scalar<string>(evt, "Method"));
        Assert.Equal("/system/user/list", Scalar<string>(evt, "Path"));
        Assert.Equal(200, Scalar<int>(evt, "StatusCode"));
        Assert.Equal("203.0.113.10", Scalar<string>(evt, "ClientIp"));
        Assert.Equal("admin", Scalar<string>(evt, "Username"));
        Assert.Null(Scalar<string>(evt, "Error"));
        Assert.True(Scalar<double>(evt, "ElapsedMs") >= 0);
    }

    [Fact]
    public async Task HTTP200携带业务错误标记时应记录失败原因()
    {
        using var harness = new Harness();
        var context = BuildContext("POST", "/workflow/instance/start");

        await harness.RunAsync(context, ctx =>
        {
            ctx.Items[OperLogConstants.ErrorItemKey] = "没有访问权限";
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });

        var evt = Assert.Single(harness.Events);
        Assert.Equal(200, Scalar<int>(evt, "StatusCode"));
        Assert.Equal("没有访问权限", Scalar<string>(evt, "Error"));
    }

    [Fact]
    public async Task 下游非异常短路应记录最终响应状态码()
    {
        using var harness = new Harness();
        var context = BuildContext("POST", "/auth/login");

        await harness.RunAsync(context, ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return Task.CompletedTask;
        });

        var evt = Assert.Single(harness.Events);
        Assert.Equal(429, Scalar<int>(evt, "StatusCode"));
    }

    [Fact]
    public async Task 下游未捕获异常应记录一条500后原样抛出()
    {
        using var harness = new Harness();
        var context = BuildContext("POST", "/demo/save");

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.RunAsync(context,
            _ => throw new InvalidOperationException("db down")));

        var evt = Assert.Single(harness.Events);
        Assert.Equal(500, Scalar<int>(evt, "StatusCode"));
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    [InlineData("/upload/2026/avatar.png")]
    [InlineData("/OPENAPI/v1.json")]
    [InlineData("/scalar/scalar.js")]
    public async Task 豁免前缀不应产生访问日志但仍执行下游(string path)
    {
        using var harness = new Harness();
        var context = BuildContext("GET", path);
        var called = false;

        await harness.RunAsync(context, _ =>
        {
            called = true;
            return Task.CompletedTask;
        }, publicBase: path.StartsWith("/upload", StringComparison.Ordinal) ? "/upload" : "/files");

        Assert.True(called);
        Assert.Empty(harness.Events);
    }

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/healthz-probe")]
    [InlineData("/uploader/list")]
    [InlineData("/openapi-v2.json")]
    [InlineData("/scalar-admin")]
    public async Task 相近前缀业务路径不应被误豁免(string path)
    {
        using var harness = new Harness();
        var context = BuildContext("GET", path);

        await harness.RunAsync(context);

        Assert.Single(harness.Events);
    }

    [Fact]
    public async Task 自定义OssPublicBase下的静态资源应豁免且超长错误被截断()
    {
        using var harness = new Harness();
        await harness.RunAsync(BuildContext("GET", "/static/a.jpg"), _ => Task.CompletedTask, "/static/");
        Assert.Empty(harness.Events);

        var context = BuildContext("GET", "/system/notice");
        await harness.RunAsync(context, ctx =>
        {
            ctx.Items[OperLogConstants.ErrorItemKey] = new string('x', 500);
            return Task.CompletedTask;
        });

        var evt = Assert.Single(harness.Events);
        Assert.Equal(200, Scalar<string>(evt, "Error")!.Length);
    }

    private static DefaultHttpContext BuildContext(string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        return context;
    }

    private static T? Scalar<T>(LogEvent evt, string name)
    {
        var prop = Assert.IsType<ScalarValue>(evt.Properties[name]);
        return prop.Value is null ? default : (T)prop.Value;
    }

    private sealed class RecordingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    private sealed class Harness : IDisposable
    {
        private readonly RecordingSink _sink = new();
        private readonly Serilog.Core.Logger _logger;
        private readonly ServiceProvider _provider;
        private readonly ILoggerFactory _factory;

        public List<LogEvent> Events => _sink.Events;

        public Harness()
        {
            _logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.Sink(_sink)
                .CreateLogger();
            var services = new ServiceCollection();
            services.AddLogging(builder => builder.ClearProviders().AddSerilog(_logger, dispose: false));
            _provider = services.BuildServiceProvider();
            _factory = _provider.GetRequiredService<ILoggerFactory>();
        }

        public ILogger<AccessLogMiddleware> Logger => _factory.CreateLogger<AccessLogMiddleware>();

        public Task RunAsync(HttpContext context, RequestDelegate? next = null, string publicBase = "/upload")
        {
            var middleware = new AccessLogMiddleware(next ?? (_ => Task.CompletedTask), Logger);
            return middleware.InvokeAsync(context, Options.Create(new OssOptions { PublicBase = publicBase }));
        }

        public void Dispose()
        {
            _factory.Dispose();
            _provider.Dispose();
            _logger.Dispose();
        }
    }
}
