using System.Diagnostics.Metrics;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// Agentic 检索工具源：模式产出口径、快照裁剪、
/// LoopGuard 重复调用拦截、字符预算耗尽信封与看门狗提示收敛。
/// </summary>
public sealed class RetrievalToolSourceTests
{
    private static readonly AiChatCitation Hit = new(1, "库A", 2, "甲.md", 3, 4, "摘要", 0.9, "CODE-A");

    [Fact]
    public async Task agentic模式_产出全部检索工具()
    {
        var source = Create();

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);

        Assert.Equal(
        [
            AiToolCatalog.SearchKnowledgeToolName,
            AiToolCatalog.ReadChunkToolName,
            AiToolCatalog.ListDocumentsToolName,
            AiToolCatalog.GrepChunksToolName,
            AiToolCatalog.SearchMetadataToolName
        ], functions.Select(item => item.Descriptor.Name));
    }

    [Fact]
    public async Task prefetch模式_不产出工具()
    {
        var source = Create();

        var functions = await source.GetFunctionsAsync(Context(retrievalMode: AiRetrievalModes.Prefetch),
            CancellationToken.None);

        Assert.Empty(functions);
    }

    [Fact]
    public async Task 部署总闸关闭_不产出工具()
    {
        var source = Create(enabled: false);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);

        Assert.Empty(functions);
    }

    [Fact]
    public async Task 未装配模块端口_精读与清单分别降级为不可用错误()
    {
        var source = Create(reader: null);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);
        var list = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ListDocumentsToolName);
        var grep = functions.Single(item => item.Descriptor.Name == AiToolCatalog.GrepChunksToolName);

        var readResult = await read.Function.InvokeAsync(
            new AIFunctionArguments { ["documentId"] = 11L, ["chunkId"] = 101L });
        var listResult = await list.Function.InvokeAsync(new AIFunctionArguments());
        var grepResult = await grep.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = 1L,
            ["pattern"] = "关键词",
            ["isRegex"] = false,
            ["limit"] = 5
        });

        Assert.Contains("知识文档读取服务当前不可用", readResult?.ToString(), StringComparison.Ordinal);
        Assert.Contains("知识文档读取服务当前不可用", listResult?.ToString(), StringComparison.Ordinal);
        Assert.Contains("知识全文定位服务当前不可用", grepResult?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 全文定位_命中入账本并透传单次上限()
    {
        var grepReader = Substitute.For<IAiKnowledgeGrepReader>();
        grepReader.GrepAsync(Arg.Any<AiKnowledgeGrepQuery>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeGrepResult(true, "ok", null,
            [
                new AiKnowledgeGrepHit(101, 11, 1, "甲.md", "CODE-A", 3, "第3节", 0, 4, "报销标准"),
                new AiKnowledgeGrepHit(102, 11, 1, "甲.md", "CODE-A", 4, "第4节", 2, 6, "报销额度")
            ],
                ScannedChunks: 2));
        var source = Create(grepReader: grepReader);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var grep = functions.Single(item => item.Descriptor.Name == AiToolCatalog.GrepChunksToolName);
        var result = await grep.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = 1L,
            ["pattern"] = "报销",
            ["isRegex"] = false,
            ["limit"] = 1
        });

        Assert.Contains("\"status\":\"ok\"", result?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"n\":1", result?.ToString(), StringComparison.Ordinal);
        await grepReader.Received(1).GrepAsync(
            Arg.Is<AiKnowledgeGrepQuery>(query => query.Pattern == "报销" && query.Limit == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 全文定位_读取端护栏拦截按原状态透传()
    {
        var grepReader = Substitute.For<IAiKnowledgeGrepReader>();
        grepReader.GrepAsync(Arg.Any<AiKnowledgeGrepQuery>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeGrepResult(false, "blocked", "正则超出复杂度护栏", [], ScannedChunks: 0));
        var source = Create(grepReader: grepReader);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var grep = functions.Single(item => item.Descriptor.Name == AiToolCatalog.GrepChunksToolName);
        var result = await grep.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = 1L,
            ["pattern"] = ".*",
            ["isRegex"] = true,
            ["limit"] = 5
        });

        Assert.Contains("\"status\":\"blocked\"", result?.ToString(), StringComparison.Ordinal);
        Assert.Contains("正则超出复杂度护栏", result?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 快照裁剪_名单外检索工具不挂载()
    {
        var source = Create();
        var skills = new AiAgentSkillsConfig(["search_knowledge"]);

        var functions = await source.GetFunctionsAsync(Context(skills: skills), CancellationToken.None);

        Assert.Equal([AiToolCatalog.SearchKnowledgeToolName], functions.Select(item => item.Descriptor.Name));
    }

    [Fact]
    public async Task 相同问题重复检索_第二次被LoopGuard拦截且不执行()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var source = Create(retriever: retriever);
        var scope = Scope();

        var first = await InvokeSearchAsync(source, "报销标准", scope);
        var second = await InvokeSearchAsync(source, "报销标准", scope);
        var third = await InvokeSearchAsync(source, "报销标准", scope);

        Assert.Contains("\"status\":\"ok\"", first, StringComparison.Ordinal);
        // MaxSameCall=2：同一问题第 2 次调用即被拦截
        Assert.Contains("retrieval_repeat_blocked", second, StringComparison.Ordinal);
        Assert.Contains("retrieval_repeat_blocked", third, StringComparison.Ordinal);
        await retriever.Received(1).RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 不同问题可多次检索直至轮次预算耗尽()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var source = Create(retriever: retriever);
        var scope = Scope();

        foreach (var question in new[] { "问题一", "问题二", "问题三", "问题四" })
        {
            Assert.Contains("\"status\":\"ok\"", await InvokeSearchAsync(source, question, scope,
                AiAgenticDepths.Low), StringComparison.Ordinal);
        }

        var blocked = await InvokeSearchAsync(source, "问题五", scope, AiAgenticDepths.Low);
        Assert.Contains("retrieval_budget_exhausted", blocked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 精读累计字符达上限_后续检索被预算拦截()
    {
        var reader = Substitute.For<IAiKnowledgeDocumentReader>();
        reader.ReadChunkAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<long>(),
                Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiDocumentChunkReadResult?>(new AiDocumentChunkReadResult(
                101, 11, 1, "库A", 5, "甲.md", "CODE-A", new string('字', 8_000), "第5节", 8, 1, 8_000)));
        var source = Create(reader: reader);
        var functions = await source.GetFunctionsAsync(Context(depth: AiAgenticDepths.Low), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);

        var first = await read.Function.InvokeAsync(new AIFunctionArguments { ["documentId"] = 11L, ["chunkId"] = 101L });
        var second = await read.Function.InvokeAsync(new AIFunctionArguments { ["documentId"] = 11L, ["chunkId"] = 102L });
        var third = await read.Function.InvokeAsync(new AIFunctionArguments { ["documentId"] = 11L, ["chunkId"] = 103L });

        Assert.Contains("\"status\":\"ok\"", first?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"status\":\"ok\"", second?.ToString(), StringComparison.Ordinal);
        // low 档 16k 字符预算：两次精读各入账 8k 后耗尽
        Assert.Contains("retrieval_budget_exhausted", third?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 精读应把当轮绑定库集合透传给读取端口()
    {
        var reader = Substitute.For<IAiKnowledgeDocumentReader>();
        reader.ReadChunkAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<long>(),
                Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiDocumentChunkReadResult?>(
                new AiDocumentChunkReadResult(101, 11, 1, "库A", 5, "甲.md", "CODE-A", "正文", null, null, 0, 2)));
        var source = Create(reader: reader);
        var functions = await source.GetFunctionsAsync(Context(knowledgeIds: [1, 2]), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);

        await read.Function.InvokeAsync(new AIFunctionArguments { ["documentId"] = 11L, ["chunkId"] = 101L });

        // 读取端 fail-closed 依赖该集合：工具源必须原样透传，不得丢弃或替换为其它范围。
        await reader.Received(1).ReadChunkAsync(7, 11, 101,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 1, 2 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 字符预算耗尽_列举文档被拦截且不触达读取端口()
    {
        var reader = Substitute.For<IAiKnowledgeDocumentReader>();
        reader.ReadChunkAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<long>(),
                Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiDocumentChunkReadResult?>(
                new AiDocumentChunkReadResult(101, 11, 1, "库A", 5, "甲.md", "CODE-A",
                    new string('字', 8_000), null, null, 0, 8_000)));
        var source = Create(reader: reader);
        var functions = await source.GetFunctionsAsync(Context(depth: AiAgenticDepths.Low), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);
        var list = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ListDocumentsToolName);

        // 与精读同口径：先耗满 low 档 16k 字符预算（两次各 8k）
        Assert.Contains("\"status\":\"ok\"",
            (await read.Function.InvokeAsync(new AIFunctionArguments
            {
                ["documentId"] = 11L,
                ["chunkId"] = 101L
            }))?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"status\":\"ok\"",
            (await read.Function.InvokeAsync(new AIFunctionArguments
            {
                ["documentId"] = 11L,
                ["chunkId"] = 102L
            }))?.ToString(), StringComparison.Ordinal);

        var result = await list.Function.InvokeAsync(new AIFunctionArguments());

        Assert.Contains("retrieval_budget_exhausted", result?.ToString(), StringComparison.Ordinal);
        await reader.DidNotReceive().ListVisibleDocumentsAsync(Arg.Any<long>(), Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 命中未精读_看门狗提示只出现一次()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var source = Create(retriever: retriever);
        var scope = Scope();

        var first = await InvokeSearchAsync(source, "问题一", scope);
        var second = await InvokeSearchAsync(source, "问题二", scope);
        var third = await InvokeSearchAsync(source, "问题三", scope);

        Assert.Contains("尚未精读", first, StringComparison.Ordinal);
        Assert.DoesNotContain("尚未精读", second, StringComparison.Ordinal);
        Assert.DoesNotContain("尚未精读", third, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 连续无新增命中_检索停滞提示一次后不再重复()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        // 每次返回同一分段：首次入账后均为「无新增命中」
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var source = Create(retriever: retriever);
        var scope = Scope();

        var first = await InvokeSearchAsync(source, "问题一", scope);
        var second = await InvokeSearchAsync(source, "问题二", scope);
        var third = await InvokeSearchAsync(source, "问题三", scope);
        var fourth = await InvokeSearchAsync(source, "问题四", scope);

        Assert.DoesNotContain("没有新增命中", first, StringComparison.Ordinal);
        Assert.DoesNotContain("没有新增命中", second, StringComparison.Ordinal);
        // 连续第 2 次无新增命中即触发停滞提示，且只服务一次
        Assert.Contains("没有新增命中", third, StringComparison.Ordinal);
        Assert.DoesNotContain("没有新增命中", fourth, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 墙钟超限_后续检索被预算拦截且不执行()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var clock = new FakeTimeProvider();
        var ledger = new AiRetrievalLedger(clock);
        var source = Create(retriever: retriever);
        var scope = Scope(ledger);

        Assert.Contains("\"status\":\"ok\"", await InvokeSearchAsync(source, "问题一", scope,
            AiAgenticDepths.Low));
        // low 档墙钟上限 30 秒；推进到超限后，下一轮检索在发起前即被拦截
        clock.Advance(TimeSpan.FromSeconds(31));
        var blocked = await InvokeSearchAsync(source, "问题二", scope, AiAgenticDepths.Low);
        Assert.Contains("retrieval_budget_exhausted", blocked, StringComparison.Ordinal);
        await retriever.Received(1).RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 完成一轮检索_记录轮次指标并按智能体与深度打标()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var source = Create(retriever: retriever);
        var scope = Scope();
        var measurements = new List<(long Value, KeyValuePair<string, object?>[] Tags)>();

        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter.Name == AiKnowledgeMetrics.MeterName
                && instrument.Name == "retrieval.agentic.round.count")
            {
                current.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) => measurements.Add((value, tags.ToArray())));
        listener.Start();
        // 仪器可能早于监听器创建（静态初始化顺序），显式启用保证可采集
        listener.EnableMeasurementEvents(AiKnowledgeMetrics.AgenticRoundCount);

        Assert.Contains("\"status\":\"ok\"", await InvokeSearchAsync(source, "问题一", scope));
        Assert.Contains("\"status\":\"ok\"", await InvokeSearchAsync(source, "问题二", scope));
        // MaxSameCall=2：同一问题第 2 次被 LoopGuard 拦截，未完成检索，不得计轮次
        Assert.Contains("retrieval_repeat_blocked", await InvokeSearchAsync(source, "问题二", scope));

        var rounds = measurements
            .Where(item => item.Tags.Any(tag => tag.Key == "agentId" && Equals(tag.Value, 1L)))
            .ToList();
        Assert.Equal(2, rounds.Count);
        Assert.All(rounds, item =>
        {
            Assert.Equal(1L, item.Value);
            Assert.Contains(item.Tags, tag => tag.Key == "depth" && Equals(tag.Value, AiAgenticDepths.Medium));
        });
    }

    private static async Task<string> InvokeSearchAsync(RetrievalToolSource source, string question,
        AiTurnToolScope? scope = null, string? depth = AiAgenticDepths.Medium)
    {
        var functions = await source.GetFunctionsAsync(Context(scope: scope, depth: depth), CancellationToken.None);
        var search = functions.Single(item => item.Descriptor.Name == AiToolCatalog.SearchKnowledgeToolName);
        var result = await search.Function.InvokeAsync(
            new AIFunctionArguments { ["question"] = question, ["topK"] = null });
        return result?.ToString() ?? string.Empty;
    }

    private static AiKnowledgeRetrievalResult Result() => new([], [Hit],
        [new AiKnowledgeContextBlock(0, "正文")]);

    private static AiToolSourceContext Context(AiTurnToolScope? scope = null,
        string? retrievalMode = AiRetrievalModes.Agentic,
        AiAgentSkillsConfig? skills = null, string? depth = AiAgenticDepths.Medium,
        IReadOnlyList<long>? knowledgeIds = null) =>
        new(false, [], skills, false, null, [], null, null, scope ?? Scope(),
            Knowledge: new AiAgentKnowledgeConfig { RecallEnabled = true },
            KnowledgeIds: knowledgeIds ?? [1],
            RetrievalMode: retrievalMode,
            AgenticDepth: depth,
            AgentId: 1,
            AgentVersionId: 2);

    private static AiTurnToolScope Scope(AiRetrievalLedger? ledger = null) => new()
    {
        UserId = 7,
        SessionId = "session",
        Proposals = new AiToolProposalState(),
        DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
        SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
        SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
        Retrieval = ledger ?? new AiRetrievalLedger()
    };

    private static RetrievalToolSource Create(IKnowledgeRetriever? retriever = null,
        IAiKnowledgeDocumentReader? reader = null, IAiKnowledgeGrepReader? grepReader = null,
        bool enabled = true)
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Rag = new AiRagOptions
            {
                AgenticRetrievalEnabled = enabled,
                AgenticMaxRounds = 10
            },
            Tools = new AiToolRuntimeOptions { MaxCallsPerTurn = 8 }
        });
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => Task.FromResult(callInfo.ArgAt<string>(0)));
        return new RetrievalToolSource(
            retriever is null ? [] : [retriever],
            reader is null ? [] : [reader],
            grepReader is null ? [] : [grepReader],
            [],
            masker,
            options,
            NullLogger<RetrievalToolSource>.Instance);
    }
}
