using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Models;
using RuoYi.Api.Contracts.Push;
using RuoYi.Api.Push;
using RuoYi.Application.Monitor;
using RuoYi.Infrastructure.Identity;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.IntegrationTests;

/// <summary>
/// SSE 推送通道回归（对应源 SseEmitterSessionManager + MessageTopicListener，docs §5.9/1.10）：
/// SseClient 帧格式、同 token 踢线、Disconnect 注释帧、主题订阅回分发（按用户/广播）与发布序列化。
/// 使用假 IPubSubBus（捕获订阅处理机 + 记录发布负载），无需 Redis 容器。
/// </summary>
public class PushSseTests
{
    private sealed class FakeBus : IPubSubBus
    {
        public List<(string Channel, string Payload)> Published { get; } = [];

        public Dictionary<string, Func<string, CancellationToken, Task>> Handlers { get; } = [];

        public Func<string, CancellationToken, Task>? Handler => Handlers.GetValueOrDefault("global:message");

        public string? SubscribedChannel => Handlers.ContainsKey("global:message") ? "global:message" : null;

        public Task PublishAsync(string channel, string payload, CancellationToken ct = default)
        {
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

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static string SerializeDto(PushDto dto) => JsonSerializer.Serialize(dto, WebJson);

    private static SseClient NewClient(out MemoryStream body)
    {
        body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        return SseClient.BeginAsync(context.Response, CancellationToken.None).GetAwaiter().GetResult();
    }

    private static string ReadBody(MemoryStream body) => Encoding.UTF8.GetString(body.ToArray());

    private static SseSessionManager CreateManager(FakeBus bus, long heartbeatSeconds = 60)
        => new(bus, Options.Create(new PushOptions { HeartbeatIntervalSeconds = heartbeatSeconds }),
            // Redis:Configuration 非空才会走 StartAsync 订阅分支（FakeBus 不真实连接）；
            // 留空会降级为"仅本节点推送"，订阅回分发用例全部失效
            new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Redis:Configuration"] = "127.0.0.1:6379" }).Build(),
            NullLogger<SseSessionManager>.Instance);

    private static PushPayload Payload(string message = "hi")
        => PushPayload.Of(PushType.Message, PushSource.Backend, message);

    // —— SseClient 帧格式 ——

    [Fact]
    public async Task Connect应输出连接注释帧()
    {
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());

        await manager.ConnectAsync(1L, "t1", client, CancellationToken.None);

        Assert.Contains(": connected\n\n", ReadBody(body));
    }

    [Fact]
    public async Task SendMessage应输出事件帧且为camelCaseJSON()
    {
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());
        await manager.ConnectAsync(1L, "t1", client, CancellationToken.None);

        await manager.SendMessageAsync(1L, Payload("hi"), CancellationToken.None);

        var text = ReadBody(body);
        var frame = text.Split("\n\n").Single(s => s.StartsWith("event: message", StringComparison.Ordinal));
        var json = frame["event: message\ndata: ".Length..];
        Assert.Contains("\"type\":\"message\"", json);
        Assert.Contains("\"source\":\"backend\"", json);
        Assert.Contains("\"message\":\"hi\"", json);
    }

    [Fact]
    public async Task Disconnect应输出断开注释帧()
    {
        var client = NewClient(out var body);
        var manager = CreateManager(new FakeBus());
        await manager.ConnectAsync(1L, "t1", client, CancellationToken.None);

        await manager.DisconnectAsync(1L, "t1", CancellationToken.None);

        Assert.Contains(": disconnected\n\n", ReadBody(body));
        // 会话已摘除：再发不产生任何写入
        var before = body.Length;
        await manager.SendMessageAsync(1L, Payload(), CancellationToken.None);
        Assert.Equal(before, body.Length);
    }

    // —— 会话登记与踢线 ——

