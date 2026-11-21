using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Push;
using RuoYi.Api.Push;

namespace RuoYi.IntegrationTests;

/// <summary>
/// SSE 会话表并发正确性（D2/D8/S3 回归红线）：
/// 移除一律实例比对（旧请求收尾不得摘掉重连后的新会话）、不同 connectionId 并存（多标签）、
/// 并发 Connect/Disconnect 不留残留、连接数上限按最早连接淘汰。
/// </summary>
public class SseSessionConcurrencyTests
{
    /// <summary>建连序号：让默认 CreatedAt 严格递增，与生产"按建立时刻淘汰"语义一致</summary>
    private static long _sequence;

    private sealed class FakeBus : IPubSubBus
    {
        public Task PublishAsync(string channel, string payload, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static IServiceScopeFactory ScopeFactory()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<ITokenService>());
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static SseSessionManager CreateManager(PushOptions? options = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Redis:Configuration"] = "127.0.0.1:6379" }).Build();

        return new SseSessionManager(new FakeBus(), Options.Create(options ?? new PushOptions()),
            configuration, ScopeFactory(), TimeProvider.System, NullLogger<SseSessionManager>.Instance);
    }

    private static SseClient NewClient(out MemoryStream body, string connectionId, long userId = 1L,
        string token = "t1", DateTimeOffset? createdAt = null)
    {
        body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        // 建连时刻默认严格递增：连接数上限按 CreatedAt 淘汰，随机时刻会让用例时快时慢
        var identity = new SseConnectionIdentity(userId, token, connectionId,
            createdAt ?? DateTimeOffset.UnixEpoch.AddTicks(Interlocked.Increment(ref _sequence)));
        return SseClient.BeginAsync(context.Response, CancellationToken.None, identity)
            .GetAwaiter().GetResult();
    }

    private static PushPayload Payload(string message = "hi")
        => PushPayload.Of(PushType.Message, PushSource.Backend, message);

    private static string Read(MemoryStream body) => Encoding.UTF8.GetString(body.ToArray());

    [Fact]
    public async Task 旧请求收尾不得摘掉重连后的新会话()
    {
        var manager = CreateManager();
        var oldClient = NewClient(out _, "tab-1");
        await manager.ConnectAsync(oldClient);

        // 同标识重连：新实例替换旧实例（前端刷新页面/网络抖动都走这条路径）
        var newClient = NewClient(out var newBody, "tab-1");
        await manager.ConnectAsync(newClient);
        Assert.Equal(1, manager.ConnectionCount);

        // 旧请求的 finally 现在才执行：按实例比对，必须无效
        await manager.DisconnectAsync(oldClient);

        Assert.Equal(1, manager.ConnectionCount);
        await manager.SendMessageAsync(1L, Payload("still-there"));
        Assert.Contains("still-there", Read(newBody));
    }

    [Fact]
    public async Task 多标签不同连接标识应互不踢线()
    {
        var manager = CreateManager();
        var tabA = NewClient(out var bodyA, "tab-a");
        var tabB = NewClient(out var bodyB, "tab-b");
        await manager.ConnectAsync(tabA);
        await manager.ConnectAsync(tabB);

        Assert.Equal(2, manager.ConnectionCount);
        Assert.False(tabA.IsClosed);
        Assert.False(tabB.IsClosed);

        await manager.SendMessageAsync(1L, Payload("both"));
        Assert.Contains("both", Read(bodyA));
        Assert.Contains("both", Read(bodyB));
    }

    [Fact]
    public async Task 并发建立与断开不应残留会话()
    {
        var manager = CreateManager(new PushOptions { MaxConnectionsPerUser = 0 });

        var workers = Enumerable.Range(0, 200).Select(i => Task.Run(async () =>
        {
            var client = NewClient(out _, $"c-{i}");
            await manager.ConnectAsync(client);
            await manager.DisconnectAsync(client);
        }));

        await Task.WhenAll(workers);

        Assert.Equal(0, manager.ConnectionCount);
    }

    [Fact]
    public async Task 同标识并发重连后只保留一条连接()
    {
        var manager = CreateManager(new PushOptions { MaxConnectionsPerUser = 0 });
        // 全部使用同一标签页标识（重连复用的连接标识）
        var clients = Enumerable.Range(0, 50)
            .Select(index => NewClient(out var body, "same-tab"))
            .ToArray();

        await Task.WhenAll(clients.Select(client => manager.ConnectAsync(client)));

        Assert.Equal(1, manager.ConnectionCount);
        Assert.Single(clients, client => !client.IsClosed);
    }

    [Fact]
    public async Task 用户字典清空后重新建连仍可投递()
    {
        // ABA 回归：perUser 判空与删除之间插入新会话，旧实现会把整个用户字典摘掉导致新会话变孤儿
        var manager = CreateManager();
        var first = NewClient(out _, "tab-1");
        await manager.ConnectAsync(first);
        await manager.DisconnectAsync(first);
        Assert.Equal(0, manager.ConnectionCount);

        var second = NewClient(out var body, "tab-1");
        await manager.ConnectAsync(second);
        await manager.SendMessageAsync(1L, Payload("after-abba"));

        Assert.Contains("after-abba", Read(body));
    }

    [Fact]
    public async Task 连接数上限应淘汰最早建立而非最新()
    {
        var manager = CreateManager(new PushOptions { MaxConnectionsPerUser = 3 });
        var clients = new List<SseClient>();
        var bodies = new List<MemoryStream>();
        for (var i = 0; i < 3; i++)
        {
            // CreatedAt 由建连序号递增（不依赖系统时钟与 Task.Delay，避免时快时慢）
            var client = NewClient(out var body, $"c-{i}");
            clients.Add(client);
            bodies.Add(body);
            await manager.ConnectAsync(client);
        }

        Assert.Equal(3, manager.ConnectionCount);

        var overflow = NewClient(out _, "c-overflow");
        await manager.ConnectAsync(overflow);

        Assert.Equal(3, manager.ConnectionCount);
        Assert.True(clients[0].IsClosed);
        Assert.False(clients[1].IsClosed);
        Assert.False(clients[2].IsClosed);

        // 被淘汰连接已从会话表摘除，不再收到推送
        await manager.SendMessageAsync(1L, Payload("after-evict"));
        Assert.DoesNotContain("after-evict", Read(bodies[0]));
        Assert.Contains("after-evict", Read(bodies[2]));
    }

    [Fact]
    public async Task 撤销只关闭匹配令牌的连接()
    {
        var manager = CreateManager();
        var tab1 = NewClient(out _, "c1", 1L, "token-a");
        var tab2 = NewClient(out _, "c2", 1L, "token-a");
        var other = NewClient(out _, "c3", 1L, "token-b");
        await manager.ConnectAsync(tab1);
        await manager.ConnectAsync(tab2);
        await manager.ConnectAsync(other);

        await manager.CloseByTokenAsync(1L, "token-a");

        Assert.True(tab1.IsClosed);
        Assert.True(tab2.IsClosed);
        Assert.False(other.IsClosed);
        Assert.Equal(1, manager.ConnectionCount);
    }

    [Fact]
    public async Task 发布降级不影响本节点投递()
    {
        var manager = CreateManager();
        var client = NewClient(out var body, "c1");
        await manager.ConnectAsync(client);

        // 未 StartAsync → 主题未就绪 → 走本节点投递
        await manager.PublishMessageAsync(PushDto.Of([1L], Payload("local")));

        Assert.Contains("local", Read(body));
    }
}
