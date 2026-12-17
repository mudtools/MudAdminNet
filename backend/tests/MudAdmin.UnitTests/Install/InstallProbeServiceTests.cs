using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Caching.Redis;
using MudAdmin.Install;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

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

    [Fact]
    public void 未提供任何数据库探针时应构造失败()
    {
        Assert.Throws<ServiceException>(() => new InstallProbeService([], Substitute.For<IRedisProbe>(),
            [new FakeVectorProbe(AiVectorStoreOptions.PgVector)], NullLogger<InstallProbeService>.Instance));
    }

    [Fact]
    public void 未提供任何向量探针时应构造失败()
    {
        Assert.Throws<ServiceException>(() => new InstallProbeService([new FakeDatabaseProbe("mysql")],
            Substitute.For<IRedisProbe>(), [], NullLogger<InstallProbeService>.Instance));
    }

    [Fact]
    public void 提供方重复时应构造失败()
    {
        Assert.Throws<ServiceException>(() => new InstallProbeService(
            [new FakeDatabaseProbe("mysql"), new FakeDatabaseProbe("mysql")], Substitute.For<IRedisProbe>(),
            [new FakeVectorProbe(AiVectorStoreOptions.PgVector)], NullLogger<InstallProbeService>.Instance));
    }

    [Fact]
    public async Task 未知向量提供方应明确报错()
    {
        var service = Create([new FakeDatabaseProbe("mysql")], Substitute.For<IRedisProbe>());

        await Assert.ThrowsAsync<ServiceException>(() => service.ProbeVectorStoreAsync(
            new DbSpec("mysql", "127.0.0.1", 3306, "mud", "root", "pwd", false),
            new VectorStoreSpec("milvus", string.Empty, string.Empty, null), CancellationToken.None));
    }

    [Fact]
    public async Task 向量探测应委托对应探针并回传其结论()
    {
        var qdrant = new FakeVectorProbe(AiVectorStoreOptions.Qdrant)
        {
            Result = new VectorStoreProbeResult(false, "无法连接 Qdrant 服务", "detail", "请检查网络。",
                AiVectorStoreOptions.Qdrant, false, null)
        };
        var service = Create([new FakeDatabaseProbe("mysql")], Substitute.For<IRedisProbe>(), [qdrant]);

        var result = await service.ProbeVectorStoreAsync(
            new DbSpec("mysql", "127.0.0.1", 3306, "mud", "root", "pwd", false),
            new VectorStoreSpec(AiVectorStoreOptions.Qdrant, string.Empty, "http://qdrant:6333", null),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("无法连接 Qdrant 服务", result.Message);
        Assert.Equal("detail", result.Detail);
    }

    [Fact]
    public async Task 内置向量存储在主库为PostgreSQL时应回报主库扩展徽标()
    {
        var pgvector = new FakeVectorProbe(AiVectorStoreOptions.PgVector)
        {
            DetectResult = new VectorExtensionInfo(true, "0.8.0", true, "0.8.0", 3)
        };
        var service = Create([new FakeDatabaseProbe("postgresql")], Substitute.For<IRedisProbe>(),
            [pgvector, new FakeVectorProbe(AiVectorStoreOptions.BuiltIn)]);

        var result = await service.ProbeVectorStoreAsync(
            new DbSpec("postgresql", "127.0.0.1", 5432, "mud", "postgres", "pwd", false),
            new VectorStoreSpec(AiVectorStoreOptions.BuiltIn, string.Empty, string.Empty, null),
            CancellationToken.None);

        Assert.True(result.ExtensionDetected);
        Assert.Equal("0.8.0", result.ExtensionVersion);
        Assert.Contains("内置存储不依赖该扩展", result.Detail, StringComparison.Ordinal);
        Assert.Equal(1, pgvector.DetectCalls);
    }

    private static InstallProbeService Create(IEnumerable<IDatabaseProbe> probes, IRedisProbe redis,
        IEnumerable<IVectorStoreProbe>? vectors = null)
        => new(probes, redis, vectors ?? [new FakeVectorProbe(AiVectorStoreOptions.BuiltIn)],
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

    private sealed class FakeVectorProbe(string provider) : IVectorStoreProbe
    {
        public string Provider { get; } = provider;

        public int DetectCalls { get; private set; }

        public VectorExtensionInfo? DetectResult { get; set; } = new(false, null, false, null, 0);

        public VectorStoreProbeResult? Result { get; set; }

        public Task<VectorStoreProbeResult> ProbeAsync(VectorStoreSpec vectorStore, CancellationToken cancellationToken)
            => Task.FromResult(Result ?? new VectorStoreProbeResult(true, "连接正常", null, null, Provider, false, null));

        public Task<VectorExtensionInfo?> DetectExtensionAsync(DbSpec database, CancellationToken cancellationToken)
        {
            DetectCalls++;
            return Task.FromResult(DetectResult);
        }
    }
}
