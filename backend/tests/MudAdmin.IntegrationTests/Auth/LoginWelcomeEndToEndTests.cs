using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Controllers.Push;
using MudAdmin.Api.Push;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Auth;

/// <summary>
/// 登录欢迎消息端到端（离线，不连 Redis / 不起 HTTP 宿主）：
/// 直接驱动真实 <see cref="SseController"/> + <see cref="SseSessionManager"/> + <see cref="LoginWelcomeNotifier"/>，
/// 用假主题总线回环（发布即回分发到本地会话），验证 docs/需求说明-01-系统基础设施.md 的三条硬语义：
/// ① 登录后首次建连收到且仅收到一条欢迎帧（无 <c>id:</c> 行，因为不落库）；
/// ② 刷新页面（票据已被消费）建连成功但无业务帧；
/// ③ 关闭推送时端点在建连前拒绝，票据不被消费（只能自然过期）。
/// </summary>
[Trait("Category", "Component")]
public class LoginWelcomeEndToEndTests
{
    private const long UserId = 1;
    private static readonly string TicketKey = CacheConstants.WelcomeTicket("mud-admin-2026", UserId);
    private const string ExpectedMessage = "晚上好，欢迎登录 MudAdmin.net";

    /// <summary>固定时刻：UTC 15:00 = 东八区 23:00（验证按展示时区取时段）</summary>
    private static readonly DateTimeOffset FixedUtc = new(2026, 1, 2, 15, 0, 0, TimeSpan.Zero);

    /// <summary>假主题总线：记录发布负载，并在发布时回环给本地订阅者（等价真实 Redis 的本节点回送）</summary>
    private sealed class FakeBus : IPubSubBus
    {
        public List<(string Channel, string Payload)> Published { get; } = [];

        public Dictionary<string, Func<string, CancellationToken, Task>> Handlers { get; } = [];

        public async Task PublishAsync(string channel, string payload, CancellationToken ct = default)
        {
            Published.Add((channel, payload));
            if (Handlers.TryGetValue(channel, out var handler))
            {
                await handler(payload, ct);
            }
        }

