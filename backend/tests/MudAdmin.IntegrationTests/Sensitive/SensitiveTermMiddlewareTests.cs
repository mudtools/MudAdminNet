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
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.IntegrationTests.Sensitive;

/// <summary>
/// 业务敏感词中间件回归：响应脱敏、豁免、时间窗、请求还原、写守卫、停用规则别名历史。
/// </summary>
[Trait("Category", "Component")]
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

    [Theory]
    [InlineData("/auth/login")]
    [InlineData("/health")]
    [InlineData("/system/sensitive-term/list")]
    [InlineData("/demo/template/download")]
    [InlineData("//demo//exportPdf//data")]
    public async Task 跳过路径应保持原文(string path)
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Path = path;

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
    public async Task 无内容长度的JSON写请求仍应执行守卫()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        SetBody(context.Request, "{\"projectName\":\"通信工程\"}", withContentLength: false);

        var called = false;
        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]), _ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        Assert.False(called);
        Assert.Contains("400", body);
    }

    [Fact]
    public async Task 无内容长度的JSON写请求仍应还原别名()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Method = HttpMethods.Put;
        context.Request.ContentType = "application/json";
        SetBody(context.Request, "{\"projectName\":\"#TXGC#\"}", withContentLength: false);

        string? captured = null;
        await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]), async ctx =>
        {
            using var reader = new StreamReader(ctx.Request.Body);
            captured = await reader.ReadToEndAsync();
            await ctx.Response.WriteAsync("{}");
        });

        Assert.Contains("通信工程", captured);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 超过请求上限的写请求应拒绝而非放行(bool withContentLength)
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        SetBody(context.Request, "{\"projectName\":\"通信工程\",\"padding\":\"" + new string('x', 256 * 1024) + "\"}",
            withContentLength);

        var called = false;
        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]), _ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        Assert.False(called);
        Assert.Contains("上限", body);
        Assert.True(context.Items.ContainsKey(SensitiveTermMiddleware.RequestRejectedItemKey));
    }

    [Fact]
    public async Task URL编码表单应还原别名并跳过凭证字段()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/x-www-form-urlencoded";
        SetBody(context.Request, "projectName=%23TXGC%23&password=%23TXGC%23");

        await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync("{}"));

        Assert.Equal("通信工程", context.Request.Form["projectName"].ToString());
        Assert.Equal("#TXGC#", context.Request.Form["password"].ToString());
    }

    [Fact]
    public async Task URL编码表单中的真实术语应被拒绝()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/x-www-form-urlencoded";
        SetBody(context.Request, "projectName=%E9%80%9A%E4%BF%A1%E5%B7%A5%E7%A8%8B");

        var called = false;
        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]), _ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        Assert.False(called);
        Assert.Contains("400", body);
    }

    [Fact]
    public async Task 查询串还原应跳过凭证字段()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.QueryString = new QueryString("?keyword=%23TXGC%23&newPassword=%23TXGC%23");

        await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync("{}"));

        Assert.Equal("通信工程", context.Request.Query["keyword"].ToString());
        Assert.Equal("#TXGC#", context.Request.Query["newPassword"].ToString());
    }

    [Fact]
    public async Task 角色授权路径不应被误判为认证端点()
    {
        SetUser(5);
        var context = NewContext();
        context.Request.Path = "/system/user/authRole/1";

        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([ActiveRule]),
            ctx => ctx.Response.WriteAsync("{\"userName\":\"通信工程\"}"));

        Assert.Contains("#TXGC#", body);
        Assert.DoesNotContain("通信工程", body);
    }

    [Fact]
    public async Task 豁免角色应同时跳过输出脱敏和输入还原()
    {
        SetUser(5, roles: ["auditor"]);
        var rule = new SensitiveTermRule(new SensitiveTermRuleSnapshot(1, "通信工程", "#TXGC#", true,
            null, null, "auditor", null));
        var context = NewContext();
        context.Request.Method = HttpMethods.Put;
        context.Request.ContentType = "application/json";
        SetBody(context.Request, "{\"projectName\":\"#TXGC#\"}");

        string? captured = null;
        var output = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([rule]), async ctx =>
        {
            captured = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
            await ctx.Response.WriteAsync("{\"projectName\":\"通信工程\"}");
        });

        Assert.Contains("#TXGC#", captured);
        Assert.Contains("通信工程", output);
    }

    [Fact]
    public void 同时配置角色与权限时应全部命中才豁免()
    {
        var rule = new SensitiveTermRule(new SensitiveTermRuleSnapshot(1, "通信工程", "#TXGC#", true,
            null, null, "auditor", "sensitive:view"));
        var roleOnly = new LoginUser
        {
            UserId = 5,
            RolePermission = new HashSet<string>(["auditor"]),
            MenuPermission = new HashSet<string>(["other:view"])
        };
        var permissionOnly = new LoginUser
        {
            UserId = 5,
            RolePermission = new HashSet<string>(["other"]),
            MenuPermission = new HashSet<string>(["sensitive:view"])
        };
        var both = new LoginUser
        {
            UserId = 5,
            RolePermission = new HashSet<string>(["auditor"]),
            MenuPermission = new HashSet<string>(["sensitive:view"])
        };

        Assert.False(rule.IsExemptFor(roleOnly));
        Assert.False(rule.IsExemptFor(permissionOnly));
        Assert.True(rule.IsExemptFor(both));
    }

    [Fact]
    public void 权限通配符应满足豁免权限条件()
    {
        var rule = new SensitiveTermRule(new SensitiveTermRuleSnapshot(1, "通信工程", "#TXGC#", true,
            null, null, null, "sensitive:view"));
        var user = new LoginUser
        {
            UserId = 5,
            RolePermission = new HashSet<string>(),
            MenuPermission = new HashSet<string>([PermissionConstants.AllPermission])
        };

        Assert.True(rule.IsExemptFor(user));
    }

    [Fact]
    public async Task 改写结果超限应拒绝且不回传明文()
    {
        SetUser(5);
        var rule = new SensitiveTermRule(new SensitiveTermRuleSnapshot(1, "a", new string('b', 100), true,
            null, null, null, null));
        var context = NewContext();

        var body = await InvokeAsync(context, SensitiveTermRuleSet.FromRules([rule]),
            ctx => ctx.Response.WriteAsync("{\"value\":\"" + new string('a', 100_000) + "\"}"));

        Assert.Contains("500", body);
        Assert.Contains("上限", body);
        Assert.DoesNotContain("bbbb", body);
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
        var time = timeProvider ?? TimeProvider.System;
        var middleware = new SensitiveTermMiddleware(next,
            new SensitiveTermMatcherSelector(time),
            new SensitiveTermRequestRewriter(NullLogger<SensitiveTermRequestRewriter>.Instance),
            new SensitiveTermResponseRewriter(NullLogger<SensitiveTermResponseRewriter>.Instance));
        await middleware.InvokeAsync(context, new StaticProvider(ruleSet));

        var stream = (MemoryStream)context.Response.Body;
        stream.Position = 0;
        return await new StreamReader(stream, Encoding.UTF8).ReadToEndAsync();
    }

    private static void SetBody(HttpRequest request, string json, bool withContentLength = true)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        request.Body = new MemoryStream(bytes);
        request.ContentLength = withContentLength ? bytes.Length : null;
    }

    private static void SetUser(long userId, string[]? roles = null, string[]? permissions = null)
    {
        CurrentUserAmbient.Set(new LoginUser
        {
            UserId = userId,
            RolePermission = new HashSet<string>(roles ?? []),
            MenuPermission = new HashSet<string>(permissions ?? [])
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
