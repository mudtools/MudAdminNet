using System.Buffers.Binary;
using System.Globalization;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests;

public sealed class AiVectorProtocolTests
{
    private static readonly float[] UnitVector = [1f];

    [Fact]
    public void Float32编码应固定小端字节序()
    {
        var bytes = AiVectorCodec.Encode(new float[] { 1f, -2f, 0.5f }, 3);

        Assert.Equal(new byte[] { 0, 0, 128, 63, 0, 0, 0, 192, 0, 0, 0, 63 }, bytes);
        Assert.Equal(1f, BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(0, 4)));
        Assert.Equal(new float[] { 1f, -2f, 0.5f }, AiVectorCodec.Decode(bytes, 3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 空维度或负维度应拒绝(int dimension)
    {
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.Encode(UnitVector.AsMemory(), dimension));
    }

    [Fact]
    public void 非有限浮点与错误字节长度应拒绝()
    {
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.Encode(new float[] { float.NaN }.AsMemory(), 1));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.Encode(new float[] { float.PositiveInfinity }.AsMemory(), 1));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.Decode(new byte[3], 1));
    }

    [Fact]
    public void 集合标识应拒绝注入并限制长度()
    {
        Assert.Equal("safe_1", AiVectorCodec.ValidateCollection("safe_1", 3));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.ValidateCollection("safe;drop", 3));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.ValidateCollection(new string('a', 129), 3));
    }

    [Fact]
    public void 向量UUID应稳定且符合版本与变体位()
    {
        var first = AiVectorCodec.ToStableUuid("500:900");
        var second = AiVectorCodec.ToStableUuid("500:900");
        var bytes = first.ToByteArray();
        Assert.Equal(first, second);
        Assert.Equal(5, (bytes[6] >> 4) & 0x0f);
        Assert.Equal(2, bytes[8] >> 6);
    }

    [Fact]
    public void 内置向量标识应允许确定性目标前缀()
    {
        Assert.Equal(900, AiVectorCodec.GetBuiltInChunkId("500:900"));
        Assert.Throws<InvalidOperationException>(() => AiVectorCodec.GetBuiltInChunkId("500:bad"));
    }
}

public sealed class AiVectorHealthCheckTests
{
    [Fact]
    public async Task 健康检查只探测当前Provider且失败不回退()
    {
        var qdrant = Substitute.For<IVectorStore>();
        qdrant.Provider.Returns(AiVectorStoreOptions.Qdrant);
        qdrant.IsHealthyAsync(Arg.Any<CancellationToken>()).Returns(false);
        var builtIn = Substitute.For<IVectorStore>();
        builtIn.Provider.Returns(AiVectorStoreOptions.BuiltIn);
        var services = new ServiceCollection();
        services.AddOptions<AiVectorStoreOptions>().Configure(a => a.Provider = AiVectorStoreOptions.Qdrant);
        services.AddKeyedSingleton<IVectorStore>(AiVectorStoreOptions.Qdrant, qdrant);
        services.AddKeyedSingleton<IVectorStore>(AiVectorStoreOptions.BuiltIn, builtIn);
        services.AddScoped<AiVectorStoreHealthCheck>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<AiVectorStoreHealthCheck>()
            .CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        await builtIn.DidNotReceive().IsHealthyAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Resolver应按Key解析并拒绝代次目标串库()
    {
        var qdrant = Substitute.For<IVectorStore>();
        qdrant.Provider.Returns(AiVectorStoreOptions.Qdrant);
        var services = new ServiceCollection();
        services.AddOptions<AiVectorStoreOptions>().Configure(a => a.Provider = AiVectorStoreOptions.Qdrant);
        services.AddKeyedSingleton<IVectorStore>(AiVectorStoreOptions.Qdrant, qdrant);
        services.AddScoped<AiVectorStoreResolver>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var resolver = scope.ServiceProvider.GetRequiredService<AiVectorStoreResolver>();
        var target = new AiVectorTargetSnapshot(1, 2, 3, 1, 1, AiVectorStoreOptions.Qdrant, "collection", 3, "model");

        Assert.Same(qdrant, await resolver.ResolveAsync(target));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            resolver.ResolveAsync(target with { Provider = AiVectorStoreOptions.PgVector }));
    }

    [Fact]
    public void 模块应注册带双标签的vectorstore健康检查()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:VectorStore:Provider"] = AiVectorStoreOptions.BuiltIn
        }).Build();
        var services = new ServiceCollection();
        services.AddMudAdminAiKnowledgeModule(configuration);
        using var provider = services.BuildServiceProvider();

        var registration = Assert.Single(
            provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations,
            a => a.Name == "vectorstore");

        Assert.Equal(["ready", "vectorstore"], registration.Tags);
        using var scope = provider.CreateScope();
        Assert.IsType<AiVectorStoreHealthCheck>(registration.Factory(scope.ServiceProvider));
    }
}
