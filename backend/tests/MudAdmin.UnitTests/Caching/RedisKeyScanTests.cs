using System.Net;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Options;

using MudAdmin.Caching.Redis;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using StackExchange.Redis;

namespace MudAdmin.UnitTests.Caching;

/// <summary>
/// SCAN 枚举与批量删除共享核心（RedisKeyScan）：
/// 业务端口（RedisService）与监控端口（RedisCacheAdmin）的模式删除/枚举都经由它，
/// 批大小边界、枚举上限截断、删除计数与库号快照沿用是三条不变量。
/// </summary>
public sealed class RedisKeyScanTests
{
    [Fact]
    public async Task 模式删除应按批量上限分批且累计删除数()
    {
        var (server, _, database) = CreateServer();
        var keys = Enumerable.Range(1, 300).Select(i => (RedisKey)$"mud:key:{i}").ToArray();
        server.KeysAsync(4, "mud:*", RedisKeyScan.PageSize).Returns(Keys(keys));
        var batches = new List<int>();
        database.KeyDeleteAsync(Arg.Any<RedisKey[]>(), Arg.Any<CommandFlags>())
            .Returns(call =>
            {
                var batch = call.Arg<RedisKey[]>();
                batches.Add(batch.Length);
                return Task.FromResult((long)batch.Length);
            });

        var removed = await RedisKeyScan.DeleteAllAsync(server, 4, "mud:*");

        Assert.Equal(300L, removed);
        Assert.Equal([RedisKeyScan.DeleteBatchSize, 300 - RedisKeyScan.DeleteBatchSize], batches);
    }

    [Fact]
    public async Task 枚举达到上限应立即停止()
    {
        var (server, _, _) = CreateServer();
        var keys = Enumerable.Range(1, 10).Select(i => (RedisKey)$"mud:key:{i}").ToArray();
        server.KeysAsync(4, "mud:*", RedisKeyScan.PageSize).Returns(Keys(keys));

        var scanned = new List<RedisKey>();
        await foreach (var key in RedisKeyScan.EnumerateAsync(server, 4, "mud:*", 5))
        {
            scanned.Add(key);
        }

        Assert.Equal(5, scanned.Count);
    }

    [Fact]
    public async Task 监控端口模式删除应返回计数并沿用扫描库号快照()
    {
        var options = new RedisOptions { Configuration = "127.0.0.1:6379", Database = 9 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(options);
        var (server, multiplexer, database) = CreateServer();
        server.KeysAsync(4, "mud:*", RedisKeyScan.PageSize)
            .Returns(Keys((RedisKey)"mud:a", (RedisKey)"mud:b"));
        database.KeyDeleteAsync(Arg.Any<RedisKey[]>(), Arg.Any<CommandFlags>())
            .Returns<Task<long>>(_ => Task.FromResult(2L));
        var connection = LazyConnection.Create(() => new LazyConnection.LazyConnectionTarget(multiplexer, 4));
        var admin = new RedisCacheAdmin(connection, monitor);

        Assert.Equal(2L, await admin.RemoveByPatternAsync("mud:*"));

        multiplexer.DidNotReceive().GetDatabase(9);
        await database.Received(1).KeyDeleteAsync(Arg.Is<RedisKey[]>(batch => batch.Length == 2),
            Arg.Any<CommandFlags>());
    }

    private static (IServer Server, IConnectionMultiplexer Multiplexer, IDatabase Database) CreateServer()
    {
        var database = Substitute.For<IDatabase>();
        var multiplexer = Substitute.For<IConnectionMultiplexer>();
        var endpoint = new DnsEndPoint("127.0.0.1", 6379);
        var server = Substitute.For<IServer>();
        multiplexer.GetEndPoints().Returns([endpoint]);
        multiplexer.GetServer(endpoint).Returns(server);
        server.Multiplexer.Returns(multiplexer);
        multiplexer.GetDatabase(Arg.Any<int>()).Returns(database);
        return (server, multiplexer, database);
    }

    private static async IAsyncEnumerable<RedisKey> Keys(params RedisKey[] keys)
    {
        foreach (var key in keys)
        {
            yield return key;
        }

        await Task.CompletedTask;
    }
}
