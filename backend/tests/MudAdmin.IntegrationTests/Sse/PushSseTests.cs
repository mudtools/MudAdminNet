using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Api.Controllers.Push;
using MudAdmin.SharedKernel.Options;
using MudAdmin.Api.Push;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System.Ports;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.IntegrationTests.Sse;

/// <summary>
/// SSE 推送通道回归（对应源 SseEmitterSessionManager + MessageTopicListener，docs/需求说明-01-系统基础设施.md）：
/// SseClient 帧格式、同标识踢线、主题订阅回分发（按用户/广播）、发布降级、会话撤销联动与心跳复验。
/// 使用假 IPubSubBus（捕获订阅处理机 + 记录发布负载），无需 Redis 容器。
/// </summary>
[Trait("Category", "Component")]
public class PushSseTests
{
    /// <summary>建连序号：让默认 CreatedAt 严格递增（连接数上限按建立时刻淘汰，顺序必须可判定）</summary>
    private static long _sequence;

    private sealed class FakeBus : IPubSubBus
    {
        public List<(string Channel, string Payload)> Published { get; } = [];

        public Dictionary<string, Func<string, CancellationToken, Task>> Handlers { get; } = [];

        /// <summary>置 true 时 PublishAsync 抛异常（模拟 Redis 抖动）</summary>
        public bool FailPublish { get; set; }

        public Func<string, CancellationToken, Task>? Handler => Handlers.GetValueOrDefault("global:message");

        public string? SubscribedChannel => Handlers.ContainsKey("global:message") ? "global:message" : null;

        public Task PublishAsync(string channel, string payload, CancellationToken ct = default)
        {
            if (FailPublish)
            {
                throw new InvalidOperationException("模拟 Redis 发布失败");
            }

            Published.Add((channel, payload));
            return Task.CompletedTask;
        }

