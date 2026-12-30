using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Domain;

/// <summary>
/// 库级 Claim 编译开关三态覆盖与全链行为：领域变更、通用更新拒绝、编译设置强 CAS 与整库强制重编。
/// </summary>
public sealed class AiKnowledgeClaimsEnabledTests
{
    [Fact]
    public void 领域开关应支持三态覆盖且不被通用设置清除()
    {
        var entity = AiKnowledgeBase.Create("测试库", null, "embedding", 1, "K100");
        Assert.Null(entity.ClaimsEnabled);

        Assert.True(entity.ChangeClaimsEnabled(true));
        Assert.False(entity.ChangeClaimsEnabled(true));
        Assert.True(entity.ChangeClaimsEnabled(false));
        Assert.False(entity.ClaimsEnabled);

        entity.ApplySettings(new AiKnowledgeBo());
        Assert.False(entity.ClaimsEnabled);

        entity.ApplyCompileSettings(new AiKnowledgeBo { ClaimsEnabled = null });
        Assert.Null(entity.ClaimsEnabled);
    }

    [Fact]
    public async Task 通用更新携带Claim开关应拒绝且不写库()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, "K100");
        knowledge.Id = 100;
        knowledge.Version = 1;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        var models = Substitute.For<IAiModelCatalog>();
        models.FindAsync("embedding", Arg.Any<CancellationToken>())
            .Returns(new AiModelCatalogItem(1, "embedding", "向量模型", AiModelTypes.Embedding, false, true, 60, 2));
        var handler = new UpdateAiKnowledgeCommandHandler(store, models, Substitute.For<IAiAgentKnowledgeStore>(),
            Substitute.For<IAiKnowledgeAccessGuard>(), TimeProvider.System, Options.Create(new AiRagOptions()));

        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new UpdateAiKnowledgeCommand(new AiKnowledgeUpdateBo
            {
                Id = 100,
                Version = 1,
                Name = "测试知识库",
                EmbeddingModelKey = "embedding",
                ClaimsEnabled = true
            }), default));

        await store.DidNotReceive().UpdateAsync(Arg.Any<AiKnowledgeBase>(), Arg.Any<bool>(),
            Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(null, true, false, true)]
    [InlineData(false, false, false, false)]
    public async Task 编译设置Claim开关变更触发整库强制重编且未变化不重编(
        bool? submitted, bool initial, bool expectedEffective, bool expectRecompile)
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, "K100");
        knowledge.Id = 100;
        knowledge.Version = 1;
        knowledge.ClaimsEnabled = initial;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        store.UpdateAsync(Arg.Any<AiKnowledgeBase>(), false, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var compileStore = Substitute.For<IAiKnowledgeCompileStore>();
        var queueStore = Substitute.For<IAiKnowledgeCompileQueueStore>();
        queueStore.ListReadyTargetsAsync(100, Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeCompileDocumentTarget(100, 200, 1)]);
        var rag = new AiRagOptions
        {
            Compile = new AiRagCompileOptions
            {
                Enabled = true,
                Claims = new AiRagCompileClaimOptions { Enabled = false }
            }
        };
        var handler = new UpdateAiKnowledgeCompileSettingsCommandHandler(store, compileStore, queueStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), Options.Create(rag), TimeProvider.System);

        var vo = await handler.Handle(
            new UpdateAiKnowledgeCompileSettingsCommand(100, 1, null, null, submitted), default);

        Assert.Equal(expectedEffective, vo.ClaimsEnabled);
        Assert.Equal(submitted, knowledge.ClaimsEnabled);
        if (expectRecompile)
        {
            await queueStore.Received(1).RequestManyAsync(Arg.Is<IReadOnlyList<CompileEnqueueIntent>>(
                    intents => intents.Count == 1 && intents[0].Force && intents[0].DocumentId == 200),
                Arg.Any<CancellationToken>());
        }
        else
        {
            await queueStore.DidNotReceive().RequestManyAsync(
                Arg.Any<IReadOnlyList<CompileEnqueueIntent>>(), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task 编译设置读取应返回库级覆盖或全局默认()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, "embedding", 1, "K100");
        knowledge.ClaimsEnabled = true;
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(100, Arg.Any<CancellationToken>()).Returns(knowledge);
        var rag = Options.Create(new AiRagOptions
        {
            Compile = new AiRagCompileOptions { Claims = new AiRagCompileClaimOptions { Enabled = false } }
        });
        var handler = new GetAiKnowledgeCompileSettingsQueryHandler(store,
            Substitute.For<IAiKnowledgeAccessGuard>(), rag);

        var overridden = await handler.Handle(new GetAiKnowledgeCompileSettingsQuery(100), default);
        Assert.True(overridden.ClaimsEnabled);

        knowledge.ClaimsEnabled = null;
        var fallback = await handler.Handle(new GetAiKnowledgeCompileSettingsQuery(100), default);
        Assert.False(fallback.ClaimsEnabled);
    }
}
