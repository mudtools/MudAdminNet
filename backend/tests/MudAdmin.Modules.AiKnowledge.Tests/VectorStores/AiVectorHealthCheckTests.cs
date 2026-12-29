using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Persistence.VectorStores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Buffers.Binary;
using System.Globalization;

namespace MudAdmin.Modules.AiKnowledge.Tests.VectorStores;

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
