using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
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
    public void 重排模型标识应归一化并限制长度()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        Assert.Null(knowledge.RerankModelKey);

        knowledge.ChangeRerankModel("  rerank-bge  ");
        Assert.Equal("rerank-bge", knowledge.RerankModelKey);

        knowledge.ChangeRerankModel("   ");
        Assert.Null(knowledge.RerankModelKey);
        Assert.Throws<DomainException>(() =>
            knowledge.ChangeRerankModel(new string('m', AiKnowledgeRow.MaxModelKeyLength + 1)));
    }

    [Fact]
    public async Task 新建知识库应校验并保存重排模型()
    {
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("embedding", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "embedding", "向量模型", AiModelTypes.Embedding, false, true, 60, 2));
        models.FindAsync("rerank-bge", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(2, "rerank-bge", "重排模型", AiModelTypes.Rerank, false, true, 60, 0));
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.ExistsByNameAsync("测试知识库", null, Arg.Any<CancellationToken>()).Returns(false);
        AiKnowledgeRow? saved = null;
        repository.AddAsync(Arg.Do<AiKnowledgeRow>(row => saved = row), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var handler = new AddAiKnowledgeCommandHandler(repository, models, new StubUser(7),
            CreateCodeGenerator(), Options.Create(new AiRagOptions()));

        await handler.Handle(new AddAiKnowledgeCommand(new AiKnowledgeBo
        {
            Name = "测试知识库",
            EmbeddingModelKey = "embedding",
            RerankModelKey = " rerank-bge "
        }), default);

        Assert.Equal("rerank-bge", saved!.RerankModelKey);
        Assert.False(string.IsNullOrWhiteSpace(saved.Code));
    }

    [Fact]
    public async Task 新建知识库应拒绝不存在或类型不符的重排模型()
    {
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("embedding", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "embedding", "向量模型", AiModelTypes.Embedding, false, true, 60, 2));
        models.FindAsync("rerank-bge", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(2, "rerank-bge", "重排模型", AiModelTypes.Rerank, false, false, 60, 0));
        var repository = Substitute.For<IAiKnowledgeRepository>();
        var handler = new AddAiKnowledgeCommandHandler(repository, models, new StubUser(7),
            CreateCodeGenerator(), Options.Create(new AiRagOptions()));

        // 未配置/停用模型
        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new AddAiKnowledgeCommand(new AiKnowledgeBo
            {
                Name = "未配置库", EmbeddingModelKey = "embedding", RerankModelKey = "missing"
            }), default));
        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new AddAiKnowledgeCommand(new AiKnowledgeBo
            {
                Name = "停用库", EmbeddingModelKey = "embedding", RerankModelKey = "rerank-bge"
            }), default));
        // 类型不符（Embedding 当重排）
        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new AddAiKnowledgeCommand(new AiKnowledgeBo
            {
                Name = "类型不符库", EmbeddingModelKey = "embedding", RerankModelKey = "embedding"
            }), default));

        await repository.DidNotReceive().AddAsync(Arg.Any<AiKnowledgeRow>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 直传文档应落空源文档标识且拒绝非正源文档号()
    {
        var direct = AiKnowledgeDocument.Create(1, 2, "直传.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        Assert.Null(direct.SourceDocumentId);

        var imported = AiKnowledgeDocument.Create(1, 2, "导入.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}", 5);
        Assert.Equal(5, imported.SourceDocumentId);

        Assert.Throws<DomainException>(() => AiKnowledgeDocument.Create(1, 2, "零.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}", 0));
        Assert.Throws<DomainException>(() => AiKnowledgeDocument.Create(1, 2, "负.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}", -1));
        Assert.Throws<DomainException>(() => AiKnowledgeDocument.Create(1, 2, "无码.txt", "text/plain", 10, 1, ""));
    }

    [Fact]
    public async Task 删除直传文档应清理其独占的OSS文件()
    {
        var document = AiKnowledgeDocument.Create(100, 7001, "直传.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = 9001;
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetDocumentAsync(9001, Arg.Any<CancellationToken>()).Returns(document);
        repository.DeleteDocumentAsync(100, 9001, Arg.Any<CancellationToken>()).Returns(true);
        var fileStore = Substitute.For<MudAdmin.Api.Contracts.Ai.IKnowledgeFileStore>();
        var handler = new DeleteAiKnowledgeDocumentCommandHandler(repository,
            Substitute.For<IAiKnowledgeAccessGuard>(), fileStore,
            NullLogger<DeleteAiKnowledgeDocumentCommandHandler>.Instance);

        Assert.True(await handler.Handle(new DeleteAiKnowledgeDocumentCommand(100, 9001), default));
        await fileStore.Received(1).DeleteAsync(7001, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除文档中心导入的文档不应清理其OSS文件()
    {
        var document = AiKnowledgeDocument.Create(100, 7002, "导入.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}", 910);
        document.Id = 9002;
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetDocumentAsync(9002, Arg.Any<CancellationToken>()).Returns(document);
        repository.DeleteDocumentAsync(100, 9002, Arg.Any<CancellationToken>()).Returns(true);
        var fileStore = Substitute.For<MudAdmin.Api.Contracts.Ai.IKnowledgeFileStore>();
        var handler = new DeleteAiKnowledgeDocumentCommandHandler(repository,
            Substitute.For<IAiKnowledgeAccessGuard>(), fileStore,
            NullLogger<DeleteAiKnowledgeDocumentCommandHandler>.Instance);

        Assert.True(await handler.Handle(new DeleteAiKnowledgeDocumentCommand(100, 9002), default));
        await fileStore.DidNotReceive().DeleteAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 更换向量模型前应拒绝仍被有效版本引用的知识库()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "old-model", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        repository.UpdateAsync(Arg.Any<AiKnowledgeRow>(), true, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("new-model", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "new-model", "新模型", AiModelTypes.Embedding, false, true, 60, 2));
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 0, 1, 0, [], [], [])
            });
        var handler = new UpdateAiKnowledgeCommandHandler(repository, models, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System, Options.Create(new AiRagOptions()));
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

        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 0, 0, 0, [], [], [])
            });
        Assert.Equal(100, await handler.Handle(command, default));
        await repository.Received(1).UpdateAsync(Arg.Any<AiKnowledgeRow>(), true, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 停用知识库应阻断草稿或已发布引用且不清理授权()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        repository.UpdateAsync(Arg.Any<AiKnowledgeRow>(), false, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>()).Returns(true);
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 1, 0, 0, [], [], [])
            });
        var handler = new SetAiKnowledgeStatusCommandHandler(repository,
            Substitute.For<IAiKnowledgeAccessGuard>(), references, TimeProvider.System);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SetAiKnowledgeStatusCommand(100, 1, false), default));

        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 0, 0, 2, [], [], [])
            });
        Assert.Equal(100, await handler.Handle(new SetAiKnowledgeStatusCommand(100, 1, false), default));
        await repository.Received(1).UpdateAsync(Arg.Any<AiKnowledgeRow>(), false, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除仅有归档引用的知识库应保留归档引用并清理直传OSS()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        repository.DeleteAsync(Arg.Any<AiKnowledgeRow>(), Arg.Any<CancellationToken>()).Returns(true);
        repository.ListDirectDocumentOssIdsAsync(100, Arg.Any<CancellationToken>()).Returns([55L]);
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 0, 0, 1, [], [], [])
            });
        var grants = Substitute.For<IResourceGrantService>();
        var fileStore = Substitute.For<MudAdmin.Api.Contracts.Ai.IKnowledgeFileStore>();
        var handler = new DeleteAiKnowledgeCommandHandler(repository, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), grants, fileStore,
            NullLogger<DeleteAiKnowledgeCommandHandler>.Instance);

        Assert.True(await handler.Handle(new DeleteAiKnowledgeCommand(100, 1), default));
        await repository.Received(1).DeleteAsync(Arg.Any<AiKnowledgeRow>(), Arg.Any<CancellationToken>());
        await fileStore.Received(1).DeleteAsync(55, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除存在草稿引用的知识库应拒绝且不删除()
    {
        var knowledge = AiKnowledgeRow.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var repository = Substitute.For<IAiKnowledgeRepository>();
        repository.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 1, 0, 0, [], [], [])
            });
        var handler = new DeleteAiKnowledgeCommandHandler(repository, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), Substitute.For<IResourceGrantService>(),
            Substitute.For<MudAdmin.Api.Contracts.Ai.IKnowledgeFileStore>(),
            NullLogger<DeleteAiKnowledgeCommandHandler>.Instance);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteAiKnowledgeCommand(100, 1), default));
        await repository.DidNotReceive().DeleteAsync(Arg.Any<AiKnowledgeRow>(), Arg.Any<CancellationToken>());
    }

    private static IBillCodeGenerator CreateCodeGenerator()
    {
        var generator = Substitute.For<IBillCodeGenerator>();
        generator.NextAsync(Arg.Any<BillCodeRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => new BillCodeResult($"T{Guid.NewGuid():N}", "KB", "2026", 1,
                DateTimeOffset.UtcNow));
        return generator;
    }

    private sealed class StubUser(long userId) : MudAdmin.Api.Contracts.Context.ICurrentUser
    {
        public MudAdmin.Api.Contracts.Models.LoginUser? LoginUser { get; } = new() { UserId = userId };
    }
}