    [Fact]
    public async Task 同token重连旧连接应收到kicked并替换()
    {
        var manager = CreateManager(new FakeBus());
        var oldClient = NewClient(out var oldBody);
        await manager.ConnectAsync(1L, "token", oldClient, CancellationToken.None);

        var newClient = NewClient(out var newBody);
        await manager.ConnectAsync(1L, "token", newClient, CancellationToken.None);

        Assert.Contains(": connected\n\n", ReadBody(newBody));
        Assert.Contains("event: message\ndata: kicked\n\n", ReadBody(oldBody));
        // 新连接登记后，即使旧连接已摘除，直发仍只达新连接一次
        await manager.SendMessageAsync(1L, Payload("hi"), CancellationToken.None);
        Assert.Equal(1, CountOccurrences(ReadBody(newBody), "event: message"));
    }

    [Fact]
    public async Task 按用户直发仅达该用户所有会话()
    {
        var manager = CreateManager(new FakeBus());
        var user1A = NewClient(out var body1A);
        var user1B = NewClient(out var body1B);
        var user2 = NewClient(out var body2);
        await manager.ConnectAsync(1L, "a", user1A, CancellationToken.None);
        await manager.ConnectAsync(1L, "b", user1B, CancellationToken.None);
        await manager.ConnectAsync(2L, "a", user2, CancellationToken.None);

        await manager.SendMessageAsync(1L, Payload("hi"), CancellationToken.None);

        Assert.Contains("event: message", ReadBody(body1A));
        Assert.Contains("event: message", ReadBody(body1B));
        Assert.DoesNotContain("event: message", ReadBody(body2));
    }

    [Fact]
    public async Task 全节点直发广播到所有在线会话()
    {
        var manager = CreateManager(new FakeBus());
        var user1 = NewClient(out var body1);
        var user2 = NewClient(out var body2);
        await manager.ConnectAsync(1L, "a", user1, CancellationToken.None);
        await manager.ConnectAsync(2L, "a", user2, CancellationToken.None);

        await manager.SendMessageAsync(Payload("broadcast"), CancellationToken.None);

        Assert.Contains("event: message", ReadBody(body1));
        Assert.Contains("event: message", ReadBody(body2));
    }

    // —— 发布侧：序列化到 Redis 主题 ——

