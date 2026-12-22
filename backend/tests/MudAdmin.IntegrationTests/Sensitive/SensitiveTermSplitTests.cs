using System.Net;
using System.Text;
using System.Text.Json;

using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.OperLog;
using MudAdmin.Api.Pipeline;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Web;

using MudAdmin.IntegrationTests.Web;

namespace MudAdmin.IntegrationTests.Sensitive;

/// <summary>敏感词拆分回归：匹配器选择、请求/响应改写器、缓冲流语义与管道组合。</summary>
[Trait("Category", "Component")]
public sealed class SensitiveTermSplitTests : IDisposable
{
    private static readonly TermAliasMatcher OutputMatcher =
        TermAliasMatcher.Create([("通信工程", "#TXGC#")]);

    private static readonly TermAliasMatcher GuardMatcher =
        TermAliasMatcher.Create([("通信工程", "通信工程")]);

    private static readonly TermAliasMatcher RestoreMatcher =
        TermAliasMatcher.Create([("#TXGC#", "通信工程")]);

    private static readonly SensitiveTermRule ActiveRule =
        new(new SensitiveTermRuleSnapshot(1, "通信工程", "#TXGC#", true, null, null, null, null));

    public void Dispose()
    {
        CurrentUserAmbient.Clear();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void 选择器_无条件规则走默认匹配器且不读取时钟()
    {
        var selector = new SensitiveTermMatcherSelector(new ThrowingTimeProvider());
        var ruleSet = SensitiveTermRuleSet.FromRules([ActiveRule]);

        var selection = selector.Select(ruleSet, null);

        Assert.False(selection.Bypass);
        Assert.Equal("#TXGC#一期", selection.Output.Replace("通信工程一期"));
        Assert.True(selection.Guard.Contains("通信工程"));
        Assert.False(selection.Guard.Contains("#TXGC#"));
        Assert.Equal("通信工程一期", selection.Restore.Replace("#TXGC#一期"));
    }

    [Fact]
    public void 选择器_超级管理员仅在无条件规则时直接放行()
    {
        var now = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var selector = new SensitiveTermMatcherSelector(new FixedTimeProvider(now));
        var admin = new LoginUser { UserId = SystemConstants.SuperAdminUserId };

        var unconditional = selector.Select(SensitiveTermRuleSet.FromRules([ActiveRule]), admin);
        Assert.True(unconditional.Bypass);
        Assert.True(unconditional.Output.IsEmpty);
        Assert.True(unconditional.Restore.IsEmpty);

        var conditionalRule = new SensitiveTermRule(new SensitiveTermRuleSnapshot(1, "通信工程", "#TXGC#", true,
            null, null, "auditor", null));
        var conditional = selector.Select(SensitiveTermRuleSet.FromRules([conditionalRule]), admin);
        Assert.False(conditional.Bypass);
        Assert.True(conditional.Output.IsEmpty);
        Assert.True(conditional.Restore.IsEmpty);
    }

    [Fact]
    public void 选择器_有条件规则按时间窗与豁免筛选输出且保留别名还原()
    {
        var now = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var selector = new SensitiveTermMatcherSelector(new FixedTimeProvider(now));
        var future = new SensitiveTermRule(new SensitiveTermRuleSnapshot(2, "涉密词", "#SM#", true,
            new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc), null, null, null));
        var exhausted = new SensitiveTermRule(new SensitiveTermRuleSnapshot(3, "过期词", "#GQ#", true,
            null, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), null, null));
        var disabled = new SensitiveTermRule(new SensitiveTermRuleSnapshot(4, "停用词", "#TY#", false,
            null, null, null, null));
        var exempt = new SensitiveTermRule(new SensitiveTermRuleSnapshot(5, "豁免词", "#HM#", true,
            null, null, "auditor", null));
        var ruleSet = SensitiveTermRuleSet.FromRules([ActiveRule, future, exhausted, disabled, exempt]);

