using System.Globalization;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Caching.Redis;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using StackExchange.Redis;

using MudAdmin.AI.Quota;
namespace MudAdmin.UnitTests.Caching;

/// <summary>
/// Lua 脚本契约门禁（离线）：
/// 1) RedisScript.KeyCount 必须等于正文 KEYS[n] 的最大下标——键参数错位不会报错，只会让脚本操作错键；
/// 2) 脚本名不得重复、正文不得为空且必须返回整数（ExecuteAsync 依赖整数结果）；
/// 3) ExecuteAsync 对空结果与非数值结果的降级口径固定为「按未命中处理」。
/// </summary>
public sealed class RedisScriptContractTests
{
    private static readonly Regex KeysPattern = new(@"KEYS\[(\d+)\]", RegexOptions.Compiled);

    /// <summary>全部 Lua 脚本载体：缓存适配器与 AI 配额共用同一契约</summary>
    public static IEnumerable<object[]> Scripts =>
    [
        [RedisService.TakeScript],
        [RedisRateLimiter.FixedWindowScript],
        [AiQuotaReserver.ReserveScript],
        [AiQuotaReserver.ReleaseScript],
        [AiQuotaReserver.OutputScript]
    ];

    [Theory]
    [MemberData(nameof(Scripts))]
    public void 脚本键数应与正文KEYS最大下标一致(RedisScript script)
    {
        var maxIndex = KeysPattern.Matches(script.Body)
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0)
            .Max();

        Assert.True(maxIndex > 0, $"脚本 {script.Name} 正文未引用任何 KEYS[n]");
        Assert.Equal(maxIndex, script.KeyCount);
    }

    [Fact]
    public void 脚本名不得重复且正文必须以return结尾()
    {
        var scripts = Scripts.Select(static entry => (RedisScript)entry[0]).ToList();

        Assert.Equal(scripts.Count, scripts.Select(static script => script.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(scripts, script =>
        {
            Assert.False(string.IsNullOrWhiteSpace(script.Body));
            Assert.Contains("return", script.Body, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task 脚本执行应映射键与参数并返回数值()
    {
        var database = Substitute.For<IDatabase>();
        database.ScriptEvaluateAsync(
                Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>(), Arg.Any<CommandFlags>())
            .Returns(RedisResult.Create((RedisValue)"7", ResultType.Integer));
        var service = BuildService(database);
        var script = new RedisScript("test:script", "return 1", 2);

        var result = await service.ExecuteAsync(script, ["k1", "k2"], ["a1", "a2"]);

        Assert.Equal(7L, result);
        await database.Received(1).ScriptEvaluateAsync("return 1",
            Arg.Is<RedisKey[]>(keys => keys.SequenceEqual(new RedisKey[] { "k1", "k2" })),
            Arg.Is<RedisValue[]>(args => args.SequenceEqual(new RedisValue[] { "a1", "a2" })),
            Arg.Any<CommandFlags>());
    }

    [Fact]
    public async Task 脚本空结果应按未命中处理()
    {
        var database = Substitute.For<IDatabase>();
        database.ScriptEvaluateAsync(
                Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>(), Arg.Any<CommandFlags>())
            .Returns(RedisResult.Create(RedisValue.Null, ResultType.Null));
        var service = BuildService(database);

        Assert.Null(await service.ExecuteAsync(new RedisScript("test:null", "return nil", 1), ["k1"]));
    }

    [Fact]
    public async Task 脚本返回非数值时应按未命中处理并留告警()
    {
        var database = Substitute.For<IDatabase>();
        database.ScriptEvaluateAsync(
                Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>(), Arg.Any<CommandFlags>())
            .Returns(RedisResult.Create((RedisValue)"not-a-number", ResultType.SimpleString));
        var logger = new Testing.RecordingLogger<RedisService>();
        var service = BuildService(database, logger);

        Assert.Null(await service.ExecuteAsync(new RedisScript("test:bad", "return 'x'", 1), ["k1"]));

        var message = Assert.Single(logger.Messages);
        Assert.Contains("Warning", message, StringComparison.Ordinal);
        Assert.Contains("非数值结果", message, StringComparison.Ordinal);
    }

    private static RedisService BuildService(IDatabase database,
        Microsoft.Extensions.Logging.ILogger<RedisService>? logger = null)
    {
        var options = new RedisOptions { Configuration = "127.0.0.1:6379", Database = 0 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(options);
        var multiplexer = Substitute.For<IConnectionMultiplexer>();
        multiplexer.GetDatabase(0).Returns(database);
        var connection = LazyConnection.Create(() => new LazyConnection.LazyConnectionTarget(multiplexer, 0));
        return new RedisService(connection, monitor,
            logger ?? NullLogger<RedisService>.Instance);
    }
}
