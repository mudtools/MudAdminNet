using System.Net;
using System.Security.Claims;

using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.RateLimiting;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.OperLog;
using MudAdmin.Api.Pipeline;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 早期拒绝落操作日志测试：以 OperLogMiddleware 包裹真实 ClientIdCheck/RateLimit/RepeatSubmit 中间件，
/// 断言策略拒绝、限流拒绝、重复提交拒绝都产出 status=1 且 errorMsg 为拒绝消息。
/// </summary>
[Trait("Category", "Component")]
public class OperLogEarlyRejectionTests
{
    private const string ClientId = "client-1";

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

    private sealed class FakeClientInfo : IClientInfo
    {
        public string? Ip => "10.0.0.1";
        public string? Browser => "Edge";
        public string? Os => "Windows";
    }

    private sealed class FakeCurrentUser(LoginUser? user) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = user;
    }

    private sealed class FakeClientPolicyReader(ClientPolicy? policy) : IClientPolicyReader
    {
        public Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
            => Task.FromResult(policy);
    }

    private sealed class FakeRateLimiter(bool allowed) : IRateLimiter
    {
        public Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default)
            => Task.FromResult(allowed);
    }

    private sealed class FakeCacheStore(bool acquired) : ICacheStore
    {
        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.FromResult(acquired);

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> RemoveAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable OnChange(Action<T, string?> listener) => new NoopDisposable();

        private sealed class NoopDisposable : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private static async Task<(HttpResponseMessage Response, FakePublisher Publisher)> PostAsync(
        string path,
        ClientPolicy? policy = null,
        bool allowRate = true,
        bool allowCache = true,
        bool anonymous = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var publisher = new FakePublisher();
        var user = new LoginUser
        {
            UserId = 1,
            Username = "admin",
            ClientKey = "mud-admin-2026",
            DeviceType = "pc"
        };

        builder.Services.AddSingleton<IPublisher>(publisher);
        builder.Services.AddSingleton<IOperLogDispatcher>(new TestOperLogDispatcher(publisher));
        builder.Services.AddSingleton<ICurrentUser>(new FakeCurrentUser(user));
        builder.Services.AddSingleton<IClientInfo>(new FakeClientInfo());
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IClientPolicyReader>(new FakeClientPolicyReader(policy));
        builder.Services.AddSingleton<IRateLimiter>(new FakeRateLimiter(allowRate));
        builder.Services.AddSingleton<ICacheStore>(new FakeCacheStore(allowCache));
        builder.Services.AddSingleton<IOptions<ClientCheckOptions>>(Options.Create(new ClientCheckOptions()));
        builder.Services.AddSingleton<IOptionsMonitor<RateLimitOptions>>(
            new FakeOptionsMonitor<RateLimitOptions>(new RateLimitOptions()));
        builder.Services.AddControllers().AddApplicationPart(typeof(OperLogEarlyRejectionTests).Assembly);

        var app = builder.Build();
        app.UseRouting();
        app.UseMiddleware<OperLogMiddleware>();
        // 模拟认证结果交接：真实管道中由 UseAuthentication 在本中间件下游完成 Items 写入与 Claims 赋值
        app.Use(async (context, next) =>
        {
            if (!anonymous)
            {
                context.Items[TokenConstants.LoginUserKey] = user;
                context.User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(TokenConstants.ClientIdClaim, ClientId)], "Test"));
            }
            await next();
        });
        app.UseMiddleware<ClientIdCheckMiddleware>();
        app.UseMiddleware<RateLimitMiddleware>();
        app.UseMiddleware<RepeatSubmitMiddleware>();
        app.MapControllers();
        await app.StartAsync();

        var client = app.GetTestClient();
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        if (!anonymous)
        {
            request.Headers.Add(TokenConstants.ClientId, ClientId);
        }

        var response = await client.SendAsync(request);
        await app.StopAsync();
        return (response, publisher);
    }

    [Fact]
    public async Task 客户端停用拒绝应记失败()
    {
        var policy = new ClientPolicy(ClientId, false, [], []);
        var (response, publisher) = await PostAsync("/early-reject/client", policy);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("客户端已停用，请联系管理员", evt.ErrorMsg);
        Assert.Equal("admin", evt.OperName);
        Assert.Equal("mud-admin-2026", evt.ClientKey);
    }

    [Fact]
    public async Task 客户端域不匹配拒绝应记失败()
    {
        var policy = new ClientPolicy(ClientId, true, [], []) { Domain = "biz" };
        var (response, publisher) = await PostAsync("/early-reject/client", policy);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("非法请求，客户端域或设备类型不允许访问该接口", evt.ErrorMsg);
    }

    [Fact]
    public async Task 限流拒绝应记失败()
    {
        var policy = new ClientPolicy(ClientId, true, [], []);
        var (response, publisher) = await PostAsync("/early-reject/rate-limit", policy, allowRate: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("访问过于频繁，请稍候再试", evt.ErrorMsg);
    }

    [Fact]
    public async Task 重复提交拒绝应记失败()
    {
        var policy = new ClientPolicy(ClientId, true, [], []);
        var (response, publisher) = await PostAsync("/early-reject/repeat-submit", policy, allowCache: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("不允许重复提交，请稍候再试", evt.ErrorMsg);
        Assert.Equal("admin", evt.OperName);
    }
}

/// <summary>早期拒绝测试控制器（无构造依赖）</summary>
[ApiController]
[Route("early-reject")]
public sealed class EarlyRejectController : ControllerBase
{
    [HttpPost("client")]
    [OperLog("早期拒绝", BusinessType.Insert, Action = "客户端策略拒绝")]
    public IActionResult Client() => Ok(R.Ok());

    [HttpPost("rate-limit")]
    [OperLog("早期拒绝", BusinessType.Insert, Action = "限流拒绝")]
    [RateLimit(1, 60, Message = "访问过于频繁，请稍候再试")]
    public IActionResult RateLimit() => Ok(R.Ok());

    [HttpPost("repeat-submit")]
    [OperLog("早期拒绝", BusinessType.Insert, Action = "重复提交拒绝")]
    [RepeatSubmit(IntervalSeconds = 5, Message = "不允许重复提交，请稍候再试")]
    public IActionResult RepeatSubmit() => Ok(R.Ok());
}
