using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests;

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
}

public sealed class AiKnowledgeCommandTests
{
    [Fact]
    public async Task 更换向量模型前应拒绝仍被有效版本引用的知识库()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "old-model", 1);
        knowledge.Id = 100;
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        repository.UpdateAsync(Arg.Any<AiKnowledgeRow>(), true, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("new-model", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "new-model", "新模型", AiModelTypes.Embedding, false, true, 60, 2));
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.IsReferencedAsync(100, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new UpdateAiKnowledgeCommandHandler(repository, models, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System);
        var command = new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
        {
            Id = 100,
            Version = 1,
            Name = "测试知识库",
            EmbeddingModelKey = "new-model"
        });

        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(command, default));
        await repository.DidNotReceive().UpdateAsync(Arg.Any<AiKnowledgeRow>(), Arg.Any<bool>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());

        references.IsReferencedAsync(100, Arg.Any<CancellationToken>()).Returns(false);
        Assert.Equal(100, await handler.Handle(command, default));
        await repository.Received(1).UpdateAsync(Arg.Any<AiKnowledgeRow>(), true, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 停用知识库应清理资源授权而启用不清理()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "embedding", 1);
        knowledge.Id = 100;
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        repository.UpdateAsync(Arg.Any<AiKnowledgeRow>(), false, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>()).Returns(true);
        var grants = Substitute.For<IResourceGrantService>();
        var handler = new SetAiKnowledgeStatusCommandHandler(repository,
            Substitute.For<IAiKnowledgeAccessGuard>(), grants, TimeProvider.System);

        Assert.Equal(100, await handler.Handle(new SetAiKnowledgeStatusCommand(100, 1, false), default));
        await grants.Received(1).DeleteAsync(AiKnowledgeResourceAccess.ResourceType,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 100 })), Arg.Any<CancellationToken>());

        grants.ClearReceivedCalls();
        Assert.Equal(100, await handler.Handle(new SetAiKnowledgeStatusCommand(100, 1, true), default));
        await grants.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }
}
