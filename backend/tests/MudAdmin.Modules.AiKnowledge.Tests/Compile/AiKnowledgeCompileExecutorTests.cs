using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Domain;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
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
/// 编译执行器编排测试（租约上下文驱动）：digest 复用、代次治理、三阶段产物收口、
/// 空分段与落库异常失败分类、停机释放、编译开关关闭跳过与指标。
/// </summary>
public sealed class AiKnowledgeCompileExecutorTests
{
    private const string RunToken = "run-token";

    private static readonly long[] Ids =
        Enumerable.Range(1, 40).Select(index => (long)(1000 + index)).ToArray();

    [Fact]
    public async Task digest命中_复用既有产物不再写产物表()
    {
        var (executor, store, _, mediator) = Builder();
        var chunks = Chunks();
        var digest = Digest(chunks);
        store.LoadStateAsync(1, 11, Arg.Any<CancellationToken>())
            .Returns(State(AiKnowledgeCompileStatus.Ready, digest));

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Reused, result.Outcome);
        Assert.Equal(AiKnowledgeCompileStatus.Ready, result.Status);
        await mediator.Received(1).Send(Arg.Is<CompleteReuseAiKnowledgeCompileCommand>(
                command => command.Digest == digest && command.StartedRunSeq == 1),
            Arg.Any<CancellationToken>());
        await mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeCompileCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强制重编_digest相同仍执行编译()
    {
        var (executor, store, _, mediator) = Builder();
        store.LoadStateAsync(1, 11, Arg.Any<CancellationToken>())
            .Returns(State(AiKnowledgeCompileStatus.Ready, Digest(Chunks())));

        var result = await executor.CompileAsync(Claim(runningForce: true));

        Assert.Equal(AiKnowledgeCompileOutcome.Compiled, result.Outcome);
        await mediator.Received(1).Send(Arg.Any<CompleteAiKnowledgeCompileCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 正常编译_三阶段落库且章节摘要回写结构树()
    {
        var (executor, store, _, mediator) = Builder(wikiSummary: "章节要点");
        CompleteAiKnowledgeCompileCommand? complete = null;
        mediator.Send(Arg.Any<CompleteAiKnowledgeCompileCommand>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                complete = callInfo.ArgAt<CompleteAiKnowledgeCompileCommand>(0);
                return true;
            });

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Compiled, result.Outcome);
        Assert.NotNull(complete);
        Assert.Equal(complete!.Nodes.Count, complete.Counts.StructureNodes);
        Assert.Equal(complete.Pages.Count, complete.Counts.PageIndexRows);
        Assert.Equal(complete.Wiki.Count, complete.Counts.WikiEntries);
        Assert.All(complete.Wiki.Where(row => row.Scope == AiKnowledgeWiki.ScopeSection),
            row => Assert.Equal("章节要点", row.Summary));
        Assert.Contains(complete.Nodes, node =>
            node.NodeType != AiKnowledgeStructureNode.TypeRoot && node.Summary == "章节要点");

        await store.Received(1).UpdateStageAsync(1, 11, RunToken, AiKnowledgeCompileState.StageTree,
            Arg.Any<CancellationToken>());
        await store.Received(1).UpdateStageAsync(1, 11, RunToken, AiKnowledgeCompileState.StagePageIndex,
            Arg.Any<CancellationToken>());
        await store.Received(1).UpdateStageAsync(1, 11, RunToken, AiKnowledgeCompileState.StageWiki,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Claim开关开启_执行claims阶段并把Claim随产物收口()
    {
        var extractor = Substitute.For<IAiKnowledgeClaimExtractor>();
        extractor.ExtractAsync(Arg.Any<AiKnowledgeClaimExtractRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeClaimExtractResult(
                [new AiKnowledgeExtractedClaim(1, "第一章包含正文", "第一章正文")], Succeeded: true));
        var (executor, store, _, mediator) = Builder(claimsEnabled: true, claimExtractors: [extractor]);
        CompleteAiKnowledgeCompileCommand? complete = null;
        mediator.Send(Arg.Any<CompleteAiKnowledgeCompileCommand>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                complete = callInfo.ArgAt<CompleteAiKnowledgeCompileCommand>(0);
                return true;
            });

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Compiled, result.Outcome);
        var claim = Assert.Single(complete!.Claims!);
        Assert.Equal(1, complete.Counts.Claims);
        Assert.Equal("第一章包含正文", claim.Statement);
        await store.Received(1).UpdateStageAsync(1, 11, RunToken, AiKnowledgeCompileState.StageClaims,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无可见分段_按parse_empty分类且不重试()
    {
        var (executor, store, _, mediator) = Builder();
        store.LoadChunksAsync(11, 1, Arg.Any<CancellationToken>()).Returns([]);
        FailAiKnowledgeCompileCommand? failed = null;
        mediator.Send(Arg.Any<FailAiKnowledgeCompileCommand>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                failed = callInfo.ArgAt<FailAiKnowledgeCompileCommand>(0);
                return true;
            });

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Failed, result.Outcome);
        Assert.Equal(AiKnowledgeCompileErrorCodes.ParseEmpty, result.ErrorCode);
        Assert.Equal(AiKnowledgeCompileErrorCodes.ParseEmpty, failed!.ErrorCode);
        Assert.False(failed.Retryable);
    }

