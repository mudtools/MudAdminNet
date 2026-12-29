using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;
using System.Reflection;

namespace MudAdmin.Modules.AiKnowledge.Tests.Modules;

public sealed class AiKnowledgeModuleTests
{
    [Fact]
    public void 模块应绑定部署级RAG与向量存储配置()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Rag:ChunkTargetChars"] = "320",
            ["Ai:Rag:IndexLeaseMinutes"] = "8",
            ["Ai:VectorStore:CollectionPrefix"] = "rag_test"
        }).Build();
        var services = new ServiceCollection();
        services.AddMudAdminAiKnowledgeModule(configuration);
        using var provider = services.BuildServiceProvider();

        var rag = provider.GetRequiredService<IOptions<AiRagOptions>>().Value;
        var vectors = provider.GetRequiredService<IOptions<AiVectorStoreOptions>>().Value;

        Assert.Equal(320, rag.ChunkTargetChars);
        Assert.Equal(8, rag.IndexLeaseMinutes);
        Assert.Equal(AiVectorStoreOptions.BuiltIn, vectors.Provider);
        Assert.Equal("rag_test", vectors.CollectionPrefix);
    }

    [Fact]
    public async Task 知识库管线应在ValidateOnBuild与ValidateScopes下完整解析()
    {
        using var provider = BuildProvider(out var stubbed);

        Assert.NotEmpty(stubbed);
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;
        Assert.NotNull(sp.GetRequiredService<AiKnowledgeIndexer>());
        Assert.NotNull(sp.GetRequiredService<AiKnowledgeRetriever>());
        Assert.NotNull(sp.GetRequiredService<IAiKnowledgePreviewer>());
        Assert.NotNull(sp.GetRequiredService<IKnowledgeRetriever>());
        Assert.NotNull(sp.GetRequiredService<AiKnowledgeIndexingPipeline>());
        Assert.NotNull(sp.GetRequiredService<AiKnowledgeRetrievalPipeline>());
        foreach (var stage in new[]
                 {
                     typeof(IndexLeaseCoordinator), typeof(IndexDocumentPreparer), typeof(IndexChunkBuilder),
                     typeof(IndexEnrichmentPipeline), typeof(IndexEmbeddingService), typeof(IndexVectorPublisher),
                     typeof(IndexProgressReporter), typeof(RetrievalTargetPreparer), typeof(QueryEmbeddingService),
                     typeof(AiKnowledgeRecallService), typeof(AiKnowledgeRecallOrchestrator),
                     typeof(AiKnowledgePostRetrievalPipeline), typeof(AiKnowledgeKnnRefiner),
                     typeof(RetrievalCitationAssembler), typeof(AiKnowledgePreviewMapper)
                 })
        {
            Assert.NotNull(sp.GetRequiredService(stage));
        }

        await Task.CompletedTask;
    }

    [Fact]
    public async Task 对话检索器与预览器应按独立Scoped门面解析()
    {
        using var provider = BuildProvider(out _);
        using var scope = provider.CreateScope();
        using var otherScope = provider.CreateScope();
        var sp = scope.ServiceProvider;

        var retriever = sp.GetRequiredService<IKnowledgeRetriever>();
        var previewer = sp.GetRequiredService<IAiKnowledgePreviewer>();

        Assert.IsType<AiKnowledgeRetriever>(retriever);
        Assert.IsType<AiKnowledgePreviewer>(previewer);
        Assert.NotSame(retriever, previewer);
        Assert.Same(retriever, sp.GetRequiredService<IKnowledgeRetriever>());
        Assert.Same(previewer, sp.GetRequiredService<IAiKnowledgePreviewer>());
        Assert.NotSame(retriever, otherScope.ServiceProvider.GetRequiredService<IKnowledgeRetriever>());
        await Task.CompletedTask;
    }

    private static ServiceProvider BuildProvider(out List<Type> stubbed)
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:VectorStore:Provider"] = AiVectorStoreOptions.BuiltIn
        }).Build();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddOptions();
        services.AddLogging();
        services.AddMudAdminAiKnowledgeModule(configuration);
        stubbed = AddMissingStubs(services);
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

    /// <summary>递归补齐未注册的接口端口替身，让 ValidateOnBuild 真实校验全部生产实现。</summary>
    private static List<Type> AddMissingStubs(IServiceCollection services)
    {
        var stubbed = new List<Type>();
        var processed = new HashSet<Type>();
        var queued = new Queue<Type>(services
            .Where(descriptor => descriptor.ImplementationType is not null)
            .Select(descriptor => descriptor.ImplementationType!));
        while (queued.Count > 0)
        {
            var implementation = queued.Dequeue();
            if (!processed.Add(implementation))
            {
                continue;
            }

            foreach (var constructor in implementation.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    var dependency = parameter.ParameterType;
                    if (IsAvailable(services, dependency) || !CanStub(dependency))
                    {
                        continue;
                    }

                    var substitute = Substitute.For([dependency], []);
                    services.Add(ServiceDescriptor.Singleton(dependency, _ => substitute));
                    stubbed.Add(dependency);
                }
            }
        }

        return stubbed;
    }

    private static bool IsAvailable(IServiceCollection services, Type type)
    {
        if (type.IsPrimitive || type == typeof(string) || type.IsArray || type.IsValueType
            || type == typeof(IServiceProvider))
        {
            return false;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return true;
        }

        return services.Any(descriptor => descriptor.ServiceType == type
            || (type.IsGenericType && !type.IsGenericTypeDefinition
                && descriptor.ServiceType == type.GetGenericTypeDefinition()));
    }

    private static bool CanStub(Type type)
        => (type.IsInterface || (type.IsAbstract && type.IsClass))
           && type != typeof(MulticastDelegate)
           && !type.IsGenericTypeDefinition
           && !type.ContainsGenericParameters
           && !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>));
}
