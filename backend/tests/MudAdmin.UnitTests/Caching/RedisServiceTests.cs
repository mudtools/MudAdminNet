using System.Net;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Caching.Redis;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using StackExchange.Redis;

namespace MudAdmin.UnitTests.Caching;

public sealed class RedisServiceTests
{
    [Fact]
    public async Task 模式删除应沿用扫描连接的库号快照()
    {
        var options = new RedisOptions { Configuration = "127.0.0.1:6379", Database = 9 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(options);
        var multiplexer = Substitute.For<IConnectionMultiplexer>();
        var endpoint = new DnsEndPoint("127.0.0.1", 6379);
        var server = Substitute.For<IServer>();
        var database = Substitute.For<IDatabase>();
        multiplexer.GetEndPoints().Returns([endpoint]);
        multiplexer.GetServer(endpoint).Returns(server);
        server.Multiplexer.Returns(multiplexer);
        multiplexer.GetDatabase(4).Returns(database);
        server.KeysAsync(4, "mud:*", 200).Returns(Keys("mud:key"));
        database.KeyDeleteAsync("mud:key").Returns(Task.FromResult(true));
        var connection = LazyConnection.Create(() =>
            new LazyConnection.LazyConnectionTarget(multiplexer, 4));
        var service = new RedisService(connection, monitor, NullLogger<RedisService>.Instance);

        await service.RemoveByPatternAsync("mud:*");

        // 批量删除走数组重载，且必须沿用扫描时的库号快照（不得回落到当前配置的 9 号库）
        await database.Received(1).KeyDeleteAsync(Arg.Is<RedisKey[]>(batch => batch.Length == 1),
            Arg.Any<CommandFlags>());
        multiplexer.DidNotReceive().GetDatabase(9);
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
