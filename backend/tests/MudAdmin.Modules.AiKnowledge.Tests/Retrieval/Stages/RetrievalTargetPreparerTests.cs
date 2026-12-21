using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval.Stages;

public sealed class RetrievalTargetPreparerTests
{
    private const long KnowledgeId = 100;

    [Fact]
    public async Task 知识库为空或问题为空时应直接返回空计划()
    {
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        var preparer = CreatePreparer(guard);

        Assert.Null(await preparer.PrepareAsync(Request(question: "   "), NoTrace(), CancellationToken.None));
        Assert.Null(await preparer.PrepareAsync(Request(knowledgeIds: []), NoTrace(), CancellationToken.None));
        await guard.DidNotReceive().ApplyVisibilityAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 阈值越界应抛出业务异常()
    {
        var preparer = CreatePreparer(Substitute.For<IAiKnowledgeAccessGuard>());
        var request = Request(threshold: 1.5);

        var exception = await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            preparer.PrepareAsync(request, NoTrace(), CancellationToken.None));
        Assert.Contains("阈值", exception.Message);
    }

    [Fact]
    public async Task 元数据过滤总开关关闭时应返回空并记录阶段()
    {
        using var db = new TestSqliteDatabase("target_preparer_meta");
        var guard = await CreateGuardAsync(db, ownerId: 7);
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListRetrievalSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeRetrievalSetting(KnowledgeId, null, null, false, """[{"key":"dept"}]""")]);
        readStore.ListRetrievalTargetsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([Target()]);
        var trace = new RetrievalTraceCollector();
        var request = Request() with
        {
            MetadataFilter = new AiMetadataFilter([new AiMetadataFilterCondition("dept", "=", "财务")])
        };
        var preparer = CreatePreparer(guard, readStore, HealthyCatalog(),
            rag: new AiRagOptions { MetadataFilterEnabled = false });

        var plan = await preparer.PrepareAsync(request, trace, CancellationToken.None);

        Assert.Null(plan);
        Assert.Contains(trace.Build().Stages,
            stage => stage.Stage == "metadata_filter" && stage.Note == "元数据过滤总开关已关闭");
    }

    [Fact]
    public async Task 库存不可用应拒绝检索()
    {
        using var db = new TestSqliteDatabase("target_preparer_health");
        var guard = await CreateGuardAsync(db, ownerId: 7);
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListRetrievalSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new AiKnowledgeHealth(KnowledgeId, "停用库", false, false, true, 2, 0, 0, 0, 0)]);

        var exception = await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            CreatePreparer(guard, readStore, catalog)
                .PrepareAsync(Request(), NoTrace(), CancellationToken.None));

        Assert.Contains("停用库", exception.Message);
    }

    [Fact]
    public async Task 仅可见知识库应进入计划且超限TopK应钳制告警不静默()
    {
        using var db = new TestSqliteDatabase("target_preparer_visible");
        var guard = await CreateGuardAsync(db, ownerId: 7);
        var readStore = Substitute.For<IAiKnowledgeRetrievalReadStore>();
        readStore.ListRetrievalSettingsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([
                new AiKnowledgeRetrievalSetting(KnowledgeId, 0.4, false),
                new AiKnowledgeRetrievalSetting(999, 0.9, true)
            ]);
        readStore.ListRetrievalTargetsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([Target()]);
        var request = Request(topK: new AiRagOptions().MaxRetrievalCandidates + 10);

        using var plan = await CreatePreparer(guard, readStore, HealthyCatalog())
            .PrepareAsync(request, NoTrace(), CancellationToken.None);

        Assert.NotNull(plan);
        Assert.Equal([KnowledgeId], plan!.VisibleKnowledgeIds);
        Assert.Equal(0.4, plan.WeightByKnowledge[KnowledgeId], 6);
        Assert.Equal(new AiRagOptions().MaxRetrievalCandidates, plan.TopK);
        Assert.Equal(KnowledgeId, Assert.Single(plan.KeywordKnowledgeIds));
    }

    private static async Task<IAiKnowledgeAccessGuard> CreateGuardAsync(TestSqliteDatabase db, long ownerId)
    {
        var row = AiKnowledgeRow.Create("可见库", null, "embedding", ownerId, $"T{Guid.NewGuid():N}");
        row.Id = KnowledgeId;
        await db.Fsql.Insert(row).ExecuteAffrowsAsync();
        return AiKnowledgeAccessGuardFactory.Create(db.Fsql, new FixedAiUser(ownerId));
    }

    private static RetrievalTargetPreparer CreatePreparer(IAiKnowledgeAccessGuard guard,
        IAiKnowledgeRetrievalReadStore? readStore = null, IAiKnowledgeCatalog? catalog = null,
        AiRagOptions? rag = null)
        => new(readStore ?? Substitute.For<IAiKnowledgeRetrievalReadStore>(), catalog ?? HealthyCatalog(), guard,
            Options.Create(rag ?? new AiRagOptions { HybridSearchEnabled = false }),
            NullLogger<RetrievalTargetPreparer>.Instance);

    private static IAiKnowledgeCatalog HealthyCatalog()
    {
        var catalog = Substitute.For<IAiKnowledgeCatalog>();
        catalog.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>([]));
        return catalog;
    }

    private static AiKnowledgeRetrievalTarget Target()
        => new(KnowledgeId, 200, 1, new AiVectorTargetSnapshot(400, KnowledgeId, 200, 1, 1,
            AiVectorStoreOptions.BuiltIn, "collection", 2, "embedding"));

    private static AiKnowledgeRetrievalRequest Request(string question = "问题",
        IReadOnlyList<long>? knowledgeIds = null, double threshold = 0.2, int topK = 5)
        => new(7, 100, 200, question, knowledgeIds ?? [KnowledgeId],
            new AiAgentKnowledgeConfig(Threshold: threshold, TopK: topK), 12_000);

    private static NoOpRetrievalTraceSink NoTrace() => NoOpRetrievalTraceSink.Instance;
}
