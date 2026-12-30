using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Modules;

public sealed class AiKnowledgeCommandTests
{
    [Fact]
    public void 重排模型标识应归一化并限制长度()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        Assert.Null(knowledge.RerankModelKey);

        knowledge.ChangeRerankModel("  rerank-bge  ");
        Assert.Equal("rerank-bge", knowledge.RerankModelKey);

        knowledge.ChangeRerankModel("   ");
        Assert.Null(knowledge.RerankModelKey);
        Assert.Throws<DomainException>(() =>
            knowledge.ChangeRerankModel(new string('m', AiKnowledgeBase.MaxModelKeyLength + 1)));
    }

    [Fact]
    public async Task 新建知识库应校验并保存重排模型()
    {
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("embedding", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "embedding", "向量模型", AiModelTypes.Embedding, false, true, 60, 2));
        models.FindAsync("rerank-bge", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(2, "rerank-bge", "重排模型", AiModelTypes.Rerank, false, true, 60, 0));
        var store = Substitute.For<IAiKnowledgeStore>();
        store.ExistsByNameAsync("测试知识库", null, Arg.Any<CancellationToken>()).Returns(false);
        AiKnowledgeBase? saved = null;
        store.AddAsync(Arg.Do<AiKnowledgeBase>(row => saved = row), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var handler = new AddAiKnowledgeCommandHandler(store, models, new StubUser(7),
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
        var store = Substitute.For<IAiKnowledgeStore>();
        var handler = new AddAiKnowledgeCommandHandler(store, models, new StubUser(7),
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

        await store.DidNotReceive().AddAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<CancellationToken>());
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
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        documentStore.GetDocumentAsync(9001, Arg.Any<CancellationToken>()).Returns(document);
        documentStore.DeleteDocumentAsync(100, 9001, Arg.Any<CancellationToken>()).Returns(true);
        var fileStore = Substitute.For<MudAdmin.Api.Contracts.AI.IKnowledgeFileStore>();
        var compileStore = Substitute.For<IAiKnowledgeCompileStore>();
        var handler = new DeleteAiKnowledgeDocumentCommandHandler(documentStore, compileStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), fileStore,
            NullLogger<DeleteAiKnowledgeDocumentCommandHandler>.Instance);

        Assert.True(await handler.Handle(new DeleteAiKnowledgeDocumentCommand(100, 9001), default));
        await compileStore.Received(1).PurgeAsync(100, 9001, Arg.Any<CancellationToken>());
        await fileStore.Received(1).DeleteAsync(7001, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除文档中心导入的文档不应清理其OSS文件()
    {
        var document = AiKnowledgeDocument.Create(100, 7002, "导入.txt", "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}", 910);
        document.Id = 9002;
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        documentStore.GetDocumentAsync(9002, Arg.Any<CancellationToken>()).Returns(document);
        documentStore.DeleteDocumentAsync(100, 9002, Arg.Any<CancellationToken>()).Returns(true);
        var fileStore = Substitute.For<MudAdmin.Api.Contracts.AI.IKnowledgeFileStore>();
        var compileStore = Substitute.For<IAiKnowledgeCompileStore>();
        var handler = new DeleteAiKnowledgeDocumentCommandHandler(documentStore, compileStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), fileStore,
            NullLogger<DeleteAiKnowledgeDocumentCommandHandler>.Instance);

        Assert.True(await handler.Handle(new DeleteAiKnowledgeDocumentCommand(100, 9002), default));
        await compileStore.Received(1).PurgeAsync(100, 9002, Arg.Any<CancellationToken>());
        await fileStore.DidNotReceive().DeleteAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除文档应级联清理媒体元数据中的附件与缩略图()
    {
        var document = AiKnowledgeDocument.Create(100, 7003, "图纸.pdf", "application/pdf", 10, 1,
            $"T{Guid.NewGuid():N}");
        document.Id = 9003;
        document.MediaMetaJson = new AiKnowledgeMediaMeta(AiKnowledgeMediaMeta.CurrentSchemaVersion,
            [new AiKnowledgeAttachmentMeta("附件.txt", 5, "sha256", 8001, "text/plain")],
            [8002]).ToJson();
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        documentStore.GetDocumentAsync(9003, Arg.Any<CancellationToken>()).Returns(document);
        documentStore.DeleteDocumentAsync(100, 9003, Arg.Any<CancellationToken>()).Returns(true);
        var fileStore = Substitute.For<MudAdmin.Api.Contracts.AI.IKnowledgeFileStore>();
        var compileStore = Substitute.For<IAiKnowledgeCompileStore>();
        var handler = new DeleteAiKnowledgeDocumentCommandHandler(documentStore, compileStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), fileStore,
            NullLogger<DeleteAiKnowledgeDocumentCommandHandler>.Instance);

        Assert.True(await handler.Handle(new DeleteAiKnowledgeDocumentCommand(100, 9003), default));
        await compileStore.Received(1).PurgeAsync(100, 9003, Arg.Any<CancellationToken>());

        await fileStore.Received(1).DeleteAsync(8001, Arg.Any<CancellationToken>());
        await fileStore.Received(1).DeleteAsync(8002, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 更换向量模型前应拒绝仍被有效版本引用的知识库()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "old-model", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), true, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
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
        var handler = new UpdateAiKnowledgeCommandHandler(store, models, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System, Options.Create(new AiRagOptions()));
        var command = new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
        {
            Id = 100,
            Version = 1,
            Name = "测试知识库",
            EmbeddingModelKey = "new-model"
        });

        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(command, default));
        await store.DidNotReceive().UpdateAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<bool>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());

        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 0, 0, 0, [], [], [])
            });
        Assert.Equal(100, await handler.Handle(command, default));
        await store.Received(1).UpdateAsync(Arg.Any<AiKnowledgeBase>(), true, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 停用知识库应阻断草稿或已发布引用且不清理授权()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), false, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>()).Returns(true);
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 1, 0, 0, [], [], [])
            });
        var handler = new SetAiKnowledgeStatusCommandHandler(store,
            Substitute.For<IAiKnowledgeAccessGuard>(), references, TimeProvider.System);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SetAiKnowledgeStatusCommand(100, 1, false), default));

        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 0, 0, 2, [], [], [])
            });
        Assert.Equal(100, await handler.Handle(new SetAiKnowledgeStatusCommand(100, 1, false), default));
        await store.Received(1).UpdateAsync(Arg.Any<AiKnowledgeBase>(), false, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除仅有归档引用的知识库应保留归档引用并清理直传OSS()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var store = Substitute.For<IAiKnowledgeStore>();
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.DeleteAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<CancellationToken>()).Returns(true);
        documentStore.ListDirectDocumentOssIdsAsync(100, Arg.Any<CancellationToken>()).Returns([55L]);
        documentStore.ListKnowledgeMediaOssIdsAsync(100, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeMediaOssIds([66L, 67L], []));
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 0, 0, 1, [], [], [])
            });
        var grants = Substitute.For<IResourceGrantService>();
        var fileStore = Substitute.For<MudAdmin.Api.Contracts.AI.IKnowledgeFileStore>();
        var handler = new DeleteAiKnowledgeCommandHandler(store, documentStore, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), grants, fileStore,
            NullLogger<DeleteAiKnowledgeCommandHandler>.Instance);

        Assert.True(await handler.Handle(new DeleteAiKnowledgeCommand(100, 1), default));
        await store.Received(1).DeleteAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<CancellationToken>());
        await fileStore.Received(1).DeleteAsync(55, Arg.Any<CancellationToken>());
        // 附件与多模态缩略图对象随库级联清理，避免孤儿对象
        await fileStore.Received(1).DeleteAsync(66, Arg.Any<CancellationToken>());
        await fileStore.Received(1).DeleteAsync(67, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除知识库应在删除前读取媒体清单避免物理删除后取不到()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var store = Substitute.For<IAiKnowledgeStore>();
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.DeleteAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<CancellationToken>()).Returns(false);
        documentStore.ListKnowledgeMediaOssIdsAsync(100, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeMediaOssIds([66L], []));
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 0, 0, 0, [], [], [])
            });
        var handler = new DeleteAiKnowledgeCommandHandler(store, documentStore, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), Substitute.For<IResourceGrantService>(),
            Substitute.For<MudAdmin.Api.Contracts.AI.IKnowledgeFileStore>(),
            NullLogger<DeleteAiKnowledgeCommandHandler>.Instance);

        Assert.False(await handler.Handle(new DeleteAiKnowledgeCommand(100, 1), default));
        await documentStore.Received(1).ListKnowledgeMediaOssIdsAsync(100, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除存在草稿引用的知识库应拒绝且不删除()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        references.GetReferenceSummariesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<long, AiKnowledgeReferenceSummary>
            {
                [100] = new(100, 1, 0, 0, [], [], [])
            });
        var handler = new DeleteAiKnowledgeCommandHandler(store, Substitute.For<IAiKnowledgeDocumentStore>(),
            references, Substitute.For<IAiKnowledgeAccessGuard>(), Substitute.For<IResourceGrantService>(),
            Substitute.For<MudAdmin.Api.Contracts.AI.IKnowledgeFileStore>(),
            NullLogger<DeleteAiKnowledgeCommandHandler>.Instance);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteAiKnowledgeCommand(100, 1), default));
        await store.DidNotReceive().DeleteAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 通用更新应拒绝夹带图谱本体开关且不落库()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("embedding", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "embedding", "向量模型", AiModelTypes.Embedding, false, true, 60, 2));
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        var handler = new UpdateAiKnowledgeCommandHandler(store, models, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System, Options.Create(new AiRagOptions()));

        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
            {
                Id = 100,
                Version = 1,
                Name = "测试知识库",
                EmbeddingModelKey = "embedding",
                GraphEnabled = true,
                OntologyEnabled = false
            }), default));

        await store.DidNotReceive().UpdateAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<bool>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 通用更新不得静默清除既有图谱本体覆盖()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        knowledge.ChangeGraphEnabled(true);
        knowledge.ChangeOntologyEnabled(false);
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        AiKnowledgeBase? saved = null;
        store.UpdateAsync(Arg.Do<AiKnowledgeBase>(row => saved = row), Arg.Any<bool>(),
                Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("embedding", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "embedding", "向量模型", AiModelTypes.Embedding, false, true, 60, 2));
        var references = Substitute.For<IAiAgentKnowledgeStore>();
        var handler = new UpdateAiKnowledgeCommandHandler(store, models, references,
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System, Options.Create(new AiRagOptions()));

        Assert.Equal(100, await handler.Handle(new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
        {
            Id = 100,
            Version = 1,
            Name = "测试知识库",
            EmbeddingModelKey = "embedding"
        }), default));

        Assert.NotNull(saved);
        Assert.True(saved!.GraphEnabled);
        Assert.False(saved.OntologyEnabled);
    }

    [Fact]
    public async Task 编译设置开关变化应保存后整库强制重编()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), false, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var compileStore = Substitute.For<IAiKnowledgeCompileStore>();
        var queueStore = Substitute.For<IAiKnowledgeCompileQueueStore>();
        queueStore.ListReadyTargetsAsync(100, Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeCompileDocumentTarget(100, 200, 1)]);
        var handler = new UpdateAiKnowledgeCompileSettingsCommandHandler(store, compileStore, queueStore,
            Substitute.For<IAiKnowledgeAccessGuard>(),
            Options.Create(new AiRagOptions { Compile = new AiRagCompileOptions { Enabled = true } }),
            TimeProvider.System);

        var vo = await handler.Handle(
            new UpdateAiKnowledgeCompileSettingsCommand(100, 1, GraphEnabled: true, OntologyEnabled: null), default);

        Assert.True(vo.GraphEnabled);
        await store.Received(1).UpdateAsync(Arg.Any<AiKnowledgeBase>(), false, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
        await queueStore.Received(1).RequestManyAsync(Arg.Is<IReadOnlyList<CompileEnqueueIntent>>(
                intents => intents.Count == 1 && intents[0].Force),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 编译设置并发冲突应拒绝且不触发重编()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), false, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var compileStore = Substitute.For<IAiKnowledgeCompileStore>();
        var queueStore = Substitute.For<IAiKnowledgeCompileQueueStore>();
        var handler = new UpdateAiKnowledgeCompileSettingsCommandHandler(store, compileStore, queueStore,
            Substitute.For<IAiKnowledgeAccessGuard>(),
            Options.Create(new AiRagOptions { Compile = new AiRagCompileOptions { Enabled = true } }),
            TimeProvider.System);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(async () => await handler.Handle(
            new UpdateAiKnowledgeCompileSettingsCommand(100, 1, GraphEnabled: true, OntologyEnabled: null),
            default));

        await queueStore.DidNotReceive().RequestManyAsync(Arg.Any<IReadOnlyList<CompileEnqueueIntent>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 编译设置传null应清除库级覆盖并回传全局默认()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = 100;
        knowledge.ChangeCompileEnabled(false);
        knowledge.ChangeGraphEnabled(true);
        knowledge.ChangeOntologyEnabled(true);
        knowledge.ChangeClaimsEnabled(false);
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), false, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var compileStore = Substitute.For<IAiKnowledgeCompileStore>();
        var queueStore = Substitute.For<IAiKnowledgeCompileQueueStore>();
        queueStore.ListReadyTargetsAsync(100, Arg.Any<CancellationToken>()).Returns([]);
        var options = Options.Create(new AiRagOptions
        {
            Compile = new AiRagCompileOptions
            {
                Claims = new AiRagCompileClaimOptions { Enabled = true },
                Enabled = true,
                GraphEnabled = true,
                OntologyEnabled = false,
            },
        });
        var handler = new UpdateAiKnowledgeCompileSettingsCommandHandler(store, compileStore, queueStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), options, TimeProvider.System);

        var vo = await handler.Handle(
            new UpdateAiKnowledgeCompileSettingsCommand(100, 1,
                GraphEnabled: null, OntologyEnabled: null, ClaimsEnabled: null, CompileEnabled: null),
            default);

        Assert.True(vo.CompileEnabled);
        Assert.True(vo.GlobalCompileEnabled);
        Assert.False(vo.CompileOverridden);
        Assert.True(vo.GraphEnabled);
        Assert.False(vo.GraphOverridden);
        Assert.True(vo.GlobalGraphEnabled);
        Assert.False(vo.OntologyEnabled);
        Assert.False(vo.OntologyOverridden);
        Assert.True(vo.ClaimsEnabled);
        Assert.False(vo.ClaimsOverridden);
        Assert.True(vo.GlobalClaimsEnabled);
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
        public MudAdmin.Api.Contracts.Context.LoginUser? LoginUser { get; } = new() { UserId = userId };
    }
}
