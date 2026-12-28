using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// Agentic 结构/图谱导航工具源：模式产出口径、字符串 ID、LoopGuard 差一修正、
/// 证据账本登记与稳定编号、结构树 Top 8 Claim 匹配与深度上限收敛。
/// </summary>
public sealed class GraphToolSourceTests
{
    private static readonly KnowledgeGraphEvidence Evidence = new(101, 11, 1, "库A", 3,
        "甲.md", "CODE-A", "第5节", "摘要");

    [Fact]
    public async Task agentic模式_产出全部导航工具()
    {
        var source = Create();

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);

        Assert.Equal(
        [
            AiToolCatalog.NavigateTreeToolName,
            AiToolCatalog.GraphExploreToolName,
            AiToolCatalog.TraverseOntologyToolName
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
    public async Task 未装配模块端口_导航与图谱分别降级为不可用错误()
    {
        var source = Create(structureReader: null, graphReader: null);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);
        var graph = functions.Single(item => item.Descriptor.Name == AiToolCatalog.GraphExploreToolName);

        var navigateResult = await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["documentId"] = "11",
            ["path"] = null,
            ["depth"] = null
        });
        var graphResult = await graph.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["entity"] = "甲",
            ["relationType"] = null,
            ["depth"] = null
        });

        Assert.Contains("知识结构导航服务当前不可用", navigateResult?.ToString(), StringComparison.Ordinal);
        Assert.Contains("知识图谱服务当前不可用", graphResult?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 未编译文档_导航返回not_compiled并提示回退检索()
    {
        var structureReader = Substitute.For<IKnowledgeStructureReader>();
        structureReader.ReadAsync(Arg.Any<KnowledgeStructureQuery>(), Arg.Any<CancellationToken>())
            .Returns(new KnowledgeStructureSlice(false, "not_compiled", "该文档尚未编译结构树", [], null));
        var source = Create(structureReader: structureReader);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);

        var result = await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["documentId"] = "11",
            ["path"] = null,
            ["depth"] = null
        });

        Assert.Contains("\"status\":\"not_compiled\"", result?.ToString(), StringComparison.Ordinal);
        await structureReader.Received(1).ReadAsync(Arg.Any<KnowledgeStructureQuery>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 绑定库外的知识库标识_导航拒绝且不触达读取端口()
    {
        var structureReader = Substitute.For<IKnowledgeStructureReader>();
        var source = Create(structureReader: structureReader);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);

        var result = await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "99",
            ["documentId"] = "11",
            ["path"] = null,
            ["depth"] = null
        });

        Assert.Contains("\"forbidden\"", result?.ToString(), StringComparison.Ordinal);
        await structureReader.DidNotReceive().ReadAsync(Arg.Any<KnowledgeStructureQuery>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非数字知识库或文档标识_导航返回参数错误()
    {
        var structureReader = Substitute.For<IKnowledgeStructureReader>();
        var source = Create(structureReader: structureReader);
        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);

        var badKnowledge = await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "abc", ["documentId"] = "11"
        });
        var badDoc = await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1", ["documentId"] = "-2"
        });

        Assert.Contains("invalid_argument", badKnowledge?.ToString(), StringComparison.Ordinal);
        Assert.Contains("invalid_argument", badDoc?.ToString(), StringComparison.Ordinal);
        await structureReader.DidNotReceiveWithAnyArgs().ReadAsync(default!, default);
    }

    [Fact]
    public async Task 结构导航查询应携带当轮绑定库集合()
    {
        KnowledgeStructureQuery? captured = null;
        var structureReader = Substitute.For<IKnowledgeStructureReader>();
        structureReader.ReadAsync(Arg.Any<KnowledgeStructureQuery>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                captured = callInfo.ArgAt<KnowledgeStructureQuery>(0);
                return new KnowledgeStructureSlice(true, "ok", null,
                [
                    new KnowledgeStructureNode(1, null, "toc", "根", 0, 1, "1", null, [101], null)
                ], null);
            });
        var source = Create(structureReader: structureReader);

        var functions = await source.GetFunctionsAsync(Context(knowledgeIds: [1, 2]), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);

        await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["documentId"] = "11",
            ["path"] = null,
            ["depth"] = 1
        });

        Assert.NotNull(captured);
        Assert.Equal([1L, 2L], captured!.AllowedKnowledgeIds);
    }

    [Fact]
    public async Task 相同导航参数重复调用_第1和2次放行第3次被LoopGuard拦截且不执行()
    {
        var structureReader = Substitute.For<IKnowledgeStructureReader>();
        structureReader.ReadAsync(Arg.Any<KnowledgeStructureQuery>(), Arg.Any<CancellationToken>())
            .Returns(new KnowledgeStructureSlice(true, "ok", null,
            [
                new KnowledgeStructureNode(1, null, "toc", "根", 0, 1, "1", null, [101], null)
            ], null));
        var source = Create(structureReader: structureReader);
        var scope = Scope();

        var functions = await source.GetFunctionsAsync(Context(scope: scope), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);

        var results = new List<object?>();
        for (var i = 0; i < 3; i++)
        {
            results.Add(await navigate.Function.InvokeAsync(new AIFunctionArguments
            {
                ["knowledgeId"] = "1",
                ["documentId"] = "11",
                ["path"] = "1",
                ["depth"] = 2
            }));
        }

        Assert.Contains("\"status\":\"ok\"", results[0]?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"status\":\"ok\"", results[1]?.ToString(), StringComparison.Ordinal);
        Assert.Contains("retrieval_repeat_blocked", results[2]?.ToString(), StringComparison.Ordinal);
        await structureReader.Received(2).ReadAsync(Arg.Any<KnowledgeStructureQuery>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 导航命中片段入账本并输出字符串ID稳定编号()
    {
        var structureReader = Substitute.For<IKnowledgeStructureReader>();
        structureReader.ReadAsync(Arg.Any<KnowledgeStructureQuery>(), Arg.Any<CancellationToken>())
            .Returns(new KnowledgeStructureSlice(true, "ok", null,
            [
                new KnowledgeStructureNode(5, null, "toc", "根", 0, 1, "1", 3, [101, 102], "摘要")
            ], "1.1", 1, 11));
        var ledger = new AiRetrievalLedger();
        var source = Create(structureReader: structureReader);
        var scope = Scope(ledger);

        var functions = await source.GetFunctionsAsync(Context(scope: scope), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);

        var result = await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["documentId"] = "11",
            ["path"] = null,
            ["depth"] = 1
        });
        var payload = result?.ToString() ?? string.Empty;

        Assert.Contains("\"n\":1,\"chunkId\":\"101\"", payload, StringComparison.Ordinal);
        Assert.Contains("\"knowledgeId\":\"1\"", payload, StringComparison.Ordinal);
        Assert.Contains("\"documentId\":\"11\"", payload, StringComparison.Ordinal);
        Assert.Equal(2, ledger.Snapshot().Count);
    }

    [Fact]
    public async Task 导航按path词项匹配Claim取Top8且附ref_无匹配保持大纲()
    {
        var structureReader = Substitute.For<IKnowledgeStructureReader>();
        var chunkRefs = Enumerable.Range(1, 12).Select(i => (long)i).ToArray();
        structureReader.ReadAsync(Arg.Any<KnowledgeStructureQuery>(), Arg.Any<CancellationToken>())
            .Returns(new KnowledgeStructureSlice(true, "ok", null,
            [
                new KnowledgeStructureNode(5, null, "toc", "报销章节", 0, 1, "1", 3, chunkRefs, "报销摘要")
            ], "1", 1, 11));
        var claimReader = Substitute.For<IAiKnowledgeClaimReader>();
        claimReader.ListByChunksAsync(Arg.Any<KnowledgeClaimQuery>(), Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(1, 12).Select(i =>
                new KnowledgeClaimItem(i, i, 11, 1, i <= 10 ? $"报销额度规则第{i}条" : $"无关主题{i}",
                    $"引文{i}", 0, 2, AiKnowledgeClaimQuoteStatus.Exact, i, "甲.md")).ToList());
        var source = Create(structureReader: structureReader, claimReader: claimReader);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);
        var matched = await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["documentId"] = "11", ["path"] = "报销额度", ["depth"] = 1
        });
        var text = matched?.ToString() ?? string.Empty;

        Assert.Contains("\"claims\":[", text, StringComparison.Ordinal);
        Assert.DoesNotContain("无关主题", text, StringComparison.Ordinal);
        Assert.Contains("\"ref\":\"[ID:", text, StringComparison.Ordinal);
        var firstClaims = text.Substring(text.IndexOf("\"claims\":[", StringComparison.Ordinal),
            text.IndexOf("\"nodes\":[", StringComparison.Ordinal) - text.IndexOf("\"claims\":[", StringComparison.Ordinal));
        Assert.Equal(8, firstClaims.Split("\"statement\"").Length - 1);
    }

    [Fact]
    public async Task 导航证据_按回表元数据登记分段号与文件名()
    {
        var structureReader = Substitute.For<IKnowledgeStructureReader>();
        structureReader.ReadAsync(Arg.Any<KnowledgeStructureQuery>(), Arg.Any<CancellationToken>())
            .Returns(new KnowledgeStructureSlice(true, "ok", null,
            [
                new KnowledgeStructureNode(5, null, "toc", "根", 0, 1, "1", 3, [101, 102], null,
                [new KnowledgeStructureChunkMeta(102, 9, "乙.md", "第9节")])
            ], "1.1", 1, 11));
        var ledger = new AiRetrievalLedger();
        var source = Create(structureReader: structureReader);
        var scope = Scope(ledger);

        var functions = await source.GetFunctionsAsync(Context(scope: scope), CancellationToken.None);
        var navigate = functions.Single(item => item.Descriptor.Name == AiToolCatalog.NavigateTreeToolName);

        await navigate.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["documentId"] = "11",
            ["path"] = null,
            ["depth"] = 1
        });

        var withMeta = ledger.Snapshot().Single(entry => entry.ChunkId == 102);
        Assert.Equal(9, withMeta.ChunkNo);
        Assert.Equal("乙.md", withMeta.FileName);
        Assert.Equal("第9节", withMeta.Heading);
        var withoutMeta = ledger.Snapshot().Single(entry => entry.ChunkId == 101);
        Assert.Equal(0, withoutMeta.ChunkNo);
        Assert.Equal("根", withoutMeta.Heading);
        Assert.Equal("根", withoutMeta.Snippet);
    }

    [Fact]
    public async Task 快照裁剪_名单外导航工具不挂载()
    {
        var source = Create();
        var skills = new AiAgentSkillsConfig([AiToolCatalog.NavigateTreeToolName]);

        var functions = await source.GetFunctionsAsync(Context(skills: skills), CancellationToken.None);

        Assert.Equal([AiToolCatalog.NavigateTreeToolName], functions.Select(item => item.Descriptor.Name));
    }

    [Fact]
    public async Task 图谱遍历深度_超过2跳按2跳收敛()
    {
        var graphReader = Substitute.For<IKnowledgeGraphReader>();
        KnowledgeGraphQuery? captured = null;
        graphReader.ExploreAsync(Arg.Any<KnowledgeGraphQuery>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                captured = callInfo.ArgAt<KnowledgeGraphQuery>(0);
                return new KnowledgeGraphExploreResult(true, "ok", null, [], [], []);
            });
        var source = Create(graphReader: graphReader, navigateMaxDepth: 3);

        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var graph = functions.Single(item => item.Descriptor.Name == AiToolCatalog.GraphExploreToolName);

        var result = await graph.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["entity"] = "甲",
            ["relationType"] = null,
            ["depth"] = 5
        });

        Assert.Contains("\"status\":\"ok\"", result?.ToString(), StringComparison.Ordinal);
        Assert.NotNull(captured);
        Assert.Equal(2, captured!.Depth);
    }

    [Fact]
    public async Task 本体通配参数不同_不被误判为重复调用()
    {
        var graphReader = Substitute.For<IKnowledgeGraphReader>();
        graphReader.TraverseAsync(Arg.Any<KnowledgeOntologyQuery>(), Arg.Any<CancellationToken>())
            .Returns(new KnowledgeOntologyResult(true, "ok", null, []));
        var source = Create(graphReader: graphReader);
        var scope = Scope();

        var functions = await source.GetFunctionsAsync(Context(scope: scope), CancellationToken.None);
        var ontology = functions.Single(item => item.Descriptor.Name == AiToolCatalog.TraverseOntologyToolName);

        var first = await ontology.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["subject"] = "甲",
            ["predicate"] = null,
            ["objectValue"] = "A"
        });
        var second = await ontology.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["subject"] = "甲",
            ["predicate"] = null,
            ["objectValue"] = "B"
        });

        Assert.Contains("\"status\":\"ok\"", first?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"status\":\"ok\"", second?.ToString(), StringComparison.Ordinal);
        await graphReader.Received(2).TraverseAsync(Arg.Any<KnowledgeOntologyQuery>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 本体与图谱证据_去重后分配稳定编号()
    {
        var graphReader = Substitute.For<IKnowledgeGraphReader>();
        graphReader.ExploreAsync(Arg.Any<KnowledgeGraphQuery>(), Arg.Any<CancellationToken>())
            .Returns(new KnowledgeGraphExploreResult(true, "ok", null,
            [new KnowledgeGraphEntity(1, "甲", "人员", "描述")],
            [],
            [Evidence, Evidence with { ChunkId = 102 }]));
        var ledger = new AiRetrievalLedger();
        var source = Create(graphReader: graphReader);
        var scope = Scope(ledger);

        var functions = await source.GetFunctionsAsync(Context(scope: scope), CancellationToken.None);
        var graph = functions.Single(item => item.Descriptor.Name == AiToolCatalog.GraphExploreToolName);

        var result = await graph.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["entity"] = "甲",
            ["relationType"] = null,
            ["depth"] = null
        });

        Assert.Contains("\"n\":1", result?.ToString(), StringComparison.Ordinal);
        Assert.Equal(2, ledger.Snapshot().Count);
    }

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

    private static GraphToolSource Create(IKnowledgeStructureReader? structureReader = null,
        IKnowledgeGraphReader? graphReader = null, bool enabled = true, int navigateMaxDepth = 3,
        IAiKnowledgeClaimReader? claimReader = null)
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Rag = new AiRagOptions
            {
                AgenticRetrievalEnabled = enabled,
                Navigate = new AiRagNavigateOptions { MaxDepth = navigateMaxDepth }
            },
            Tools = new AiToolRuntimeOptions { MaxCallsPerTurn = 8 }
        });
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => Task.FromResult(callInfo.ArgAt<string>(0)));
        return new GraphToolSource(
            structureReader is null ? [] : [structureReader],
            graphReader is null ? [] : [graphReader],
            claimReader is null ? [] : [claimReader],
            masker,
            options,
            NullLogger<GraphToolSource>.Instance);
    }
}
