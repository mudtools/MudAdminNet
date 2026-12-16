using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;
using Microsoft.Extensions.Options;

using MudAdmin.Caching.Redis;
using MudAdmin.Install;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Install;

/// <summary>探测服务的策略选择、异常收敛与内置向量存储零依赖语义。</summary>
public sealed class InstallProbeServiceTests
{
    [Fact]
    public async Task 数据库探测应按方言选择探针()
    {
        var mySql = new FakeDatabaseProbe("mysql");
        var postgreSql = new FakeDatabaseProbe("postgresql");
        var service = Create([mySql, postgreSql], Substitute.For<IRedisProbe>());

        await service.ProbeDatabaseAsync(new DbSpec("mysql", "127.0.0.1", 3306, "mud", "root", "pwd", false),
            CancellationToken.None);
        await service.ProbeDatabaseAsync(new DbSpec("postgresql", "127.0.0.1", 5432, "mud", "postgres", "pwd", false),
            CancellationToken.None);

        Assert.Equal(1, mySql.ProbeCalls);
        Assert.Equal(1, postgreSql.ProbeCalls);
    }

    [Fact]
    public async Task 不支持的数据库类型应明确报错()
    {
        var service = Create([new FakeDatabaseProbe("mysql")], Substitute.For<IRedisProbe>());

        await Assert.ThrowsAsync<ServiceException>(() => service.ProbeDatabaseAsync(
            new DbSpec("kingbase", "127.0.0.1", 5432, "mud", "sa", "pwd", false), CancellationToken.None));
    }

    [Fact]
    public async Task 探针抛错应收敛为中文失败结果且不泄露原始异常()
    {
        var broken = new FakeDatabaseProbe("mysql");
        broken.ThrowOnProbe = new InvalidOperationException("Access denied; password=secret");
        var service = Create([broken], Substitute.For<IRedisProbe>());

        var result = await service.ProbeDatabaseAsync(
            new DbSpec("mysql", "127.0.0.1", 3306, "mud", "root", "pwd", false), CancellationToken.None);

        Assert.False(result.Success);
        Assert.NotNull(result.Message);
        Assert.DoesNotContain("secret", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 缓存探测应直接委托探针端口()
    {
        var redis = Substitute.For<IRedisProbe>();
        redis.ProbeAsync(Arg.Any<RedisSpec>(), Arg.Any<CancellationToken>())
            .Returns(new RedisProbeResult(true, "缓存连接正常", null, null));
        var service = Create([new FakeDatabaseProbe("mysql")], redis);

        var result = await service.ProbeRedisAsync(new RedisSpec("127.0.0.1", 6379, null, 0), CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task 内置向量存储应零依赖直接可用()
    {
        var service = Create([new FakeDatabaseProbe("mysql")], Substitute.For<IRedisProbe>());

        var result = await service.ProbeVectorStoreAsync(
            new DbSpec("mysql", "127.0.0.1", 3306, "mud", "root", "pwd", false),
            new VectorStoreSpec("BuiltIn", string.Empty, string.Empty, null), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("BuiltIn", result.Provider);
    }

    private static InstallProbeService Create(IEnumerable<IDatabaseProbe> probes, IRedisProbe redis)
        => new(Options.Create(new InstallOptions()), probes, redis, [],
            NullLogger<InstallProbeService>.Instance);

    private sealed class FakeDatabaseProbe(string provider) : IDatabaseProbe
    {
        public int ProbeCalls { get; private set; }

        public Exception? ThrowOnProbe { get; set; }

        public string Provider { get; } = provider;

        public Task<DatabaseProbeResult> ProbeAsync(DbSpec database, CancellationToken cancellationToken)
        {
            ProbeCalls++;
            if (ThrowOnProbe is not null)
            {
                throw ThrowOnProbe;
            }

            return Task.FromResult(new DatabaseProbeResult(true, "连接正常", null, null));
        }

        public Task<bool> DatabaseExistsAsync(DbSpec database, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> OnlyEmptyOwnTablesAsync(DbSpec database, CancellationToken cancellationToken)
            => Task.FromResult(true);
    }
}