        public Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
            CancellationToken ct = default)
        {
            Handlers[channel] = handler;
            return Task.CompletedTask;
        }
    }

    private static readonly JsonSerializerOptions WebJson = JsonDefaults.Web;

    private static string SerializeDto(PushDto dto) => JsonSerializer.Serialize(dto, WebJson);

    private static SseClient NewClient(out MemoryStream body, string token = "t1", string connectionId = "c1",
        long userId = 1, DateTimeOffset? createdAt = null)
    {
        body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        var identity = new SseConnectionIdentity(userId, token, connectionId,
            createdAt ?? DateTimeOffset.UnixEpoch.AddTicks(Interlocked.Increment(ref _sequence)));
        return SseClient.BeginAsync(context.Response, identity, CancellationToken.None)
            .GetAwaiter().GetResult();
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

    private static IServiceScopeFactory ScopeFactory(ITokenService? tokens = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(tokens ?? Substitute.For<ITokenService>());
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static SseSessionManager CreateManager(FakeBus bus, PushOptions? options = null,
        IServiceScopeFactory? scopeFactory = null, bool redisConfigured = true)
    {
        options ??= new PushOptions();
        // Redis:Configuration 非空才会走 StartAsync 订阅分支（FakeBus 不真实连接）
        var redis = Options.Create(new RedisOptions
        {
            Configuration = redisConfigured ? "127.0.0.1:6379" : string.Empty
        });

        return new SseSessionManager(bus, Options.Create(options), redis,
            scopeFactory ?? ScopeFactory(), TimeProvider.System, NullLogger<SseSessionManager>.Instance);
    }

    private static PushPayload Payload(string message = "hi", long? messageId = null)
        => PushPayload.Of(PushType.Message, PushSource.Backend, message) with { MessageId = messageId };

    /// <summary>轮询等待连接体出现指定片段（最长 timeout 秒）</summary>
    private static async Task<bool> WaitForAsync(MemoryStream body, string fragment, int seconds = 5)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (ReadBody(body).Contains(fragment, StringComparison.Ordinal))
            {
                return true;
            }

            await Task.Delay(50);
        }

        return false;
    }

    // —— SseClient 帧格式 ——

    [Fact]
    public async Task Connect应输出连接注释帧()
    {
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());

        await manager.ConnectAsync(client);

        Assert.Contains(": connected\n\n", ReadBody(body));
    }

    [Fact]
    public async Task SendMessage应输出事件帧且为camelCaseJSON()
    {
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());
        await manager.ConnectAsync(client);

        await manager.SendMessageAsync(1L, Payload("hi"));

        var text = ReadBody(body);
        var frame = text.Split("\n\n").Single(s => s.StartsWith("event: message", StringComparison.Ordinal));
        var json = frame["event: message\ndata: ".Length..];
        Assert.Contains("\"type\":\"message\"", json);
        Assert.Contains("\"source\":\"backend\"", json);
        Assert.Contains("\"message\":\"hi\"", json);
    }

    [Fact]
    public async Task 落库后的消息应携带SSE消息ID供前端去重()
    {
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());
        await manager.ConnectAsync(client);

        await manager.SendMessageAsync(1L, Payload("hi", messageId: 42));

        Assert.Contains("id: 42\nevent: message\ndata: ", ReadBody(body));
    }

    [Fact]
    public async Task 雪花的消息ID在SSE负载中应以字符串下发()
    {
        const long snowflake = 1761400000000012345L;
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());
        await manager.ConnectAsync(client);

        await manager.SendMessageAsync(1L, Payload("hi", messageId: snowflake));

        var text = ReadBody(body);
        Assert.Contains($"id: {snowflake}\nevent: message\ndata: ", text);
        // 超过 JS 安全整数：负载内必须是字符串，否则前端 JSON.parse 会静默丢精度
        Assert.Contains("\"messageId\":\"1761400000000012345\"", text);
    }

    [Fact]
    public async Task 未落库的消息不应输出消息ID()
    {
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());
        await manager.ConnectAsync(client);

        await manager.SendMessageAsync(1L, Payload("hi"));

        Assert.DoesNotContain("id: ", ReadBody(body));
    }

    [Fact]
    public async Task Disconnect应摘除会话且后续直发不再写入()
    {
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());
        await manager.ConnectAsync(client);

        await manager.DisconnectAsync(client);

        Assert.True(client.IsClosed);
        var before = body.Length;
        await manager.SendMessageAsync(1L, Payload());
        Assert.Equal(before, body.Length);
        Assert.Equal(0, manager.ConnectionCount);
    }

    // —— 会话登记、踢线与多标签 ——

    [Fact]
    public async Task 同标识重连旧连接应收到kicked并替换()
    {
        var manager = CreateManager(new FakeBus());
        var oldClient = NewClient(out var oldBody);
        await manager.ConnectAsync(oldClient);

        var newClient = NewClient(out var newBody);
        await manager.ConnectAsync(newClient);

        Assert.Contains(": connected\n\n", ReadBody(newBody));
        Assert.Contains("event: kicked\ndata: {\"reason\":\"kicked\"}\n\n", ReadBody(oldBody));
        Assert.True(oldClient.IsClosed);

        // 新连接登记后直发只达新连接一次（旧请求收尾不得摘掉新会话）
        await manager.SendMessageAsync(1L, Payload("hi"));
        Assert.Equal(1, CountOccurrences(ReadBody(newBody), "event: message"));
        Assert.Equal(1, manager.ConnectionCount);
    }

    [Fact]
    public async Task 不同连接标识应并存且都收到推送()
    {
        var manager = CreateManager(new FakeBus());
        var tabA = NewClient(out var bodyA, connectionId: "tab-a");
        var tabB = NewClient(out var bodyB, connectionId: "tab-b");
        await manager.ConnectAsync(tabA);
        await manager.ConnectAsync(tabB);

        await manager.SendMessageAsync(1L, Payload("hi"));

        Assert.Contains("event: message", ReadBody(bodyA));
        Assert.Contains("event: message", ReadBody(bodyB));
        Assert.Equal(2, manager.ConnectionCount);
    }

    [Fact]
    public async Task 按用户直发仅达该用户所有会话()
    {
        var manager = CreateManager(new FakeBus());
        var user1A = NewClient(out var body1A, "a", "c1", 1L);
        var user1B = NewClient(out var body1B, "a", "c2", 1L);
        var user2 = NewClient(out var body2, "a", "c3", 2L);
        await manager.ConnectAsync(user1A);
        await manager.ConnectAsync(user1B);
        await manager.ConnectAsync(user2);

        await manager.SendMessageAsync(1L, Payload("hi"));

        Assert.Contains("event: message", ReadBody(body1A));
        Assert.Contains("event: message", ReadBody(body1B));
        Assert.DoesNotContain("event: message", ReadBody(body2));
    }

    [Fact]
    public async Task 全节点直发广播到所有在线会话()
    {
        var manager = CreateManager(new FakeBus());
        var user1 = NewClient(out var body1, "a", "c1", 1L);
        var user2 = NewClient(out var body2, "b", "c2", 2L);
        await manager.ConnectAsync(user1);
        await manager.ConnectAsync(user2);

        await manager.SendMessageAsync(Payload("broadcast"));

        Assert.Contains("event: message", ReadBody(body1));
        Assert.Contains("event: message", ReadBody(body2));
    }

    [Fact]
    public async Task 超出连接上限应淘汰最早连接()
    {
        var options = new PushOptions { MaxConnectionsPerUser = 2 };
        var manager = CreateManager(new FakeBus(), options);
        var first = NewClient(out var firstBody, connectionId: "c1");
        var second = NewClient(out var secondBody, connectionId: "c2");
        await manager.ConnectAsync(first);
        await manager.ConnectAsync(second);

        var third = NewClient(out var thirdBody, connectionId: "c3");
        await manager.ConnectAsync(third);

        Assert.Contains("event: kicked\ndata: {\"reason\":\"too-many-connections\"}\n\n", ReadBody(firstBody));
        Assert.True(first.IsClosed);
        Assert.False(second.IsClosed);
        Assert.Equal(2, manager.ConnectionCount);
        Assert.DoesNotContain("kicked", ReadBody(thirdBody));
    }

    // —— 发布侧：序列化到 Redis 主题与降级 ——

    [Fact]
    public async Task Publish应序列化PushDto并按指定主题发布()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);

        await manager.PublishMessageAsync(PushDto.Of([1L, 2L], Payload("hi")));
        await manager.PublishAllAsync(Payload("all"));

        Assert.Equal(2, bus.Published.Count);
        Assert.All(bus.Published, p => Assert.Equal("global:message", p.Channel));

        var first = JsonSerializer.Deserialize<PushDto>(bus.Published[0].Payload, WebJson)!;
        Assert.Equal([1L, 2L], first.UserIds);
        Assert.Equal("message", first.Payload.Type);

        var second = JsonSerializer.Deserialize<PushDto>(bus.Published[1].Payload, WebJson)!;
        Assert.Null(second.UserIds); // 广播
        Assert.Equal("message", second.Payload.Type);
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 主题发布失败应降级为本节点投递且不抛异常()
    {
        var bus = new FakeBus { FailPublish = true };
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var client = NewClient(out var body);
        await manager.ConnectAsync(client);

        // 业务侧（SysMessageService）不得因推送失败而失败：消息已落库，推送是旁路能力
        await manager.PublishMessageAsync(PushDto.Of([1L], Payload("fallback")));

        Assert.Contains("fallback", ReadBody(body));
        Assert.Empty(bus.Published);
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 未订阅主题时发布应直接本节点投递()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus, redisConfigured: false);
        var client = NewClient(out var body);
        await manager.ConnectAsync(client);

        await manager.PublishAllAsync(Payload("local-only"));

        Assert.Contains("local-only", ReadBody(body));
        Assert.Empty(bus.Published);
    }

    // —— 订阅侧：主题回分发（源端发送与订阅同实例，本节点发布也会回送） ——

    [Fact]
    public async Task StartAsync应订阅全局主题()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);

        await manager.StartAsync(CancellationToken.None);

        Assert.Equal("global:message", bus.SubscribedChannel);
        Assert.NotNull(bus.Handler);
        Assert.True(bus.Handlers.ContainsKey(TokenConstants.SessionRevokedTopic));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 首次安装未配置缓存时重连处理器仍应补订阅()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus, redisConfigured: false);

        await manager.StartAsync(CancellationToken.None);
        Assert.Empty(bus.Handlers);

        await manager.OnRedisReconnectedAsync(CancellationToken.None);

        Assert.Equal("global:message", bus.SubscribedChannel);
        Assert.True(bus.Handlers.ContainsKey(TokenConstants.SessionRevokedTopic));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 消息推送开关关闭时应标记为未启用()
    {
        var manager = CreateManager(new FakeBus(), new PushOptions { Enabled = false });

        Assert.False(manager.Enabled);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task 主题消息按用户路由到对应会话()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var user1 = NewClient(out var body1, "a", "c1", 1L);
        var user2 = NewClient(out var body2, "a", "c2", 2L);
        await manager.ConnectAsync(user1);
        await manager.ConnectAsync(user2);

        await bus.Handler!(SerializeDto(PushDto.Of([1L], Payload("for-1"))), CancellationToken.None);

        Assert.Contains("event: message", ReadBody(body1));
        Assert.DoesNotContain("event: message", ReadBody(body2));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 主题广播消息分发到所有在线会话()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var user1 = NewClient(out var body1, "a", "c1", 1L);
        var user2 = NewClient(out var body2, "b", "c2", 2L);
        await manager.ConnectAsync(user1);
        await manager.ConnectAsync(user2);

        await bus.Handler!(SerializeDto(PushDto.Broadcast(Payload("all"))), CancellationToken.None);

        Assert.Contains("event: message", ReadBody(body1));
        Assert.Contains("event: message", ReadBody(body2));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 主题非法负载应被忽略不抛异常()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var user1 = NewClient(out var body1);
        await manager.ConnectAsync(user1);

        await bus.Handler!("not-json", CancellationToken.None);
        await bus.Handler!(JsonSerializer.Serialize(new { payload = (object?)null }, WebJson), CancellationToken.None);

        Assert.DoesNotContain("event: message", ReadBody(body1));
        await manager.StopAsync(CancellationToken.None);
    }

    // —— 会话撤销联动（docs/需求说明-02-组织机构权限架构.md） ——

    [Fact]
    public async Task CloseByToken应输出revoked帧且关闭该令牌下全部连接()
    {
        var manager = CreateManager(new FakeBus());
        var clientA = NewClient(out var bodyA, "a", "c1");
        var clientB = NewClient(out var bodyB, "b", "c2");
        await manager.ConnectAsync(clientA);
        await manager.ConnectAsync(clientB);

        await manager.CloseByTokenAsync(1L, "a");

        Assert.Contains("event: revoked\ndata: {\"reason\":\"revoked\"}\n\n", ReadBody(bodyA));
        Assert.DoesNotContain("revoked", ReadBody(bodyB));
        // 已撤销会话不再接收直发消息
        await manager.SendMessageAsync(1L, Payload("hi"));
        Assert.DoesNotContain("hi", ReadBody(bodyA));
        Assert.Contains("hi", ReadBody(bodyB));
    }

    [Fact]
    public async Task 会话撤销主题应按用户与令牌精确关闭连接()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var user1 = NewClient(out var body1, "a", "c1", 1L);
        var user2 = NewClient(out var body2, "a", "c2", 2L);
        await manager.ConnectAsync(user1);
        await manager.ConnectAsync(user2);

        await bus.Handlers[TokenConstants.SessionRevokedTopic](
            JsonSerializer.Serialize(new SessionRevoked(1L, "a"), WebJson), CancellationToken.None);

        Assert.Contains("event: revoked", ReadBody(body1));
        Assert.DoesNotContain("revoked", ReadBody(body2));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 会话撤销主题非法负载应被忽略不抛异常()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var client = NewClient(out var body);
        await manager.ConnectAsync(client);

        await bus.Handlers[TokenConstants.SessionRevokedTopic]("not-json", CancellationToken.None);

        Assert.DoesNotContain("revoked", ReadBody(body));
        await manager.SendMessageAsync(1L, Payload("hi"));
        Assert.Contains("hi", ReadBody(body));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 强制下线应经会话撤销主题联动关闭SSE()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var client = NewClient(out var body);
        await manager.ConnectAsync(client);

        // 真实 UserSessionManager + 替身令牌服务：ForceLogout → 按账号撤销 → session-revoked 广播
        var tokens = Substitute.For<ITokenService>();
        tokens.LoadSessionAsync("t1", Arg.Any<CancellationToken>())
            .Returns(new LoginUser { UserId = 1, Username = "admin" });
        var cache = Substitute.For<ICacheStore>();
        cache.SetMembersAsync(TokenService.UserIndexKey(1), Arg.Any<CancellationToken>())
            .Returns(new List<string> { "t1" });
        var sessions = new UserSessionManager(cache, tokens,
            Substitute.For<ILoginUserStore>(), Substitute.For<ILoginUserBuilder>(), bus,
            Substitute.For<IUserDeviceStore>(), NullLogger<UserSessionManager>.Instance);

        await new ForceLogoutCommandHandler(tokens, sessions).Handle(new ForceLogoutCommand("t1"), CancellationToken.None);

        await tokens.Received(1).RevokeAsync("t1", Arg.Any<CancellationToken>());
        // FakeBus 只记录不投递（与既有用例一致）：断言广播主题与载荷后手动分发，等价 Redis 回环
        var (channel, payload) = Assert.Single(bus.Published);
        Assert.Equal(TokenConstants.SessionRevokedTopic, channel);
        Assert.Contains("\"userId\":1", payload);
        Assert.Contains("\"token\":\"t1\"", payload);
        await bus.Handlers[TokenConstants.SessionRevokedTopic](payload, CancellationToken.None);
        Assert.Contains("event: revoked", ReadBody(body));
        await manager.StopAsync(CancellationToken.None);
    }

    // —— 心跳与复验 ——

    [Fact]
    public async Task 心跳循环应向存活会话输出注释帧()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus, new PushOptions { HeartbeatIntervalSeconds = 1 });
        await manager.StartAsync(CancellationToken.None);
        var client = NewClient(out var body);
        await manager.ConnectAsync(client);

        Assert.True(await WaitForAsync(body, ": heartbeat\n\n"));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 心跳复验发现会话失效应关闭连接()
    {
        var tokens = Substitute.For<ITokenService>();
        tokens.LoadSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((LoginUser?)null);
        var manager = CreateManager(new FakeBus(),
            new PushOptions { HeartbeatIntervalSeconds = 1, RevalidateIntervalSeconds = 1 },
            ScopeFactory(tokens));
        await manager.StartAsync(CancellationToken.None);
        var client = NewClient(out var body);
        await manager.ConnectAsync(client);

        Assert.True(await WaitForAsync(body, "event: revoked"));
        Assert.True(client.IsClosed);
        Assert.Equal(0, manager.ConnectionCount);
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 心跳复验异常不得关闭连接()
    {
        var tokens = Substitute.For<ITokenService>();
        tokens.LoadSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<LoginUser?>>(_ => throw new InvalidOperationException("模拟 Redis 抖动"));
        var manager = CreateManager(new FakeBus(),
            new PushOptions { HeartbeatIntervalSeconds = 1, RevalidateIntervalSeconds = 1 },
            ScopeFactory(tokens));
        await manager.StartAsync(CancellationToken.None);
        var client = NewClient(out var body);
        await manager.ConnectAsync(client);

        Assert.True(await WaitForAsync(body, ": heartbeat\n\n"));
        Assert.False(client.IsClosed);

        await manager.SendMessageAsync(1L, Payload("still-alive"));
        Assert.Contains("still-alive", ReadBody(body));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 停机应结束全部连接()
    {
        var manager = CreateManager(new FakeBus());
        await manager.StartAsync(CancellationToken.None);
        var client = NewClient(out _);
        await manager.ConnectAsync(client);

        await manager.StopAsync(CancellationToken.None);

        Assert.True(client.IsClosed);
        await client.WaitForCloseAsync().WaitAsync(TimeSpan.FromSeconds(1));
    }

    // —— 端点契约 ——

    [Fact]
    public void SSE端点应由端点声明豁免Xss且受用户级限流保护()
    {
        var connect = typeof(SseController).GetMethod(nameof(SseController.Connect))!;

        Assert.NotNull(connect.GetCustomAttributes(typeof(SkipXssAttribute), true).SingleOrDefault());
        Assert.NotNull(connect.GetCustomAttributes(typeof(SseEndpointAttribute), true).SingleOrDefault());
        var rateLimit = (RateLimitAttribute)connect.GetCustomAttributes(typeof(RateLimitAttribute), true).Single();
        Assert.Equal(RateLimitPartition.User, rateLimit.Partition);
    }

    [Fact]
    public void 关闭端点应已下线由客户端中止请求替代()
    {
        // 关闭语义收敛到"客户端 abort → 服务端 RequestAborted → 连接关闭"，
        // 不再保留同名端点（避免 fire-and-forget 与跨设备误伤）
        var actions = typeof(SseController).GetMethods()
            .Where(m => m.GetCustomAttributes(typeof(HttpGetAttribute), true).Length > 0)
            .Select(m => m.Name)
            .ToArray();

        Assert.Equal([nameof(SseController.Connect)], actions);
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }
}