    [Fact]
    public async Task 产物收口异常_按failed分类并进入可重试退避()
    {
        var (executor, _, _, mediator) = Builder();
        mediator.Send(Arg.Any<CompleteAiKnowledgeCompileCommand>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new IOException("磁盘已满"));
        FailAiKnowledgeCompileCommand? failed = null;
        mediator.Send(Arg.Any<FailAiKnowledgeCompileCommand>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                failed = callInfo.ArgAt<FailAiKnowledgeCompileCommand>(0);
                return true;
            });

        var result = await executor.CompileAsync(Claim(attemptCount: 2));

        Assert.Equal(AiKnowledgeCompileOutcome.Failed, result.Outcome);
        Assert.Equal(AiKnowledgeCompileErrorCodes.Failed, result.ErrorCode);
        Assert.Equal(AiKnowledgeCompileErrorCodes.Failed, failed!.ErrorCode);
        Assert.True(failed.Retryable);
        // 基础退避 15s * 2^(2-1) = 30s。
        Assert.Equal(TimeSpan.FromSeconds(30), failed.RetryDelay);
    }

    [Fact]
    public async Task 模型超时_归类为模型不可用()
    {
        var (executor, _, _, mediator) = Builder(modelUnavailable: true);
        FailAiKnowledgeCompileCommand? failed = null;
        mediator.Send(Arg.Any<FailAiKnowledgeCompileCommand>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                failed = callInfo.ArgAt<FailAiKnowledgeCompileCommand>(0);
                return true;
            });

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Failed, result.Outcome);
        Assert.Equal(AiKnowledgeCompileErrorCodes.ModelUnavailable, failed!.ErrorCode);
    }

    [Fact]
    public async Task 编译开关关闭_跳过并记录原因()
    {
        var (executor, store, _, mediator) = Builder(compileEnabled: false);

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Skipped, result.Outcome);
        Assert.Equal(AiKnowledgeCompileStatus.Skipped, result.Status);
        await mediator.Received(1).Send(Arg.Is<SkipAiKnowledgeCompileCommand>(
                command => command.ErrorCode == AiKnowledgeCompileErrorCodes.CompileDisabled),
            Arg.Any<CancellationToken>());
        await mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeCompileCommand>(),
            Arg.Any<CancellationToken>());
        await store.DidNotReceive().LoadChunksAsync(Arg.Any<long>(), Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档未就绪_跳过且不读取分段()
    {
        var (executor, store, _, mediator) = Builder(documentStatus: AiKnowledgeDocumentStatus.Pending);

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Skipped, result.Outcome);
        await mediator.Received(1).Send(Arg.Is<SkipAiKnowledgeCompileCommand>(
                command => command.ErrorCode == AiKnowledgeCompileErrorCodes.DocumentNotReady),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 目标代次已刷新_不再编译旧代次()
    {
        var (executor, store, _, mediator) = Builder(documentGeneration: 2);

        var result = await executor.CompileAsync(Claim(targetGeneration: 1));

        Assert.Equal(AiKnowledgeCompileOutcome.Superseded, result.Outcome);
        await store.Received(1).SupersedeTargetAsync(1, 11, RunToken, 2, Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>());
        await mediator.DidNotReceive().Send(Arg.Any<CompleteAiKnowledgeCompileCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档重索引中_退回pending延迟重试()
    {
        var (executor, store, _, _) = Builder(documentStatus: AiKnowledgeDocumentStatus.Processing);
        DateTime? nextRetry = null;
        store.DeferPendingAsync(1, 11, RunToken, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                nextRetry = callInfo.ArgAt<DateTime>(3);
                return Task.CompletedTask;
            });

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Deferred, result.Outcome);
        Assert.NotNull(nextRetry);
    }

    [Fact]
    public async Task 阶段更新被拒_视为失去租约并主动释放()
    {
        var (executor, store, queueStore, _) = Builder();
        store.UpdateStageAsync(1, 11, RunToken, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var result = await executor.CompileAsync(Claim());

        Assert.Equal(AiKnowledgeCompileOutcome.Superseded, result.Outcome);
        await queueStore.Received(1).ReleaseLeaseAsync(1, 11, RunToken, Arg.Any<DateTime>(),
            Arg.Is<CancellationToken>(token => token == CancellationToken.None));
    }

    [Fact]
    public async Task 停机取消_以无取消令牌释放租约后恢复取消语义()
    {
        var (executor, _, queueStore, _) = Builder(throwOnCancelled: true);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await executor.CompileAsync(Claim(), cancellation.Token));

        await queueStore.Received(1).ReleaseLeaseAsync(1, 11, RunToken, Arg.Any<DateTime>(),
            Arg.Is<CancellationToken>(token => token == CancellationToken.None));
    }

    [Fact]
    public async Task 编译结果进入指标()
    {
        var (executor, _, _, _) = Builder();
        using var recorder = new AiKnowledgeMetricsRecorder();

        await executor.CompileAsync(Claim());

        Assert.Contains(recorder.Counters,
            sample => sample.Instrument == "ai.rag.compile.result" && sample.Tags.Contains("result=compiled"));
        Assert.Contains(recorder.Histograms, sample => sample.Instrument == "ai.rag.compile.duration");
    }

    private static (AiKnowledgeCompileExecutor Executor, IAiKnowledgeCompileStore Store,
        IAiKnowledgeCompileQueueStore QueueStore, IMediator Mediator) Builder(
        bool compileEnabled = true,
        string? wikiSummary = null,
        bool claimsEnabled = false,
        IAiKnowledgeClaimExtractor[]? claimExtractors = null,
        IAiKnowledgeWikiSummarizer? wikiSummarizer = null,
        string documentStatus = AiKnowledgeDocumentStatus.Ready,
        int documentGeneration = 1,
        bool modelUnavailable = false,
        bool throwOnCancelled = false)
    {
        var store = Substitute.For<IAiKnowledgeCompileStore>();
        var queueStore = Substitute.For<IAiKnowledgeCompileQueueStore>();
        var mediator = Substitute.For<IMediator>();
        store.LoadChunksAsync(11, 1, Arg.Any<CancellationToken>()).Returns(Chunks());
        store.LoadStateAsync(1, 11, Arg.Any<CancellationToken>()).Returns((AiKnowledgeCompileState?)null);
        store.UpdateStageAsync(1, 11, RunToken, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        // 库级图谱/本体开关未设置：抽取编排取全局默认（关闭），digest 亦按关闭口径计算。
        var knowledgeStore = Substitute.For<IAiKnowledgeStore>();
        knowledgeStore.GetAsync(1, Arg.Any<CancellationToken>())
            .Returns(callInfo => throwOnCancelled && callInfo.Arg<CancellationToken>().IsCancellationRequested
                ? Task.FromException<AiKnowledgeBase?>(new OperationCanceledException())
                : Task.FromResult<AiKnowledgeBase?>(null));
        var ids = Substitute.For<IIdGenerator>();
        var sequence = Ids.GetEnumerator();
        ids.NextId().Returns(_ => sequence.MoveNext() ? sequence.Current : 99_999L);

        var wikiPort = wikiSummarizer ?? Substitute.For<IAiKnowledgeWikiSummarizer>();
        if (wikiSummarizer is null)
        {
            wikiPort.SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new AiKnowledgeWikiResult(wikiSummary, "甲,乙", Note: null)));
        }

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
                Status = documentStatus,
                IndexGeneration = documentGeneration
            });

        // 抽取端口未装配：图谱/本体开关关闭时不会被调用，编译仍按纯文本检索产物收口。
        var graphExtractor = new AiKnowledgeGraphExtractor([], [], [], options,
            NullLogger<AiKnowledgeGraphExtractor>.Instance);

        // 默认聊天模型即摘要模型规格来源；键固定为 "ai"，与 digest 复用断言保持一致。
        var modelCatalog = Substitute.For<IAiModelCatalog>();
        modelCatalog.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>())
            .Returns(_ => modelUnavailable
                ? Task.FromException<AiModelCatalogItem?>(new TimeoutException("模型超时"))
                : Task.FromResult<AiModelCatalogItem?>(new AiModelCatalogItem(
                    1, "ai", "AI", AiModelTypes.Chat, IsDefault: true, Enabled: true, TimeoutSeconds: 30,
                    Dimension: null)));

        var executor = new AiKnowledgeCompileExecutor(
            store,
            queueStore,
            documentStore,
            knowledgeStore,
            new StructureTreeBuilder(ids),
            new PageIndexBuilder(ids),
            new WikiSummarizer([wikiPort], NullLogger<WikiSummarizer>.Instance),
            new AiKnowledgeClaimCompiler(claimExtractors ?? [], NullLogger<AiKnowledgeClaimCompiler>.Instance),
            graphExtractor,
            modelCatalog,
            mediator,
            options,
            TimeProvider.System,
            NullLogger<AiKnowledgeCompileExecutor>.Instance);
        return (executor, store, queueStore, mediator);
    }

    private static AiKnowledgeCompileClaim Claim(int targetGeneration = 1, bool runningForce = false,
        int attemptCount = 1) => new(RunToken, 1, 11, StartedRunSeq: 1, attemptCount, runningForce,
        targetGeneration, LeaseUntil: DateTime.UtcNow.AddMinutes(5));

    private static string Digest(IReadOnlyList<AiKnowledgeCompileChunkView> chunks) =>
        AiKnowledgeCompileDigest.Compute(new AiKnowledgeCompileDigestInput(
            chunks, 1, WikiSummaryEnabled: true, "ai", GraphEnabled: false, OntologyEnabled: false,
            ClaimsEnabled: false, GraphMergeEnabled: true));

    private static AiKnowledgeCompileState State(string status, string? digest)
    {
        var state = AiKnowledgeCompileState.Create(1, 11);
        state.Status = status;
        state.ArtifactDigest = digest;
        state.ArtifactIndexGeneration = 1;
        state.CompletedSeq = 1;
        state.RequestedSeq = 1;
        state.TargetIndexGeneration = 1;
        return state;
    }

    private static IReadOnlyList<AiKnowledgeCompileChunkView> Chunks() =>
    [
        new AiKnowledgeCompileChunkView(1, 1, "第一章正文", "第一章", 1, 1, 0, 6, IsVisible: true),
        new AiKnowledgeCompileChunkView(2, 2, "细则正文", null, null, 1, 7, 12, IsVisible: true)
    ];
}
