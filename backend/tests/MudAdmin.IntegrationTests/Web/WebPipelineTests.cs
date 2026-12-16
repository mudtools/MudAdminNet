using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Middleware;
using MudAdmin.Api.Pipeline;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.RateLimiting;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 请求管道横切能力测试（docs/需求说明-01-系统基础设施.md 第 3/4/7/8/11/13 级）：
/// XSS 清洗、限流分区与拦截、clientid + sys_client 策略、CORS/压缩/本地化注册。
/// </summary>
[Trait("Category", "Component")]
public class WebPipelineTests
{
    // 测试替身

    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FakeClientInfo(string? ip) : IClientInfo
    {
        public string? Ip { get; } = ip;

        public string? Browser => null;

        public string? Os => null;
    }

    private sealed class FakeCurrentUser(long? userId) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = userId is null ? null : new LoginUser { UserId = userId.Value };
    }

    private sealed class FakeRateLimiter(bool allowed) : IRateLimiter
    {
        public List<string> Keys { get; } = [];

        public List<int> Limits { get; } = [];

        public Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default)
        {
            Keys.Add(key);
            Limits.Add(limit);
            return Task.FromResult(allowed);
        }
    }

    /// <summary>按调用顺序返回结果的限流器：验证多条叠加时的评估顺序与短路。</summary>
    private sealed class FakeSequenceRateLimiter(IEnumerable<bool> results) : IRateLimiter
    {
        private readonly Queue<bool> _results = new(results);

        public List<string> Keys { get; } = [];

        public Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default)
        {
            Keys.Add(key);
            var allowed = _results.Count > 0 && _results.Dequeue();
            return Task.FromResult(allowed);
        }
    }

    private sealed class FakeClientPolicyReader(ClientPolicy? policy) : IClientPolicyReader
    {
        public Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
            => Task.FromResult(policy);
    }

    // XSS

    private static DefaultHttpContext JsonContext(string json, bool skipXss = false)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/system/notice";
        context.Request.ContentType = "application/json; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(json);
        context.Request.ContentLength = bytes.Length;
        context.Request.Body = new MemoryStream(bytes);
        context.Response.Body = new MemoryStream();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(skipXss
                ? new object[] { new SkipXssAttribute() }
                : Array.Empty<object>()),
            "xss-test"));
        return context;
    }

    private static XssMiddleware BuildXss() => new(_ => Task.CompletedTask, NullLogger<XssMiddleware>.Instance);

    [Fact]
    public async Task Xss应剥离脚本标签且保持JSON可解析()
    {
        var context = JsonContext("""{"noticeTitle":"<script>alert(1)</script>公告","content":"<b>粗体</b>正文"}""");
        var options = new FakeOptionsMonitor<XssOptions>(new XssOptions());

        await BuildXss().InvokeAsync(context, options, TimeProvider.System);

        context.Request.Body.Position = 0;
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();
        using var doc = JsonDocument.Parse(body);
        // 与源端 HTMLFilter 一致：剥离标签保留文本（脚本正文不会被执行，但不会被静默丢弃）
        Assert.Equal("alert(1)公告", doc.RootElement.GetProperty("noticeTitle").GetString());
        Assert.Equal("粗体正文", doc.RootElement.GetProperty("content").GetString());
        Assert.Equal(Encoding.UTF8.GetByteCount(body), context.Request.ContentLength);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("data:text/html;base64,PHNjcmlwdD4=")]
    public async Task Xss应清洗JSON中的危险协议(string value)
    {
        var context = JsonContext(JsonSerializer.Serialize(new { content = value }));

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        using var doc = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync());
        Assert.Equal(string.Empty, doc.RootElement.GetProperty("content").GetString());
    }

    [Fact]
    public async Task Xss应清洗短Unicode转义的控制字符()
    {
        const string json = """{"content":"\b\f"}""";
        var context = JsonContext(json);

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        using var doc = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync());
        Assert.Equal(string.Empty, doc.RootElement.GetProperty("content").GetString());
    }

    [Fact]
    public async Task Xss应清洗Unicode转义后的危险内容()
    {
        const string json = """{"noticeTitle":"\u003cscript\u003ealert(1)\u003c/script\u003e公告","content":"\u006aavascript:alert(2)"}""";
        var context = JsonContext(json);

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        using var doc = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync());
        Assert.Equal("alert(1)公告", doc.RootElement.GetProperty("noticeTitle").GetString());
        Assert.Equal(string.Empty, doc.RootElement.GetProperty("content").GetString());
    }

    [Theory]
    [InlineData("""{"content":"<script>alert(1)</script>"} trailing""")]
    [InlineData("""{"content":"<b>first</b>"}{"content":"second"}""")]
    public async Task Xss遇到多个根值或尾随内容的非法JSON应保持原报文(string json)
    {
        var context = JsonContext(json);

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        Assert.Equal(json, await new StreamReader(context.Request.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task Xss重写时应保留数字字面量()
    {
        const string json = """{"integer":12345678901234567890,"decimal":1.2300,"exponent":1e+30,"content":"<b>正文</b>"}""";
        var context = JsonContext(json);

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        using var doc = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync());
        Assert.Equal("12345678901234567890", doc.RootElement.GetProperty("integer").GetRawText());
        Assert.Equal("1.2300", doc.RootElement.GetProperty("decimal").GetRawText());
        Assert.Equal("1e+30", doc.RootElement.GetProperty("exponent").GetRawText());
        Assert.Equal("正文", doc.RootElement.GetProperty("content").GetString());
    }

    [Fact]
    public async Task Xss干净JSON应保持原始报文()
    {
        const string json = """{"noticeTitle":"\u4e2d\u6587","content":"normal text"}""";
        var context = JsonContext(json);

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        Assert.Equal(json, await new StreamReader(context.Request.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task 长度未知的分块JSON也应清洗()
    {
        var context = JsonContext("""{"noticeTitle":"<script>alert(1)</script>公告"}""");
        context.Request.ContentLength = null; // 模拟 Transfer-Encoding: chunked

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        using var doc = JsonDocument.Parse(
            await new StreamReader(context.Request.Body).ReadToEndAsync());
        Assert.Equal("alert(1)公告", doc.RootElement.GetProperty("noticeTitle").GetString());
    }

    [Fact]
    public async Task Xss应递归清洗嵌套数组()
    {
        var context = JsonContext("""{"rows":[{"name":"<iframe src=x></iframe>甲"},{"name":"乙"}]}""");
        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        using var doc = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync());
        Assert.Equal("甲", doc.RootElement.GetProperty("rows")[0].GetProperty("name").GetString());
        Assert.Equal("乙", doc.RootElement.GetProperty("rows")[1].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Xss标注SkipXss的端点不应改写报文()
    {
        const string json = """{"noticeTitle":"<script>alert(1)</script>"}""";
        var context = JsonContext(json, skipXss: true);
        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        context.Request.Body.Position = 0;
        var body = await new StreamReader(context.Request.Body).ReadToEndAsync();
        Assert.Equal(json, body);
    }

    [Fact]
    public async Task Xss应清洗Query参数()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.QueryString = new QueryString("?q=%3Cscript%3Ealert(1)%3C/script%3Eabc");
        context.Response.Body = new MemoryStream();

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(new XssOptions()), TimeProvider.System);

        var sanitized = context.Request.Query["q"].ToString();
        Assert.DoesNotContain("<", sanitized, StringComparison.Ordinal);
        Assert.EndsWith("abc", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// 路径豁免收窄（S4）：SSE 端点改由 [SkipXss] 端点声明豁免，
    /// 不再用 <c>/resource/message</c> 前缀把消息盒子等普通端点一并豁免。
    /// </summary>
    [Theory]
    [InlineData("/resource/message", true)]
    [InlineData("/resource/message/box", true)]
    [InlineData("/resource/oss/download", false)]
    public async Task Xss路径豁免只覆盖显式列举的路径(string path, bool expectSanitized)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = path;
        context.Request.QueryString = new QueryString("?q=%3Cscript%3Ealert(1)%3C/script%3Eabc");
        context.Response.Body = new MemoryStream();
        var options = new XssOptions { ExcludePaths = ["/resource/oss/download"] };

        await BuildXss().InvokeAsync(context, new FakeOptionsMonitor<XssOptions>(options), TimeProvider.System);

        var sanitized = context.Request.Query["q"].ToString();
        if (expectSanitized)
        {
            Assert.DoesNotContain("<", sanitized, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("<", sanitized, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("<script>alert(1)</script>", "alert(1)")]
    [InlineData("<b>粗体</b>", "粗体")]
    [InlineData("javascript:alert(1)", "")]
    [InlineData("正常文本 & 符号", "正常文本 & 符号")]
    public void Html清洗语义应为剥离而不是转义(string input, string expected)
        => Assert.Equal(expected, HtmlSanitizer.Clean(input));

    // 限流

    private static RateLimitMiddleware BuildRateLimit() =>
        new(_ => Task.CompletedTask, NullLogger<RateLimitMiddleware>.Instance);

    private static DefaultHttpContext LimitContext(RateLimitAttribute? attribute, string path = "/auth/code")
        => LimitContext(attribute is null ? [] : [attribute], null, path);

    private static DefaultHttpContext LimitContext(IReadOnlyList<RateLimitAttribute> attributes,
        RequestDelegate? next = null, string path = "/auth/code")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        if (attributes.Count > 0)
        {
            context.SetEndpoint(new Endpoint(next ?? (_ => Task.CompletedTask),
                new EndpointMetadataCollection(attributes), "rate-test"));
        }
        return context;
    }

    [Fact]
    public async Task 限流超限应返回业务错误体()
    {
        var context = LimitContext(new RateLimitAttribute(count: 1, seconds: 60) { Message = "太快了" });
        var middleware = BuildRateLimit();

        await middleware.InvokeAsync(context, new FakeRateLimiter(false), new FakeCurrentUser(null),
            new FakeClientInfo("1.2.3.4"), new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions()));

        context.Response.Body.Position = 0;
        var payload = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Contains("太快了", payload);
        Assert.Contains("500", payload);
    }

    [Fact]
    public async Task 限流按IP分区且未标注端点直通()
    {
        var limiter = new FakeRateLimiter(true);
        var middleware = BuildRateLimit();

        await middleware.InvokeAsync(LimitContext(new RateLimitAttribute(5, 60) { Partition = RateLimitPartition.Ip }),
            limiter, new FakeCurrentUser(7), new FakeClientInfo("10.0.0.9"),
            new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions()));
        await middleware.InvokeAsync(LimitContext(attribute: null), limiter, new FakeCurrentUser(7),
            new FakeClientInfo("10.0.0.9"), new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions()));

        Assert.Single(limiter.Keys);
        Assert.Contains("10.0.0.9", limiter.Keys[0]);
        Assert.Contains("/auth/code", limiter.Keys[0]);
    }

    [Fact]
    public async Task 同一端点叠加多条限流应各自独立计数()
    {
        var limiter = new FakeRateLimiter(true);

        await BuildRateLimit().InvokeAsync(LimitContext(
        [
            new RateLimitAttribute(20, 60) { Partition = RateLimitPartition.User },
            new RateLimitAttribute(200, 60) { Partition = RateLimitPartition.Cluster }
        ]), limiter, new FakeCurrentUser(7), new FakeClientInfo("10.0.0.9"),
            new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions()));

        Assert.Equal(2, limiter.Keys.Count);
        Assert.Contains(limiter.Keys, key => key.Contains('7'));
        Assert.Contains(limiter.Keys, key => key.EndsWith(":cluster", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 叠加限流任一拒绝即拦截且不执行后续()
    {
        // 首个维度即拒绝：后续维度不应再计数，端点也不应执行
        var limiter = new FakeSequenceRateLimiter([false, true]);
        var executed = false;
        var context = LimitContext(
        [
            new RateLimitAttribute(20, 60) { Partition = RateLimitPartition.User, Message = "用户维度太快" },
            new RateLimitAttribute(200, 60) { Partition = RateLimitPartition.Ip, Message = "IP 维度太快" }
        ], _ =>
        {
            executed = true;
            return Task.CompletedTask;
        });

        await BuildRateLimit().InvokeAsync(context, limiter, new FakeCurrentUser(7),
            new FakeClientInfo("10.0.0.9"), new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions()));

        Assert.False(executed);
        Assert.Single(limiter.Keys);
        Assert.Contains("7", limiter.Keys[0], StringComparison.Ordinal);
        context.Response.Body.Position = 0;
        var payload = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Contains("用户维度太快", payload);
        Assert.DoesNotContain("IP 维度太快", payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 限流关闭时不应调用限流器()
    {
        var limiter = new FakeRateLimiter(false);

        await BuildRateLimit().InvokeAsync(LimitContext(new RateLimitAttribute(1, 60)),
            limiter, new FakeCurrentUser(1), new FakeClientInfo("1.1.1.1"),
            new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions { Enabled = false }));

        Assert.Empty(limiter.Keys);
    }

    [Fact]
    public async Task 限流缩放应按百分比调整阈值()
    {
        var limiter = new FakeRateLimiter(true);

        await BuildRateLimit().InvokeAsync(LimitContext(new RateLimitAttribute(10, 60)),
            limiter, new FakeCurrentUser(1), new FakeClientInfo("1.1.1.1"),
            new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions { ScalePercent = 50 }));

        Assert.Equal(5, Assert.Single(limiter.Limits));
    }

    [Fact]
    public async Task 限流缩放放大一倍应按百分比调整阈值()
    {
        var limiter = new FakeRateLimiter(true);

        await BuildRateLimit().InvokeAsync(LimitContext(new RateLimitAttribute(10, 60)),
            limiter, new FakeCurrentUser(1), new FakeClientInfo("1.1.1.1"),
            new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions { ScalePercent = 200 }));

        Assert.Equal(20, Assert.Single(limiter.Limits));
    }

    [Fact]
    public async Task 超过清洗上限的报文应原样透传()
    {
        var context = JsonContext("{\"content\":\"<script>alert(1)</script>\"}");

        await BuildXss().InvokeAsync(context,
            new FakeOptionsMonitor<XssOptions>(new XssOptions { MaxBodyBytes = 10 }), TimeProvider.System);

        context.Request.Body.Position = 0;
        var body = await new StreamReader(context.Request.Body).ReadToEndAsync();
        Assert.Contains("<script>", body, StringComparison.Ordinal);
    }

    // clientid

    private static DefaultHttpContext AuthedContext(string? headerClientId, string path = "/system/user/list")
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(TokenConstants.ClientIdClaim, "client-a")], "test"));
        if (headerClientId is not null)
        {
            context.Request.Headers[TokenConstants.ClientId] = headerClientId;
        }
        return context;
    }

    private static ClientIdCheckMiddleware BuildClientId() =>
        new(_ => Task.CompletedTask, NullLogger<ClientIdCheckMiddleware>.Instance,
            Microsoft.Extensions.Options.Options.Create(new MudAdmin.Api.Pipeline.ClientCheckOptions()));

    /// <summary>策略读取器在中间件内部按需从请求容器解析（避免匿名请求构建数据库服务）</summary>
    private static HttpContext WithPolicyReader(HttpContext context, IClientPolicyReader reader)
    {
        context.RequestServices = new ServiceCollection().AddSingleton(reader).BuildServiceProvider();
        return context;
    }

    [Fact]
    public async Task ClientId不一致应拒绝()
    {
        var context = AuthedContext("client-b");
        await BuildClientId().InvokeAsync(WithPolicyReader(context, new FakeClientPolicyReader(null)),
            new FakeClientInfo("1.1.1.1"));

        context.Response.Body.Position = 0;
        var payload = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Contains("客户端id无效", payload);
        Assert.Contains("403", payload);
    }

    [Fact]
    public async Task 客户端IP不在白名单应拒绝()
    {
        var policy = new ClientPolicy("client-a", true, ["/**"], ["192.168.1.0/24"]);
        var context = AuthedContext("client-a");
        await BuildClientId().InvokeAsync(WithPolicyReader(context, new FakeClientPolicyReader(policy)),
            new FakeClientInfo("10.0.0.1"));

        context.Response.Body.Position = 0;
        Assert.Contains("IP不在白名单", await new StreamReader(context.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task 访问路径超出accessPath应拒绝()
    {
        var calls = 0;
        var middleware = new ClientIdCheckMiddleware(_ =>
        {
            calls++;
            return Task.CompletedTask;
        }, NullLogger<ClientIdCheckMiddleware>.Instance,
            Microsoft.Extensions.Options.Options.Create(new MudAdmin.Api.Pipeline.ClientCheckOptions()));
        var policy = new ClientPolicy("client-a", true, ["/auth/**"], []);
        var context = AuthedContext("client-a");
        await middleware.InvokeAsync(WithPolicyReader(context, new FakeClientPolicyReader(policy)),
            new FakeClientInfo("10.0.0.1"));

        context.Response.Body.Position = 0;
        Assert.Contains("无该接口访问权限", await new StreamReader(context.Response.Body).ReadToEndAsync());
        // 拒绝后必须短路，不能再执行下游端点（否则会二次写响应）
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task 停用客户端应拒绝()
    {
        var policy = new ClientPolicy("client-a", false, ["/**"], []);
        var context = AuthedContext("client-a");
        await BuildClientId().InvokeAsync(WithPolicyReader(context, new FakeClientPolicyReader(policy)),
            new FakeClientInfo("10.0.0.1"));

        context.Response.Body.Position = 0;
        Assert.Contains("客户端已停用", await new StreamReader(context.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task 策略通过时应放行()
    {
        var calls = 0;
        var middleware = new ClientIdCheckMiddleware(_ =>
        {
            calls++;
            return Task.CompletedTask;
        }, NullLogger<ClientIdCheckMiddleware>.Instance,
            Microsoft.Extensions.Options.Options.Create(new MudAdmin.Api.Pipeline.ClientCheckOptions()));
        var policy = new ClientPolicy("client-a", true, ["/**"], ["10.0.0.0/8"]);

        await middleware.InvokeAsync(WithPolicyReader(AuthedContext("client-a"), new FakeClientPolicyReader(policy)),
            new FakeClientInfo("10.1.2.3"));

        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("/**", "/anything", true)]
    [InlineData("/auth/**", "/auth/login", true)]
    [InlineData("/auth/**", "/authx/login", false)]
    [InlineData("/system/*", "/system/user/list", true)]
    [InlineData("/workflow/task/getBackTaskNode/*/*", "/workflow/task/getBackTaskNode/123/apply", true)]
    [InlineData("/workflow/task/getBackTaskNode/*/*", "/workflow/task/getBackTaskNode/123/apply/extra", false)]
    [InlineData("/workflow/task/getBackTaskNode/*/*", "/workflow/task/getBackTaskNode/123", false)]
    [InlineData("/files/*.json", "/files/report.json", true)]
    [InlineData("/files/*.json", "/files/report.json/more", false)]
    [InlineData("/system/user", "/system/user", true)]
    [InlineData("/system/user", "/system/user/1", false)]
    public void 路径规则匹配(string rule, string path, bool expected)
        => Assert.Equal(expected, ClientPolicyMatcher.MatchPath(rule, path));

    [Theory]
    [InlineData("192.168.1.0/24", "192.168.1.9", true)]
    [InlineData("192.168.1.0/24", "192.168.2.9", false)]
    [InlineData("10.*", "10.1.2.3", true)]
    [InlineData("10.*", "11.1.2.3", false)]
    [InlineData("1.2.3.4", "1.2.3.4", true)]
    public void IP白名单匹配(string rule, string ip, bool expected)
        => Assert.Equal(expected, ClientPolicyMatcher.MatchIp(rule, ip));

    // 压缩 / CORS / 本地化 注册

    [Fact]
    public async Task 管道服务注册应可用()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:Enabled"] = "true",
                ["Cors:AllowAnyOrigin"] = "true",
                ["Localization:DefaultCulture"] = "zh-CN",
                ["Localization:SupportedCultures:0"] = "zh-CN",
                ["Localization:SupportedCultures:1"] = "en-US",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminWebPipeline(configuration);
        await using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<IResponseCompressionProvider>());
        Assert.NotNull(provider.GetRequiredService<ICorsService>());
        var policyProvider = provider.GetRequiredService<ICorsPolicyProvider>();
        Assert.NotNull(policyProvider);

        var corsPolicy = await policyProvider.GetPolicyAsync(new DefaultHttpContext(),
            MudAdmin.SharedKernel.Options.CorsOptions.PolicyName);
        Assert.NotNull(corsPolicy);
        Assert.True(corsPolicy!.AllowAnyOrigin || corsPolicy.IsOriginAllowed("https://any.example"));

        var localization = provider.GetRequiredService<IOptions<RequestLocalizationOptions>>().Value;
        Assert.Equal("zh-CN", localization.DefaultRequestCulture.Culture.Name);
        Assert.Contains(localization.SupportedCultures!, c => c.Name == "en-US");

        var gzip = provider.GetRequiredService<IOptions<GzipCompressionProviderOptions>>().Value;
        Assert.Equal(CompressionLevel.Fastest, gzip.Level);
    }
}
