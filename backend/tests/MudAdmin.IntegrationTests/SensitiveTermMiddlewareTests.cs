using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.Push;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.IntegrationTests;

/// <summary>
/// 业务敏感词中间件回归：响应脱敏、豁免、时间窗、请求还原、写守卫、停用规则别名历史。
/// </summary>
public class SensitiveTermMiddlewareTests : IDisposable
{
    public void Dispose()
    {
        CurrentUserAmbient.Clear();
        GC.SuppressFinalize(this);
    }

    private static readonly SensitiveTermRule ActiveRule =
        new(new SensitiveTermRuleSnapshot(1, "通信工程", "#TXGC#", true, null, null, null, null));

    [Fact]
    public async Task 非豁免用户响应应脱敏()
    {
        var context = NewContext();
        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync("{\"projectName\":\"通信工程一期\"}"));

        Assert.Contains("#TXGC#", body);
        Assert.DoesNotContain("通信工程", body);
    }

    [Fact]
    public async Task 超级管理员响应应保持原文()
    {
        SetUser(SystemConstants.SuperAdminUserId);
        var context = NewContext();
        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync("{\"projectName\":\"通信工程一期\"}"));

        Assert.Contains("通信工程", body);
        Assert.DoesNotContain("#TXGC#", body);
    }

    [Fact]
    public async Task 时间窗外响应应保持原文但输入仍可还原()
    {
        var now = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var rule = new SensitiveTermRule(new SensitiveTermRuleSnapshot(1, "通信工程", "#TXGC#", true,
            new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 2, 28, 0, 0, 0, DateTimeKind.Utc),
            null, null));

        SetUser(5);
        var outputContext = NewContext();
        var output = await InvokeAsync(outputContext, SensitiveTermRuleSet.FromRules([rule]),
            ctx => ctx.Response.WriteAsync("{\"projectName\":\"通信工程一期\"}"), new FixedTimeProvider(now));
        Assert.Contains("通信工程", output);

        string? captured = null;
        var inputContext = NewContext();
        inputContext.Request.Method = HttpMethods.Put;
        inputContext.Request.ContentType = "application/json; charset=utf-8";
        SetBody(inputContext.Request, "{\"projectName\":\"#TXGC#一期\"}");
        await InvokeAsync(inputContext, SensitiveTermRuleSet.FromRules([rule]),
            async ctx =>
            {
                captured = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
                await ctx.Response.WriteAsync("{}");
            }, new FixedTimeProvider(now));
        Assert.Contains("通信工程", captured);
    }

    [Fact]
    public async Task 停用规则不参与输出但别名仍可还原()
    {
        var disabled = new SensitiveTermRule(new SensitiveTermRuleSnapshot(1, "通信工程", "#TXGC#", false, null, null,
            null, null));

        SetUser(5);
        var outputContext = NewContext();
        var output = await InvokeAsync(outputContext, SensitiveTermRuleSet.FromRules([disabled]),
            ctx => ctx.Response.WriteAsync("{\"projectName\":\"通信工程一期\"}"));
        Assert.Contains("通信工程", output);

        string? captured = null;
        var inputContext = NewContext();
        inputContext.Request.Method = HttpMethods.Put;
        inputContext.Request.ContentType = "application/json; charset=utf-8";
        SetBody(inputContext.Request, "{\"projectName\":\"#TXGC#一期\"}");
        await InvokeAsync(inputContext, SensitiveTermRuleSet.FromRules([disabled]),
            async ctx =>
            {
                captured = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
                await ctx.Response.WriteAsync("{}");
            });
        Assert.Contains("通信工程", captured);
        Assert.DoesNotContain("#TXGC#", captured);
    }

    [Fact]
    public async Task 查询串别名应还原()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.QueryString = new QueryString("?keyword=%23TXGC%23");

        string? captured = null;
        await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]), ctx =>
        {
            captured = ctx.Request.Query["keyword"].ToString();
            return ctx.Response.WriteAsync("{}");
        });

        Assert.Equal("通信工程", captured);
    }

    [Fact]
    public async Task 写守卫应拒绝真实术语且不进入下游()
    {
        SetUser(5);
        var context = NewContext();
        context.RequestServices = new ServiceCollection().BuildServiceProvider();
        context.Request.Method = HttpMethods.Put;
        context.Request.ContentType = "application/json; charset=utf-8";
        SetBody(context.Request, "{\"projectName\":\"通信工程\"}");

        var called = false;
        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]), ctx =>
        {
            called = true;
            return ctx.Response.WriteAsync("{}");
        });

        Assert.False(called);
        Assert.Contains("400", body);
    }

    [Fact]
    public async Task 未登录用户响应应脱敏()
    {
        var context = NewContext();
        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync("{\"projectName\":\"通信工程一期\"}"));

        Assert.Contains("#TXGC#", body);
    }

    [Fact]
    public async Task 生效规则下别名应还原为真实文本()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Method = HttpMethods.Put;
        context.Request.ContentType = "application/json; charset=utf-8";
        SetBody(context.Request, "{\"projectName\":\"#TXGC#一期\"}");

        string? captured = null;
        await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]), async ctx =>
        {
            captured = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
            await ctx.Response.WriteAsync("{}");
        });

        Assert.Contains("通信工程一期", captured);
    }

    [Fact]
    public async Task 响应改写后应更新内容长度()
    {
        SetUser(5);
        var payload = "{\"projectName\":\"通信工程一期\"}";
        var context = NewContext();
        context.Response.ContentLength = Encoding.UTF8.GetByteCount(payload);

        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync(payload));

        Assert.Equal(Encoding.UTF8.GetByteCount(body), context.Response.ContentLength);
        Assert.Contains("#TXGC#", body);
    }

    [Fact]
    public async Task 导出路径应整体跳过改写()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Path = "/demo/export/data";

        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync("{\"projectName\":\"通信工程一期\"}"));

        Assert.Contains("通信工程", body);
        Assert.DoesNotContain("#TXGC#", body);
    }

    [Fact]
    public async Task SSE端点应跳过改写()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Path = "/resource/message";
        context.SetEndpoint(new Endpoint(null,
            new EndpointMetadataCollection(new SseEndpointAttribute()), "sse"));

        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync("{\"projectName\":\"通信工程一期\"}"));

        Assert.Contains("通信工程", body);
        Assert.DoesNotContain("#TXGC#", body);
    }

    [Fact]
    public async Task 超过响应上限应原样透传()
    {
        SetUser(5);
        var payload = "{\"projectName\":\"通信工程" + new string('a', 2 * 1024 * 1024) + "\"}";
        var context = NewContext();

        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync(payload));

        Assert.Contains("通信工程", body);
        Assert.DoesNotContain("#TXGC#", body);
        Assert.Equal(Encoding.UTF8.GetByteCount(payload), Encoding.UTF8.GetByteCount(body));
    }

    private static DefaultHttpContext NewContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/demo";
        context.Response.Body = new MemoryStream();
        context.Response.ContentType = "application/json; charset=utf-8";
        return context;
    }

    private static async Task<string> InvokeAsync(DefaultHttpContext context, SensitiveTermRuleSet ruleSet,
        RequestDelegate next, TimeProvider? timeProvider = null)
    {
        var middleware = new SensitiveTermMiddleware(next, timeProvider ?? TimeProvider.System,
            NullLogger<SensitiveTermMiddleware>.Instance);
        await middleware.InvokeAsync(context, new StaticProvider(ruleSet));

        var stream = (MemoryStream)context.Response.Body;
        stream.Position = 0;
        return await new StreamReader(stream, Encoding.UTF8).ReadToEndAsync();
    }

    private static void SetBody(HttpRequest request, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        request.Body = new MemoryStream(bytes);
        request.ContentLength = bytes.Length;
    }

    private static void SetUser(long userId)
    {
        CurrentUserAmbient.Set(new LoginUser
        {
            UserId = userId,
            RolePermission = new HashSet<string>(),
            MenuPermission = new HashSet<string>()
        });
    }

    private sealed class StaticProvider(SensitiveTermRuleSet ruleSet) : ISensitiveTermRuleSetProvider
    {
        public ValueTask<SensitiveTermRuleSet> GetAsync(CancellationToken ct = default)
            => ValueTask.FromResult(ruleSet);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
