using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Compile;

/// <summary>
/// 编译执行器编排测试：digest 复用、抢占失败降级、三阶段产物落库与章节摘要回写、
/// 空分段失败分类、落库异常失败分类、编译开关关闭跳过。
/// </summary>
public sealed class AiKnowledgeCompileExecutorTests
{
    private static readonly long[] Ids =
        Enumerable.Range(1, 40).Select(index => (long)(1000 + index)).ToArray();

    [Fact]
    public async Task digest命中_复用既有产物不再写库()
    {
        var (executor, store, _) = Builder();
        var chunks = Chunks();
        var digest = AiKnowledgeCompileDigest.Compute(new AiKnowledgeCompileDigestInput(
            chunks, WikiSummaryEnabled: true, "ai", GraphEnabled: false, OntologyEnabled: false,
            ClaimsEnabled: false, GraphMergeEnabled: true));
        store.LoadChunksAsync(11, Arg.Any<CancellationToken>()).Returns(chunks);
        store.LoadStateAsync(1, 11, Arg.Any<CancellationToken>())
            .Returns(State(AiKnowledgeCompileStatus.Ready, digest));

        var result = await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Equal(AiKnowledgeCompileOutcome.Reused, result.Outcome);
        Assert.Equal(AiKnowledgeCompileStatus.Ready, result.Status);
        await store.DidNotReceive().CompleteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string?>(),
            Arg.Any<AiKnowledgeCompileArtifactCounts>(), Arg.Any<IReadOnlyList<AiKnowledgeStructureNode>>(),
            Arg.Any<IReadOnlyList<AiKnowledgePageIndex>>(), Arg.Any<IReadOnlyList<AiKnowledgeWiki>>(),
            Arg.Any<AiKnowledgeGraphArtifacts?>(), Arg.Any<DateTime>(),
            Arg.Any<IReadOnlyList<AiKnowledgeClaim>?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 抢占失败_返回busy不改写状态()
    {
        var (executor, store, _) = Builder();
        store.LoadChunksAsync(11, Arg.Any<CancellationToken>()).Returns(Chunks());
        store.LoadStateAsync(1, 11, Arg.Any<CancellationToken>())
            .Returns(State(AiKnowledgeCompileStatus.Ready, "another-digest"));
        store.TryBeginAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string?>(), Arg.Any<bool>(),
                Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeCompileBeginOutcome(false, AiKnowledgeCompileStatus.Compiling));

        var result = await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Equal(AiKnowledgeCompileOutcome.Busy, result.Outcome);
        await store.DidNotReceive().CompleteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string?>(),
            Arg.Any<AiKnowledgeCompileArtifactCounts>(), Arg.Any<IReadOnlyList<AiKnowledgeStructureNode>>(),
            Arg.Any<IReadOnlyList<AiKnowledgePageIndex>>(), Arg.Any<IReadOnlyList<AiKnowledgeWiki>>(),
            Arg.Any<AiKnowledgeGraphArtifacts?>(), Arg.Any<DateTime>(),
            Arg.Any<IReadOnlyList<AiKnowledgeClaim>?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 正常编译_三阶段落库且章节摘要回写结构树()
    {
        var (executor, store, _) = Builder(wikiSummary: "章节要点");
        IReadOnlyList<AiKnowledgeStructureNode>? capturedNodes = null;
        IReadOnlyList<AiKnowledgePageIndex>? capturedPages = null;
        IReadOnlyList<AiKnowledgeWiki>? capturedWiki = null;
        AiKnowledgeCompileArtifactCounts? capturedCounts = null;
        store.CompleteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string?>(),
                Arg.Do<AiKnowledgeCompileArtifactCounts>(counts => capturedCounts = counts),
                Arg.Do<IReadOnlyList<AiKnowledgeStructureNode>>(nodes => capturedNodes = nodes),
                Arg.Do<IReadOnlyList<AiKnowledgePageIndex>>(pages => capturedPages = pages),
                Arg.Do<IReadOnlyList<AiKnowledgeWiki>>(wiki => capturedWiki = wiki),
                Arg.Any<AiKnowledgeGraphArtifacts?>(), Arg.Any<DateTime>(),
                Arg.Any<IReadOnlyList<AiKnowledgeClaim>?>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var result = await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Equal(AiKnowledgeCompileOutcome.Compiled, result.Outcome);
        Assert.NotNull(capturedCounts);
        Assert.Equal(capturedNodes!.Count, capturedCounts.StructureNodes);
        Assert.Equal(capturedPages!.Count, capturedCounts.PageIndexRows);
        Assert.Equal(capturedWiki!.Count, capturedCounts.WikiEntries);
        Assert.All(capturedWiki.Where(row => row.Scope == AiKnowledgeWiki.ScopeSection),
            row => Assert.Equal("章节要点", row.Summary));
        Assert.Contains(capturedNodes, node =>
            node.NodeType != AiKnowledgeStructureNode.TypeRoot && node.Summary == "章节要点");

        await store.Received(1).UpdateStageAsync(1, 11, AiKnowledgeCompileState.StageTree,
            Arg.Any<CancellationToken>());
        await store.Received(1).UpdateStageAsync(1, 11, AiKnowledgeCompileState.StagePageIndex,
            Arg.Any<CancellationToken>());
        await store.Received(1).UpdateStageAsync(1, 11, AiKnowledgeCompileState.StageWiki,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Claim开关开启_执行claims阶段并把Claim随产物落库()
    {
        var extractor = Substitute.For<IAiKnowledgeClaimExtractor>();
        extractor.ExtractAsync(Arg.Any<AiKnowledgeClaimExtractRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeClaimExtractResult(
                [new AiKnowledgeExtractedClaim(1, "第一章包含正文", "第一章正文")], Succeeded: true));
        var (executor, store, _) = Builder(claimsEnabled: true, claimExtractors: [extractor]);
        IReadOnlyList<AiKnowledgeClaim>? capturedClaims = null;
        AiKnowledgeCompileArtifactCounts? capturedCounts = null;
        store.CompleteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string?>(),
                Arg.Do<AiKnowledgeCompileArtifactCounts>(counts => capturedCounts = counts),
                Arg.Any<IReadOnlyList<AiKnowledgeStructureNode>>(), Arg.Any<IReadOnlyList<AiKnowledgePageIndex>>(),
                Arg.Any<IReadOnlyList<AiKnowledgeWiki>>(), Arg.Any<AiKnowledgeGraphArtifacts?>(), Arg.Any<DateTime>(),
                Arg.Do<IReadOnlyList<AiKnowledgeClaim>?>(claims => capturedClaims = claims), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var result = await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Equal(AiKnowledgeCompileOutcome.Compiled, result.Outcome);
        Assert.Single(capturedClaims!);
        Assert.Equal(1, capturedCounts!.Claims);
        await store.Received(1).UpdateStageAsync(1, 11, AiKnowledgeCompileState.StageClaims,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无可见分段_按parse_empty分类失败()
    {
        var (executor, store, _) = Builder();
        store.LoadChunksAsync(11, Arg.Any<CancellationToken>()).Returns([]);

        var result = await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Equal(AiKnowledgeCompileOutcome.Failed, result.Outcome);
        Assert.Equal(AiKnowledgeCompileErrorCodes.ParseEmpty, result.ErrorCode);
        await store.Received(1).FailAsync(1, 11, AiKnowledgeCompileErrorCodes.ParseEmpty,
            Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 落库异常_按failed分类且不抛出()
    {
        var (executor, store, _) = Builder();
        store.CompleteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string?>(),
                Arg.Any<AiKnowledgeCompileArtifactCounts>(), Arg.Any<IReadOnlyList<AiKnowledgeStructureNode>>(),
                Arg.Any<IReadOnlyList<AiKnowledgePageIndex>>(), Arg.Any<IReadOnlyList<AiKnowledgeWiki>>(),
                Arg.Any<AiKnowledgeGraphArtifacts?>(), Arg.Any<DateTime>(),
                Arg.Any<IReadOnlyList<AiKnowledgeClaim>?>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("磁盘已满"));

        var result = await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Equal(AiKnowledgeCompileOutcome.Failed, result.Outcome);
        Assert.Equal(AiKnowledgeCompileErrorCodes.Failed, result.ErrorCode);
        await store.Received(1).FailAsync(1, 11, AiKnowledgeCompileErrorCodes.Failed,
            Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 编译开关关闭_跳过并记录原因()
    {
        var (executor, store, _) = Builder(compileEnabled: false);

        var result = await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Equal(AiKnowledgeCompileOutcome.Skipped, result.Outcome);
        Assert.Equal(AiKnowledgeCompileStatus.Skipped, result.Status);
        await store.Received(1).SkipAsync(1, 11, AiKnowledgeCompileErrorCodes.CompileDisabled,
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await store.DidNotReceive().CompleteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string?>(),
            Arg.Any<AiKnowledgeCompileArtifactCounts>(), Arg.Any<IReadOnlyList<AiKnowledgeStructureNode>>(),
            Arg.Any<IReadOnlyList<AiKnowledgePageIndex>>(), Arg.Any<IReadOnlyList<AiKnowledgeWiki>>(),
            Arg.Any<AiKnowledgeGraphArtifacts?>(), Arg.Any<DateTime>(),
            Arg.Any<IReadOnlyList<AiKnowledgeClaim>?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档未就绪_跳过且不触碰编译存储()
    {
        var (executor, store, documentStore) = Builder();
        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument { Id = 11, KnowledgeId = 1, Status = AiKnowledgeDocumentStatus.Pending });

        var result = await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Equal(AiKnowledgeCompileOutcome.Skipped, result.Outcome);
        await store.DidNotReceive().LoadChunksAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 编译结果进入指标()
    {
        var (executor, _, _) = Builder();
        using var recorder = new AiKnowledgeMetricsRecorder();

        await executor.CompileAsync(new AiKnowledgeCompileRequest(1, 11));

        Assert.Contains(recorder.Counters,
            sample => sample.Instrument == "ai.rag.compile.result" && sample.Tags.Contains("result=compiled"));
        Assert.Contains(recorder.Histograms, sample => sample.Instrument == "ai.rag.compile.duration");
    }

    private static (AiKnowledgeCompileExecutor Executor, IAiKnowledgeCompileStore Store,
        IAiKnowledgeDocumentStore DocumentStore) Builder(bool compileEnabled = true, string? wikiSummary = null,
        bool claimsEnabled = false, IAiKnowledgeClaimExtractor[]? claimExtractors = null)
    {
        var store = Substitute.For<IAiKnowledgeCompileStore>();
        store.LoadChunksAsync(11, Arg.Any<CancellationToken>()).Returns(Chunks());
        store.TryBeginAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string?>(), Arg.Any<bool>(),
                Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeCompileBeginOutcome(true, AiKnowledgeCompileStatus.Compiling));
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        // 库级图谱/本体开关未设置：抽取编排取全局默认（关闭），digest 亦按关闭口径计算。
        var knowledgeStore = Substitute.For<IAiKnowledgeStore>();
        knowledgeStore.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiKnowledgeBase?>(null));
        var ids = Substitute.For<IIdGenerator>();
        var sequence = Ids.GetEnumerator();
        ids.NextId().Returns(_ => sequence.MoveNext() ? sequence.Current : 99_999L);

        var wikiPort = Substitute.For<IAiKnowledgeWikiSummarizer>();
        wikiPort.SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AiKnowledgeWikiResult(wikiSummary, "甲,乙", Note: null)));

        var options = Options.Create(new AiRagOptions
        {
            Compile = new AiRagCompileOptions
            {
                Enabled = compileEnabled,
                WikiSummaryEnabled = true,
                Claims = new AiRagCompileClaimOptions { Enabled = claimsEnabled }
            }
        });

        documentStore.GetDocumentAsync(11, Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeDocument
            {
                Id = 11,
                KnowledgeId = 1,
                OwnerId = 7,
                FileName = "甲.md",
                Status = AiKnowledgeDocumentStatus.Ready
            });

        // 抽取端口未装配：图谱/本体开关关闭时不会被调用，编译仍按纯文本检索产物收口。
        var graphExtractor = new AiKnowledgeGraphExtractor([], [], [], options,
            NullLogger<AiKnowledgeGraphExtractor>.Instance);

        // 默认聊天模型即摘要模型规格来源；键固定为 "ai"，与 digest 复用断言保持一致。
        var modelCatalog = Substitute.For<IAiModelCatalog>();
        modelCatalog.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiModelCatalogItem?>(new AiModelCatalogItem(
                1, "ai", "AI", AiModelTypes.Chat, IsDefault: true, Enabled: true, TimeoutSeconds: 30,
                Dimension: null)));

        var executor = new AiKnowledgeCompileExecutor(
            store,
            documentStore,
            knowledgeStore,
            new StructureTreeBuilder(ids),
            new PageIndexBuilder(ids),
            new WikiSummarizer([wikiPort], NullLogger<WikiSummarizer>.Instance),
            new AiKnowledgeClaimCompiler(claimExtractors ?? [], NullLogger<AiKnowledgeClaimCompiler>.Instance),
            graphExtractor,
            modelCatalog,
            options,
            TimeProvider.System,
            NullLogger<AiKnowledgeCompileExecutor>.Instance);
        return (executor, store, documentStore);
    }

    private static AiKnowledgeCompileState State(string status, string? digest)
    {
        var state = AiKnowledgeCompileState.Create(1, 11);
        state.Status = status;
        state.Digest = digest;
        return state;
    }

    private static IReadOnlyList<AiKnowledgeCompileChunkView> Chunks() =>
    [
        new AiKnowledgeCompileChunkView(1, 1, "第一章正文", "第一章", 1, 1, 0, 6, IsVisible: true),
        new AiKnowledgeCompileChunkView(2, 2, "细则正文", null, null, 1, 7, 12, IsVisible: true)
    ];
}
