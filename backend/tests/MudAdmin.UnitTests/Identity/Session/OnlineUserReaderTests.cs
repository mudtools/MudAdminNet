using System.Globalization;
using System.Net;

using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Caching.Redis;
using MudAdmin.Persistence.FreeSql.ReadModels.Monitor;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

using StackExchange.Redis;

namespace MudAdmin.UnitTests.Identity.Session;

/// <summary>
/// 在线用户读取（docs/需求说明-01-系统基础设施.md C6，离线）：
/// RedisCacheAdmin SCAN 键枚举的安全上限截断（默认 MonitorScanMaxKeys / 显式 maxKeys），
/// OnlineUserReader 有界并发（峰值 ≤16）与过期/登出（null 会话）键跳过。
/// </summary>
public sealed class OnlineUserReaderTests
{
    private static async IAsyncEnumerable<RedisKey> KeyStream(int count)
    {
        await Task.Yield();
        for (var i = 0; i < count; i++)
        {
            yield return (RedisKey)$"{TokenConstants.LoginTokenPrefix}token-{i}";
        }
    }

    private static RedisCacheAdmin BuildAdmin(int monitorScanMaxKeys, int keyCount)
    {
        var server = Substitute.For<IServer>();
        server.KeysAsync(Arg.Any<int>(), pattern: Arg.Any<RedisValue>(), pageSize: Arg.Any<int>())
            .Returns(KeyStream(keyCount));
        var multiplexer = Substitute.For<IConnectionMultiplexer>();
        multiplexer.GetEndPoints().Returns([new IPEndPoint(IPAddress.Loopback, 6379)]);
        multiplexer.GetServer(Arg.Any<EndPoint>()).Returns(server);
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(new RedisOptions { Database = 0, MonitorScanMaxKeys = monitorScanMaxKeys });
        return new RedisCacheAdmin(multiplexer, monitor);
    }

    [Fact]
    public async Task SCAN应按默认上限截断()
    {
        var admin = BuildAdmin(monitorScanMaxKeys: 2000, keyCount: 5000);

        var keys = await admin.ScanKeysAsync(TokenConstants.LoginTokenPrefix + "*");

        Assert.Equal(2000, keys.Count);
    }

    [Fact]
    public async Task SCAN应按显式上限截断()
    {
        var admin = BuildAdmin(monitorScanMaxKeys: 2000, keyCount: 5000);

        var keys = await admin.ScanKeysAsync(TokenConstants.LoginTokenPrefix + "*", maxKeys: 10);

        Assert.Equal(10, keys.Count);
    }

    [Fact]
    public async Task 读取会话并发峰值应不超过16()
    {
        var keys = Enumerable.Range(0, 200)
            .Select(i => $"{TokenConstants.LoginTokenPrefix}token-{i}")
            .ToList();
        var cacheAdmin = Substitute.For<ICacheAdmin>();
        cacheAdmin.ScanKeysAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(keys);

        var gate = new object();
        var current = 0;
        var peak = 0;
        var tokenService = Substitute.For<ITokenService>();
        tokenService.LoadSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                lock (gate)
                {
                    current++;
                    if (current > peak)
                    {
                        peak = current;
                    }
                }
                await Task.Delay(10);
                lock (gate)
                {
                    current--;
                }
                return (LoginUser?)new LoginUser { UserId = 1, Username = "admin" };
            });

        var sessions = await OnlineUserReader.LoadAsync(cacheAdmin, tokenService, CancellationToken.None);

        Assert.Equal(200, sessions.Count);
        Assert.True(peak <= 16, $"并发峰值 {peak} 超过 16");
    }

    [Fact]
    public async Task 过期或登出的null会话应跳过()
    {
        var keys = Enumerable.Range(0, 10)
            .Select(i => $"{TokenConstants.LoginTokenPrefix}token-{i}")
            .ToList();
        var cacheAdmin = Substitute.For<ICacheAdmin>();
        cacheAdmin.ScanKeysAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(keys);

        var tokenService = Substitute.For<ITokenService>();
        tokenService.LoadSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var token = ci.ArgAt<string>(0);
                // 偶数键会话仍在，奇数键已登出/过期（null）
                var index = int.Parse(token["token-".Length..], CultureInfo.InvariantCulture);
                return Task.FromResult<LoginUser?>(
                    index % 2 == 0 ? new LoginUser { UserId = 1, Username = "admin" } : null);
            });

        var sessions = await OnlineUserReader.LoadAsync(cacheAdmin, tokenService, CancellationToken.None);

        Assert.Equal(5, sessions.Count);
    }
}