        var anonymous = selector.Select(ruleSet, null);
        Assert.False(anonymous.Bypass);
        Assert.Equal("#TXGC#", anonymous.Output.Replace("通信工程"));
        Assert.Equal("涉密词", anonymous.Output.Replace("涉密词"));
        Assert.Equal("过期词", anonymous.Output.Replace("过期词"));
        Assert.Equal("停用词", anonymous.Output.Replace("停用词"));
        Assert.Equal("#HM#", anonymous.Output.Replace("豁免词"));
        Assert.True(anonymous.Guard.Contains("通信工程"));
        Assert.False(anonymous.Guard.Contains("涉密词"));
        Assert.Equal("通信工程", anonymous.Restore.Replace("#TXGC#"));
        Assert.Equal("涉密词", anonymous.Restore.Replace("#SM#"));
        Assert.Equal("豁免词", anonymous.Restore.Replace("#HM#"));

        var auditor = new LoginUser
        {
            UserId = 5,
            RolePermission = new HashSet<string>(["auditor"]),
            MenuPermission = new HashSet<string>()
        };
        var exemptSelection = selector.Select(ruleSet, auditor);
        Assert.Equal("豁免词", exemptSelection.Output.Replace("豁免词"));
        Assert.Equal("#HM#", exemptSelection.Restore.Replace("#HM#"));
        Assert.Equal("#TXGC#", exemptSelection.Output.Replace("通信工程"));
    }

    [Fact]
    public async Task 请求改写_查询串还原并跳过凭证字段()
    {
        var context = NewContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.QueryString = new QueryString("?keyword=%23TXGC%23&password=%23TXGC%23&token=%23TXGC%23");
        var rewriter = NewRequestRewriter();

        var rejected = await rewriter.RewriteAsync(context, RestoreMatcher, GuardMatcher, CancellationToken.None);

        Assert.False(rejected);
        Assert.Equal("通信工程", context.Request.Query["keyword"].ToString());
        Assert.Equal("#TXGC#", context.Request.Query["password"].ToString());
        Assert.Equal("#TXGC#", context.Request.Query["token"].ToString());
    }

    [Fact]
    public async Task 请求改写_JSON先守卫后还原并标记拒绝项()
    {
        var context = NewContext();
        SetJsonBody(context.Request, "{\"projectName\":\"#TXGC#一期\"}");
        var rewriter = NewRequestRewriter();

        var restored = await rewriter.RewriteAsync(context, RestoreMatcher, GuardMatcher, CancellationToken.None);

        Assert.False(restored);
        context.Request.Body.Position = 0;
        var body = await new StreamReader(context.Request.Body, Encoding.UTF8).ReadToEndAsync();
        Assert.Equal("{\"projectName\":\"通信工程一期\"}", body);
        Assert.Equal(Encoding.UTF8.GetByteCount(body), context.Request.ContentLength);
        Assert.False(context.Items.ContainsKey(SensitiveTermMiddleware.RequestRejectedItemKey));

        var guardContext = NewContext();
        SetJsonBody(guardContext.Request, "{\"projectName\":\"通信工程\",\"alias\":\"#TXGC#\"}");
        var rejected = await rewriter.RewriteAsync(guardContext, RestoreMatcher, GuardMatcher, CancellationToken.None);

        Assert.True(rejected);
        guardContext.Request.Body.Position = 0;
        var original = await new StreamReader(guardContext.Request.Body, Encoding.UTF8).ReadToEndAsync();
        Assert.Contains("#TXGC#", original, StringComparison.Ordinal);
        Assert.Equal(true, guardContext.Items[SensitiveTermMiddleware.RequestRejectedItemKey]);
        Assert.Equal("请求包含受保护的敏感内容，已拒绝",
            Assert.IsType<string>(guardContext.Items[OperLogConstants.ErrorItemKey]));
        Assert.Equal(StatusCodes.Status200OK, guardContext.Response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", guardContext.Response.ContentType);
        var response = await ReadResponseAsync(guardContext);
        Assert.Contains("400", response, StringComparison.Ordinal);
        Assert.Contains("请求包含受保护的敏感内容，已拒绝", response, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 请求改写_表单守卫先于还原且跳过凭证字段()
    {
        var context = NewContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/x-www-form-urlencoded";
        SetBody(context.Request, "projectName=%23TXGC%23&password=%23TXGC%23");
        var rewriter = NewRequestRewriter();

        var rejected = await rewriter.RewriteAsync(context, RestoreMatcher, GuardMatcher, CancellationToken.None);

        Assert.False(rejected);
        Assert.Equal("通信工程", context.Request.Form["projectName"].ToString());
        Assert.Equal("#TXGC#", context.Request.Form["password"].ToString());

        var guardContext = NewContext();
        guardContext.Request.Method = HttpMethods.Post;
        guardContext.Request.ContentType = "application/x-www-form-urlencoded";
        SetBody(guardContext.Request, "projectName=%E9%80%9A%E4%BF%A1%E5%B7%A5%E7%A8%8B&alias=%23TXGC%23");
        var blocked = await rewriter.RewriteAsync(guardContext, RestoreMatcher, GuardMatcher, CancellationToken.None);

        Assert.True(blocked);
        Assert.Equal(true, guardContext.Items[SensitiveTermMiddleware.RequestRejectedItemKey]);
        Assert.Equal("请求包含受保护的敏感内容，已拒绝",
            Assert.IsType<string>(guardContext.Items[OperLogConstants.ErrorItemKey]));
        Assert.Equal(StatusCodes.Status200OK, guardContext.Response.StatusCode);
    }

    [Theory]
    [InlineData(256 * 1024 - 1, false)]
    [InlineData(256 * 1024, false)]
    [InlineData(256 * 1024 + 1, true)]
    public async Task 请求改写_请求体上限边界判定(int size, bool expectedRejected)
    {
        var context = NewContext();
        SetJsonBody(context.Request, JsonPaddingOfSize(size));
        var rewriter = NewRequestRewriter();

        var rejected = await rewriter.RewriteAsync(context, RestoreMatcher, GuardMatcher, CancellationToken.None);

        Assert.Equal(expectedRejected, rejected);
        Assert.Equal(expectedRejected,
            context.Items.ContainsKey(SensitiveTermMiddleware.RequestRejectedItemKey));
        if (expectedRejected)
        {
            Assert.Contains("上限", await ReadResponseAsync(context), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task 请求改写_无内容长度写出上限仍拒绝()
    {
        var context = NewContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        SetBody(context.Request, JsonPayloadOfSize(256 * 1024 + 1), withContentLength: false);
        var rewriter = NewRequestRewriter();

        var rejected = await rewriter.RewriteAsync(context, RestoreMatcher, GuardMatcher, CancellationToken.None);

        Assert.True(rejected);
        Assert.Equal(true, context.Items[SensitiveTermMiddleware.RequestRejectedItemKey]);
        Assert.Equal("请求体超过敏感词处理上限，已拒绝",
            Assert.IsType<string>(context.Items[OperLogConstants.ErrorItemKey]));
    }

    [Fact]
    public async Task 响应改写_匹配命中时改写并更新内容长度与同步刷新()
    {
        var context = NewContext();
        context.Response.ContentLength = Encoding.UTF8.GetByteCount("{\"name\":\"通信工程\"}");
        var nextCalled = false;
        var rewriter = NewResponseRewriter();

        await rewriter.InvokeAsync(context, OutputMatcher, ctx =>
        {
            nextCalled = true;
            var bytes = Encoding.UTF8.GetBytes("{\"name\":\"通信工程\"}");
            ctx.Response.Body.Write(bytes, 0, bytes.Length);
            ctx.Response.Body.Flush();
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.True(nextCalled);
        var body = await ReadResponseAsync(context);
        Assert.Equal("{\"name\":\"#TXGC#\"}", body);
        Assert.Equal(Encoding.UTF8.GetByteCount(body), context.Response.ContentLength);
        Assert.Equal("{\"name\":\"#TXGC#\"}", Encoding.UTF8.GetString(
            ((MemoryStream)context.Response.Body).ToArray()));
    }

    [Fact]
    public async Task 响应改写_未命中不解析且保留原文与长度()
    {
        var context = NewContext();
        var payload = "{\"name\":\"无敏感词\"}";
        context.Response.ContentLength = Encoding.UTF8.GetByteCount(payload);
        var rewriter = NewResponseRewriter();

        await rewriter.InvokeAsync(context, OutputMatcher,
            ctx => ctx.Response.WriteAsync(payload), CancellationToken.None);

        var body = await ReadResponseAsync(context);
        Assert.Equal(payload, body);
        Assert.Equal(Encoding.UTF8.GetByteCount(payload), context.Response.ContentLength);
    }

    [Fact]
    public async Task 响应改写_非改写条件放行()
    {
        var rewriter = NewResponseRewriter();
        var payload = "{\"name\":\"通信工程\"}";
        int[] skippedStatuses = [204, 206, 304];
        foreach (var status in skippedStatuses)
        {
            var context = NewContext();
            context.Response.StatusCode = status;
            await rewriter.InvokeAsync(context, OutputMatcher,
                ctx => ctx.Response.WriteAsync(payload), CancellationToken.None);
            Assert.Equal(payload, await ReadResponseAsync(context));
        }

        var disposition = NewContext();
        disposition.Response.Headers.ContentDisposition = "attachment; filename=test.json";
        await rewriter.InvokeAsync(disposition, OutputMatcher,
            ctx => ctx.Response.WriteAsync(payload), CancellationToken.None);
        Assert.Equal(payload, await ReadResponseAsync(disposition));

        var plain = NewContext();
        plain.Response.ContentType = "text/plain";
        await rewriter.InvokeAsync(plain, OutputMatcher,
            ctx => ctx.Response.WriteAsync(payload), CancellationToken.None);
        Assert.Equal(payload, await ReadResponseAsync(plain));

        var empty = NewContext();
        await rewriter.InvokeAsync(empty, OutputMatcher, _ => Task.CompletedTask, CancellationToken.None);
        Assert.Equal(string.Empty, await ReadResponseAsync(empty));
    }

    [Fact]
    public async Task 响应改写_响应压缩编码存在时仍改写()
    {
        var context = NewContext();
        context.Response.Headers.ContentEncoding = "gzip";
        var rewriter = NewResponseRewriter();

        await rewriter.InvokeAsync(context, OutputMatcher,
            ctx => ctx.Response.WriteAsync("{\"name\":\"通信工程\"}"), CancellationToken.None);

        var body = await ReadResponseAsync(context);
        Assert.Equal("{\"name\":\"#TXGC#\"}", body);
        Assert.Equal("gzip", context.Response.Headers.ContentEncoding.ToString());
    }

    [Fact]
    public async Task 响应改写_响应体上限边界与溢出透传()
    {
        var rewriter = NewResponseRewriter();
        var belowLimitPayload = JsonPayloadOfSize(2 * 1024 * 1024 - 1, "通信工程");
        var belowLimitContext = NewContext();
        await rewriter.InvokeAsync(belowLimitContext, OutputMatcher,
            ctx => ctx.Response.WriteAsync(belowLimitPayload), CancellationToken.None);
        var belowLimitBody = await ReadResponseAsync(belowLimitContext);
        Assert.Contains("#TXGC#", belowLimitBody, StringComparison.Ordinal);
        Assert.DoesNotContain("通信工程", belowLimitBody, StringComparison.Ordinal);

        var atLimitPayload = JsonPayloadOfSize(2 * 1024 * 1024, "通信工程");
        var atLimitContext = NewContext();
        await rewriter.InvokeAsync(atLimitContext, OutputMatcher,
            ctx => ctx.Response.WriteAsync(atLimitPayload), CancellationToken.None);
        var atLimitBody = await ReadResponseAsync(atLimitContext);
        Assert.Contains("#TXGC#", atLimitBody, StringComparison.Ordinal);
        Assert.DoesNotContain("通信工程", atLimitBody, StringComparison.Ordinal);

        var overPayload = JsonPayloadOfSize(2 * 1024 * 1024 + 1, "通信工程");
        var overContext = NewContext();
        await rewriter.InvokeAsync(overContext, OutputMatcher,
            ctx => ctx.Response.WriteAsync(overPayload), CancellationToken.None);
        Assert.Equal(overPayload, await ReadResponseAsync(overContext));
    }

    [Fact]
    public async Task 响应改写_溢出后逐块透传且不再缓冲()
    {
        var context = NewContext();
        var original = (MemoryStream)context.Response.Body;
        var rewriter = NewResponseRewriter();
        var payload = new byte[2 * 1024 * 1024 + 64];
        Array.Fill(payload, (byte)'x');
        var sawFlushedPrefix = false;

        await rewriter.InvokeAsync(context, OutputMatcher, async ctx =>
        {
            ctx.Response.Body.Write(payload.AsSpan(0, 2 * 1024 * 1024 + 32));
            await ctx.Response.Body.WriteAsync(payload.AsMemory(2 * 1024 * 1024 + 32));
            await ctx.Response.Body.FlushAsync();
            sawFlushedPrefix = original.Length == payload.Length;
        }, CancellationToken.None);

        Assert.True(sawFlushedPrefix);
        Assert.Equal(payload, original.ToArray());
    }

    [Fact]
    public async Task 响应改写_溢出前刷新不落到内层流()
    {
        var context = NewContext();
        var original = (MemoryStream)context.Response.Body;
        var rewriter = NewResponseRewriter();
        var flushedBeforeCompletion = -1L;

        await rewriter.InvokeAsync(context, OutputMatcher, async ctx =>
        {
            await ctx.Response.Body.WriteAsync(Encoding.UTF8.GetBytes("{\"name\":\"通信工程\"}"));
            await ctx.Response.Body.FlushAsync();
            ctx.Response.Body.Flush();
            flushedBeforeCompletion = original.Length;
        }, CancellationToken.None);

        Assert.Equal(0, flushedBeforeCompletion);
        Assert.Equal("{\"name\":\"#TXGC#\"}", await ReadResponseAsync(context));
    }

    [Fact]
    public async Task 响应改写_改写结果超限应拒绝并清空内容长度()
    {
        var context = NewContext();
        context.Response.ContentLength = 100;
        var hugeMatcher = TermAliasMatcher.Create([("a", new string('b', 100))]);
        var rewriter = NewResponseRewriter();

        await rewriter.InvokeAsync(context, hugeMatcher,
            ctx => ctx.Response.WriteAsync("{\"value\":\"" + new string('a', 100_000) + "\"}"),
            CancellationToken.None);

        Assert.Null(context.Response.ContentLength);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", context.Response.ContentType);
        Assert.Equal("响应内容超过敏感词改写上限，已拒绝",
            Assert.IsType<string>(context.Items[OperLogConstants.ErrorItemKey]));
        var body = await ReadResponseAsync(context);
        Assert.Contains("500", body, StringComparison.Ordinal);
        Assert.DoesNotContain("bbbb", body, StringComparison.Ordinal);
    }

    [Fact]
    public void 依赖注入_敏感词组件均为单例且AI掩码使用真实实现()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddMudAdminSensitiveTerms();

        Type[] expected =
        [
            typeof(SensitiveTermMatcherSelector),
            typeof(SensitiveTermRequestRewriter),
            typeof(SensitiveTermResponseRewriter),
        ];
        foreach (var type in expected)
        {
            var descriptor = Assert.Single(services, item => item.ServiceType == type);
            Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
            Assert.Equal(type, descriptor.ImplementationType);
        }

        var masker = services.Last(item => item.ServiceType == typeof(IAiContentMasker));
        Assert.Equal(typeof(SensitiveTermAiContentMasker), masker.ImplementationType);
    }

    [Fact]
    public async Task 管道组合_敏感词位于操作日志内侧且拒绝不记录请求参数()
    {
        var publisher = new FakePublisher();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IPublisher>(publisher);
        builder.Services.AddSingleton<ICurrentUser>(new FakeCurrentUser(new LoginUser
        {
            UserId = 5,
            Username = "tester"
        }));
        builder.Services.AddSingleton<IClientInfo>(new FakeClientInfo("10.0.0.1", "Edge", "Windows"));
        builder.Services.AddSingleton<IOperLogDispatcher>(new TestOperLogDispatcher(publisher));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.Configure<MudAdmin.SharedKernel.Options.OperLogOptions>(_ => { });
        builder.Services.AddMudAdminSensitiveTerms();
        builder.Services.AddSingleton<ISensitiveTermRuleSetProvider>(
            new StaticProvider(SensitiveTermRuleSet.FromRules([ActiveRule])));

        var app = builder.Build();
        app.UseMiddleware<OperLogMiddleware>();
        app.UseMudAdminSensitiveTerms();
        app.MapPost("/sensitive-split/echo", (HttpContext context) =>
                {
                    context.Response.ContentType = "application/json; charset=utf-8";
                    return Results.Text("{\"projectName\":\"通信工程一期\"}", "application/json; charset=utf-8");
                })
            .WithMetadata(new OperLogAttribute("敏感词管道测试") { Action = "回显" });
        await app.StartAsync();

        try
        {
            var client = app.GetTestClient();
            using (var response = await client.PostAsync("/sensitive-split/echo",
                       new StringContent("{\"projectName\":\"#TXGC#\"}", Encoding.UTF8, "application/json")))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var body = await response.Content.ReadAsStringAsync();
                using var document = JsonDocument.Parse(body);
                Assert.Equal("#TXGC#一期",
                    document.RootElement.GetProperty("projectName").GetString());
            }

            var success = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
            Assert.Equal(0, success.Status);
            Assert.Contains("#TXGC#", success.JsonResult ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain("通信工程", success.JsonResult ?? string.Empty, StringComparison.Ordinal);
            Assert.Contains("#TXGC#", success.OperParam ?? string.Empty, StringComparison.Ordinal);

            publisher.Events.Clear();
            using (var response = await client.PostAsync("/sensitive-split/echo",
                       new StringContent("{\"projectName\":\"通信工程\"}", Encoding.UTF8, "application/json")))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var body = await response.Content.ReadAsStringAsync();
                Assert.Contains("400", body, StringComparison.Ordinal);
            }

            var rejected = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
            Assert.Equal(1, rejected.Status);
            Assert.Equal("请求包含受保护的敏感内容，已拒绝", rejected.ErrorMsg);
            Assert.Null(rejected.OperParam);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static SensitiveTermRequestRewriter NewRequestRewriter()
        => new(NullLogger<SensitiveTermRequestRewriter>.Instance);

    private static SensitiveTermResponseRewriter NewResponseRewriter()
        => new(NullLogger<SensitiveTermResponseRewriter>.Instance);

    private static DefaultHttpContext NewContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/demo";
        context.Response.Body = new MemoryStream();
        context.Response.ContentType = "application/json; charset=utf-8";
        return context;
    }

    private static void SetJsonBody(HttpRequest request, string json)
    {
        request.Method = HttpMethods.Put;
        request.ContentType = "application/json; charset=utf-8";
        SetBody(request, json);
    }

    private static void SetBody(HttpRequest request, string text, bool withContentLength = true)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        request.Body = new MemoryStream(bytes);
        request.ContentLength = withContentLength ? bytes.Length : null;
    }

    private static string JsonPayloadOfSize(int totalBytes, string term = "通信工程")
    {
        const string prefix = "{\"value\":\"";
        const string suffix = "\"}";
        var termBytes = Encoding.UTF8.GetByteCount(term);
        var padding = totalBytes - Encoding.UTF8.GetByteCount(prefix) - termBytes - Encoding.UTF8.GetByteCount(suffix);
        Assert.True(padding >= 0);
        var payload = prefix + term + new string('x', padding) + suffix;
        Assert.Equal(totalBytes, Encoding.UTF8.GetByteCount(payload));
        return payload;
    }

    private static string JsonPaddingOfSize(int totalBytes)
    {
        const string prefix = "{\"value\":\"";
        const string suffix = "\"}";
        var padding = totalBytes - Encoding.UTF8.GetByteCount(prefix) - Encoding.UTF8.GetByteCount(suffix);
        Assert.True(padding >= 0);
        var payload = prefix + new string('x', padding) + suffix;
        Assert.Equal(totalBytes, Encoding.UTF8.GetByteCount(payload));
        return payload;
    }

    private static async Task<string> ReadResponseAsync(HttpContext context)
    {
        var stream = (MemoryStream)context.Response.Body;
        stream.Position = 0;
        return await new StreamReader(stream, Encoding.UTF8, leaveOpen: true).ReadToEndAsync();
    }

    private sealed class ThrowingTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException("无附加条件规则不应读取时钟");
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StaticProvider(SensitiveTermRuleSet ruleSet) : ISensitiveTermRuleSetProvider
    {
        public ValueTask<SensitiveTermRuleSet> GetAsync(CancellationToken ct = default)
            => ValueTask.FromResult(ruleSet);
    }

    private sealed class FakePublisher : IPublisher
    {
        public List<object> Events { get; } = [];

        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
        {
            if (notification is not null)
            {
                Events.Add(notification);
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
        {
            Events.Add(notification);
            return ValueTask.CompletedTask;
        }
    }

    private sealed record FakeClientInfo(string? Ip, string? Browser, string? Os) : IClientInfo;

    private sealed class FakeCurrentUser(LoginUser? user) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = user;
    }
}