    [Fact]
    public async Task Publish应序列化PushDto并按指定主题发布()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);

        await manager.PublishMessageAsync(PushDto.Of([1L, 2L], Payload("hi")), CancellationToken.None);
        await manager.PublishAllAsync(Payload("all"), CancellationToken.None);

        Assert.Equal(2, bus.Published.Count);
        Assert.All(bus.Published, p => Assert.Equal("global:message", p.Channel));

        var first = JsonSerializer.Deserialize<PushDto>(bus.Published[0].Payload, WebJson)!;
        Assert.Equal([1L, 2L], first.UserIds);
        Assert.Equal("message", first.Payload.Type);

        var second = JsonSerializer.Deserialize<PushDto>(bus.Published[1].Payload, WebJson)!;
        Assert.Null(second.UserIds); // 广播
        Assert.Equal("message", second.Payload.Type);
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
        Assert.True(bus.Handlers.ContainsKey(TokenConstants.SESSION_REVOKED_TOPIC));
        await manager.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 主题消息按用户路由到对应会话()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var user1 = NewClient(out var body1);
        var user2 = NewClient(out var body2);
        await manager.ConnectAsync(1L, "a", user1, CancellationToken.None);
        await manager.ConnectAsync(2L, "a", user2, CancellationToken.None);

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
        var user1 = NewClient(out var body1);
        var user2 = NewClient(out var body2);
        await manager.ConnectAsync(1L, "a", user1, CancellationToken.None);
        await manager.ConnectAsync(2L, "b", user2, CancellationToken.None);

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
        await manager.ConnectAsync(1L, "a", user1, CancellationToken.None);

        await bus.Handler!("not-json", CancellationToken.None);
        await bus.Handler!(JsonSerializer.Serialize(new { payload = (object?)null }, WebJson), CancellationToken.None);

        Assert.DoesNotContain("event: message", ReadBody(body1));
        await manager.StopAsync(CancellationToken.None);
    }

    // —— 会话撤销联动（auth-hardening-plan A9） ——

    [Fact]
    public async Task CloseByToken应输出revoked帧且仅关闭匹配连接()
    {
        var manager = CreateManager(new FakeBus());
        var clientA = NewClient(out var bodyA);
        var clientB = NewClient(out var bodyB);
        await manager.ConnectAsync(1L, "a", clientA, CancellationToken.None);
        await manager.ConnectAsync(1L, "b", clientB, CancellationToken.None);

        await manager.CloseByTokenAsync(1L, "a", CancellationToken.None);

        Assert.Contains("event: message\ndata: revoked\n\n", ReadBody(bodyA));
        Assert.DoesNotContain("revoked", ReadBody(bodyB));
        // 已撤销会话不再接收直发消息
        await manager.SendMessageAsync(1L, Payload("hi"), CancellationToken.None);
        Assert.DoesNotContain("hi", ReadBody(bodyA));
        Assert.Contains("hi", ReadBody(bodyB));
    }

    [Fact]
    public async Task 会话撤销主题应按用户与令牌精确关闭连接()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus);
        await manager.StartAsync(CancellationToken.None);
        var user1 = NewClient(out var body1);
        var user2 = NewClient(out var body2);
        await manager.ConnectAsync(1L, "a", user1, CancellationToken.None);
        await manager.ConnectAsync(2L, "a", user2, CancellationToken.None);

        await bus.Handlers[TokenConstants.SESSION_REVOKED_TOPIC](
            JsonSerializer.Serialize(new SessionRevoked(1L, "a"), WebJson), CancellationToken.None);

        Assert.Contains("event: message\ndata: revoked\n\n", ReadBody(body1));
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
        await manager.ConnectAsync(1L, "a", client, CancellationToken.None);

        await bus.Handlers[TokenConstants.SESSION_REVOKED_TOPIC]("not-json", CancellationToken.None);

        Assert.DoesNotContain("revoked", ReadBody(body));
        await manager.SendMessageAsync(1L, Payload("hi"), CancellationToken.None);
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
        await manager.ConnectAsync(1L, "t1", client, CancellationToken.None);

        // 真实 UserSessionManager + 替身令牌服务：ForceLogout → RevokeByTokenAsync → session-revoked 广播
        var tokens = Substitute.For<ITokenService>();
        tokens.LoadSessionAsync("t1", Arg.Any<CancellationToken>())
            .Returns(new LoginUser { UserId = 1, Username = "admin" });
        var sessions = new UserSessionManager(Substitute.For<ICacheStore>(), tokens,
            Substitute.For<IFreeSql>(), Substitute.For<ILoginUserBuilder>(), bus);

        await new ForceLogoutCommandHandler(sessions).Handle(new ForceLogoutCommand("t1"), CancellationToken.None);

        await tokens.Received(1).RevokeAsync("t1", Arg.Any<CancellationToken>());
        // FakeBus 只记录不投递（与既有用例一致）：断言广播主题与载荷后手动分发，等价 Redis 回环
        var (channel, payload) = Assert.Single(bus.Published);
        Assert.Equal(TokenConstants.SESSION_REVOKED_TOPIC, channel);
        Assert.Contains("\"userId\":1", payload);
        Assert.Contains("\"token\":\"t1\"", payload);
        await bus.Handlers[TokenConstants.SESSION_REVOKED_TOPIC](payload, CancellationToken.None);
        Assert.Contains("event: message\ndata: revoked\n\n", ReadBody(body));
        await manager.StopAsync(CancellationToken.None);
    }

    // —— 心跳 ——

    [Fact]
    public async Task 心跳循环应向存活会话输出注释帧()
    {
        var bus = new FakeBus();
        var manager = CreateManager(bus, heartbeatSeconds: 1);
        await manager.StartAsync(CancellationToken.None);
        var client = NewClient(out var body);
        await manager.ConnectAsync(1L, "a", client, CancellationToken.None);

        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (DateTime.UtcNow < deadline && !ReadBody(body).Contains(": heartbeat\n\n"))
        {
            await Task.Delay(100);
        }

        Assert.Contains(": heartbeat\n\n", ReadBody(body));
        await manager.StopAsync(CancellationToken.None);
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