        public Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
            CancellationToken ct = default)
        {
            Handlers[channel] = handler;
            return Task.CompletedTask;
        }
    }

    /// <summary>最小缓存实现：只需 GETDEL / GET / SET / EXISTS 语义</summary>
    private sealed class TicketCache : ICacheStore
    {
        private readonly Dictionary<string, object?> _store = new(StringComparer.Ordinal);

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
            => Task.FromResult(_store.TryGetValue(key, out var value) ? (T?)value : default);

        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default)
        {
            var value = _store.TryGetValue(key, out var v) ? (T?)v : default;
            _store.Remove(key);
            return Task.FromResult(value);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            _store[key] = value;
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
            => Task.FromResult(_store.ContainsKey(key));

        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default) => throw new NotSupportedException();

        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default) => throw new NotSupportedException();

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default) => throw new NotSupportedException();

        public Task<bool> RemoveAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();

        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    /// <summary>当前用户桩：只提供 <see cref="ICurrentUser.LoginUser"/>，UserId/ClientId 走接口默认实现</summary>
    private sealed class StubCurrentUser(long? userId, string? clientId) : ICurrentUser
    {
        public LoginUser? LoginUser => userId is null
            ? null
            : new LoginUser
            {
                UserId = userId, ClientId = clientId, UserType = "sys_user", Username = "tester"
            };
    }

    private static SseSessionManager CreateManager(FakeBus bus, PushOptions? options = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<ITokenService>());
        var scopeFactory = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(FixedUtc);

        return new SseSessionManager(bus, Options.Create(options ?? new PushOptions()),
            Options.Create(new RedisOptions { Configuration = "127.0.0.1:6379" }),
            scopeFactory, clock, NullLogger<SseSessionManager>.Instance);
    }

    private static (SseController Controller, MemoryStream Body, CancellationTokenSource Cts) CreateController(
        SseSessionManager manager, ICacheStore cache, long? userId = UserId,
        string? clientId = "mud-admin-2026")
    {
        var body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        context.Request.Headers.Authorization = "Bearer t1";

        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(FixedUtc);

        var notifier = new LoginWelcomeNotifier(cache, manager,
            Options.Create(new DisplayOptions { TimeZone = "Asia/Shanghai" }), clock,
            NullLogger<LoginWelcomeNotifier>.Instance);

        var controller = new SseController(manager, notifier, new StubCurrentUser(userId, clientId), clock)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
        return (controller, body, new CancellationTokenSource());
    }

    private static string ReadBody(MemoryStream body)
    {
        try
        {
            return Encoding.UTF8.GetString(body.ToArray());
        }
        catch (ObjectDisposedException)
        {
            return string.Empty;
        }
    }

    /// <summary>取首个业务帧的 data 负载（服务端 JSON 用默认转义，故断言一律反序列化后再比对）</summary>
    private static JsonElement FirstPayload(string body)
    {
        const string marker = "data: ";
        var start = body.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"未找到业务帧 data：{body}");
        start += marker.Length;
        var end = body.IndexOf("\n\n", start, StringComparison.Ordinal);
        var json = end > start ? body[start..end] : body[start..];
        return JsonElement.Parse(json);
    }

    private static async Task WaitForAsync(Func<bool> condition, string description)
    {
        var deadline = Environment.TickCount64 + 3000;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                throw new TimeoutException($"等待超时：{description}");
            }

            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task 登录后首次建连应收到且仅收到一条欢迎消息()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);

        var cache = new TicketCache();
        await cache.SetAsync(TicketKey, "1", TimeSpan.FromMinutes(2));

        var (controller, body, cts) = CreateController(manager, cache);
        var connect = controller.Connect("c1", cts.Token);

        await WaitForAsync(() => ReadBody(body).Contains("event: message", StringComparison.Ordinal), "欢迎帧写出");

        cts.Cancel();
        await connect;
        await manager.StopAsync(CancellationToken.None);

        var text = ReadBody(body);
        Assert.Contains(": connected", text, StringComparison.Ordinal);
        // 不落库：帧头不得出现 id:（前端据此生成本地 id 去重）
        Assert.DoesNotContain("id: ", text, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(text, "event: message"));

        var payload = FirstPayload(text);
        Assert.Equal(PushType.Message, payload.GetProperty("type").GetString());
        Assert.Equal(PushSource.Backend, payload.GetProperty("source").GetString());
        Assert.False(payload.TryGetProperty("messageId", out _));
        Assert.Equal(ExpectedMessage, payload.GetProperty("message").GetString());

        // 跨节点语义：经 global:message 主题广播，目标只有登录者本人
        var published = Assert.Single(bus.Published);
        Assert.Equal("global:message", published.Channel);
        using var publishedDoc = JsonDocument.Parse(published.Payload);
        var userIds = publishedDoc.RootElement.GetProperty("userIds");
        Assert.Equal(1, userIds.GetArrayLength());
        Assert.Equal(UserId, userIds[0].GetInt64());
        Assert.Equal(ExpectedMessage,
            publishedDoc.RootElement.GetProperty("payload").GetProperty("message").GetString());

        // 票据已被一次性消费
        Assert.False(await cache.ExistsAsync(TicketKey));
    }

    [Fact]
    public async Task 刷新页面二次建连不得重复推送()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);

        var cache = new TicketCache();
        await cache.SetAsync(TicketKey, "1", TimeSpan.FromMinutes(2));

        // 第一次建连消费票据
        var (first, firstBody, firstCts) = CreateController(manager, cache);
        var firstConnect = first.Connect("c1", firstCts.Token);
        await WaitForAsync(() => ReadBody(firstBody).Contains("event: message", StringComparison.Ordinal), "首帧写出");
        firstCts.Cancel();
        await firstConnect;

        // 刷新页面：新连接、新 connectionId，无票据 → 建连成功但无业务帧
        var (second, secondBody, secondCts) = CreateController(manager, cache);
        var secondConnect = second.Connect("c2", secondCts.Token);
        await WaitForAsync(() => ReadBody(secondBody).Contains(": connected", StringComparison.Ordinal), "二次建连");
        secondCts.Cancel();
        await secondConnect;
        await manager.StopAsync(CancellationToken.None);

        Assert.DoesNotContain("event: message", ReadBody(secondBody), StringComparison.Ordinal);
        Assert.Single(bus.Published);
    }

    [Fact]
    public async Task 关闭推送时端点拒绝建连且不消费票据()
    {
        var manager = CreateManager(new FakeBus(), new PushOptions { Enabled = false });
        var cache = new TicketCache();
        await cache.SetAsync(TicketKey, "1", TimeSpan.FromMinutes(2));

        var (controller, body, cts) = CreateController(manager, cache);

        await Assert.ThrowsAsync<ServiceException>(() => controller.Connect("c1", cts.Token));

        // 票据不消费：等 TTL（120s）自然过期，不会在之后某次建连里突然弹出陈年欢迎语
        Assert.True(await cache.ExistsAsync(TicketKey));
        // 未写 SSE 响应头/帧：异常交由 GlobalExceptionFilter 输出 R 错误体
        Assert.Equal(string.Empty, ReadBody(body));
        cts.Dispose();
    }

    [Fact]
    public async Task 其他客户端建连不得消费本端票据()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);

        var cache = new TicketCache();
        await cache.SetAsync(TicketKey, "1", TimeSpan.FromMinutes(2)); // 管理端票据

        // 业务端连接只读业务端键：不得消费管理端票据（多端同用户在线时互不抢占）
        var (controller, body, cts) = CreateController(manager, cache, clientId: "mud-biz-2026");
        var connect = controller.Connect("c1", cts.Token);
        await WaitForAsync(() => ReadBody(body).Contains(": connected", StringComparison.Ordinal), "业务端建连");
        cts.Cancel();
        await connect;
        await manager.StopAsync(CancellationToken.None);

        Assert.DoesNotContain("event: message", ReadBody(body), StringComparison.Ordinal);
        Assert.True(await cache.ExistsAsync(TicketKey));
        Assert.Empty(bus.Published);
    }

    private static int CountOccurrences(string text, string token)
        => text.Split(token, StringSplitOptions.None).Length - 1;
}
