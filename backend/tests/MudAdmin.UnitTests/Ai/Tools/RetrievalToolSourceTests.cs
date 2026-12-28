using System.Diagnostics.Metrics;
using System.Globalization;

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

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// Agentic 检索工具源：模式产出口径、快照裁剪、LoopGuard 差一修正、字符串 ID 校验、intent 协议、
/// 分段窗口精读与 Claim-first、重复正文指针、正则错误码信封与预算墙钟拦截。
/// </summary>
public sealed class RetrievalToolSourceTests
{
    private static readonly AiChatCitation Hit = new(1, "库A", 2, "甲.md", 3, 4, "摘要", 0.9, "CODE-A");
    private static readonly string[] Anchor101 = ["101"];
    private static readonly string[] Anchor105 = ["105"];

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
            new AIFunctionArguments { ["documentId"] = "11", ["anchorChunkIds"] = Anchor101 });
        var listResult = await list.Function.InvokeAsync(new AIFunctionArguments());
        var grepResult = await grep.Function.InvokeAsync(new AIFunctionArguments
        {
            ["knowledgeId"] = "1",
            ["pattern"] = "关键词",
            ["isRegex"] = false,
            ["limit"] = 5
        });

        Assert.Contains("知识文档读取服务当前不可用", readResult?.ToString(), StringComparison.Ordinal);
        Assert.Contains("知识文档读取服务当前不可用", listResult?.ToString(), StringComparison.Ordinal);
        Assert.Contains("知识全文定位服务当前不可用", grepResult?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 全文定位_命中入账本ID字符串化并透传单次上限()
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
            ["knowledgeId"] = "1",
            ["pattern"] = "报销",
            ["isRegex"] = false,
            ["limit"] = 1
        });

        Assert.Contains("\"status\":\"ok\"", result?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"n\":1", result?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"chunkId\":\"101\"", result?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"knowledgeId\":\"1\"", result?.ToString(), StringComparison.Ordinal);
        await grepReader.Received(1).GrepAsync(
            Arg.Is<AiKnowledgeGrepQuery>(query => query.Pattern == "报销" && query.Limit == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 全文定位_不支持语法与超时拦截映射错误码并保留blocked状态()
    {
        var grepReader = Substitute.For<IAiKnowledgeGrepReader>();
        grepReader.GrepAsync(Arg.Is<AiKnowledgeGrepQuery>(q => q.Pattern == "look"), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeGrepResult(false, "blocked", "不支持", [], 0,
                AiKnowledgeGrepErrorCodes.RegexUnsupported));
        grepReader.GrepAsync(Arg.Is<AiKnowledgeGrepQuery>(q => q.Pattern == "slow"), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeGrepResult(false, "blocked", "超时", [], 0,
                AiKnowledgeGrepErrorCodes.RegexBlocked));
        var source = Create(grepReader: grepReader);
        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var grep = functions.Single(item => item.Descriptor.Name == AiToolCatalog.GrepChunksToolName);

        var unsupported = await grep.Function.InvokeAsync(new AIFunctionArguments
        {
            ["pattern"] = "look", ["isRegex"] = true
        });
        var blocked = await grep.Function.InvokeAsync(new AIFunctionArguments
        {
            ["pattern"] = "slow", ["isRegex"] = true
        });

        Assert.Contains("\"status\":\"blocked\"", unsupported?.ToString(), StringComparison.Ordinal);
        Assert.Contains("regex_unsupported", unsupported?.ToString(), StringComparison.Ordinal);
        Assert.Contains("重写", unsupported?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"status\":\"blocked\"", blocked?.ToString(), StringComparison.Ordinal);
        Assert.Contains("regex_blocked", blocked?.ToString(), StringComparison.Ordinal);
        Assert.Contains("缩小", blocked?.ToString(), StringComparison.Ordinal);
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
    public async Task 相同问题与intent_第1和2次放行第3次LoopGuard拦截且不执行()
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
        Assert.Contains("\"status\":\"ok\"", second, StringComparison.Ordinal);
        Assert.Contains("retrieval_repeat_blocked", third, StringComparison.Ordinal);
        await retriever.Received(2).RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 同问题不同intent_分别计数不互相误拦()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var source = Create(retriever: retriever);
        var scope = Scope();
        var functions = await source.GetFunctionsAsync(Context(scope: scope), CancellationToken.None);
        var search = functions.Single(item => item.Descriptor.Name == AiToolCatalog.SearchKnowledgeToolName);

        var a = await search.Function.InvokeAsync(new AIFunctionArguments
        {
            ["question"] = "报销", ["intent"] = "核实报销金额", ["topK"] = null
        });
        var b = await search.Function.InvokeAsync(new AIFunctionArguments
        {
            ["question"] = "报销", ["intent"] = "核实报销期限", ["topK"] = null
        });

        Assert.Contains("\"status\":\"ok\"", a?.ToString(), StringComparison.Ordinal);
        Assert.Contains("\"status\":\"ok\"", b?.ToString(), StringComparison.Ordinal);
        await retriever.Received(2).RetrieveAsync(Arg.Is<AiKnowledgeRetrievalRequest>(r =>
            r.JudgeIntent != null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强制intent开启时_缺失或空白或超长intent返回参数错误()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        var source = Create(retriever: retriever, intentRequired: true);
        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var search = functions.Single(item => item.Descriptor.Name == AiToolCatalog.SearchKnowledgeToolName);

        var missing = await search.Function.InvokeAsync(new AIFunctionArguments { ["question"] = "报销" });
        var blank = await search.Function.InvokeAsync(new AIFunctionArguments
        {
            ["question"] = "报销", ["intent"] = "   "
        });
        var tooLong = await search.Function.InvokeAsync(new AIFunctionArguments
        {
            ["question"] = "报销", ["intent"] = new string('意', 301)
        });

        Assert.Contains("invalid_argument", missing?.ToString(), StringComparison.Ordinal);
        Assert.Contains("invalid_argument", blank?.ToString(), StringComparison.Ordinal);
        Assert.Contains("invalid_argument", tooLong?.ToString(), StringComparison.Ordinal);
        await retriever.DidNotReceiveWithAnyArgs().RetrieveAsync(default!, default);
    }

    [Fact]
    public async Task 重复正文命中_返回seen指针且不重复下发片段正文()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var source = Create(retriever: retriever);
        var scope = Scope();

        var first = await InvokeSearchAsync(source, "问题一", scope);
        var second = await InvokeSearchAsync(source, "问题二", scope);

        Assert.Contains("\"seen\":false", first, StringComparison.Ordinal);
        Assert.Contains("\"seen\":true", second, StringComparison.Ordinal);
        Assert.Contains("pointer", second, StringComparison.Ordinal);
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
        reader.ReadChunksWindowAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<int>(), Arg.Any<IReadOnlyCollection<long>?>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var anchors = callInfo.ArgAt<IReadOnlyCollection<long>>(2).First();
                return Task.FromResult<IReadOnlyList<AiDocumentChunkReadResult>>(
                    [new AiDocumentChunkReadResult(anchors, 11, 1, "库A", 5, "甲.md", "CODE-A",
                        new string('字', 8_000), "第5节", 8, 1, 8_000)]);
            });
        var source = Create(reader: reader);
        var functions = await source.GetFunctionsAsync(Context(depth: AiAgenticDepths.Low), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);

        for (var i = 101; i <= 104; i++)
        {
            var ok = await read.Function.InvokeAsync(new AIFunctionArguments
            {
                ["documentId"] = "11", ["anchorChunkIds"] = new[] { i.ToString(CultureInfo.InvariantCulture) }
            });
            Assert.Contains("\"status\":\"ok\"", ok?.ToString(), StringComparison.Ordinal);
        }

        var fifth = await read.Function.InvokeAsync(new AIFunctionArguments
        {
            ["documentId"] = "11", ["anchorChunkIds"] = Anchor105
        });
        Assert.Contains("retrieval_budget_exhausted", fifth?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 精读应把当轮绑定库集合透传窗口端口并支持邻域()
    {
        var reader = Substitute.For<IAiKnowledgeDocumentReader>();
        reader.ReadChunksWindowAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<int>(), Arg.Any<IReadOnlyCollection<long>?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiDocumentChunkReadResult>>([
                new AiDocumentChunkReadResult(100, 11, 1, "库A", 4, "甲.md", "CODE-A", "邻域前", null, null, 0, 2),
                new AiDocumentChunkReadResult(101, 11, 1, "库A", 5, "甲.md", "CODE-A", "锚点正文", "第5节", null, 0, 4)
            ]));
        var source = Create(reader: reader);
        var functions = await source.GetFunctionsAsync(Context(knowledgeIds: [1, 2]), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);

        var result = await read.Function.InvokeAsync(new AIFunctionArguments
        {
            ["documentId"] = "11",
            ["anchorChunkIds"] = Anchor101,
            ["numberNeighbors"] = 1,
            ["raw"] = true
        });

        Assert.Contains("\"chunkId\":\"101\"", result?.ToString(), StringComparison.Ordinal);
        Assert.Contains("锚点正文", result?.ToString(), StringComparison.Ordinal);
        Assert.Contains("邻域前", result?.ToString(), StringComparison.Ordinal);
        await reader.Received(1).ReadChunksWindowAsync(7, 11,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 101 })), 1,
            Arg.Is<IReadOnlyCollection<long>?>(ids => ids != null && ids.SequenceEqual(new long[] { 1, 2 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 精读入参校验_非法文档或锚点ID或数量越界直接拒绝()
    {
        var reader = Substitute.For<IAiKnowledgeDocumentReader>();
        var source = Create(reader: reader);
        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);

        var badDoc = await read.Function.InvokeAsync(new AIFunctionArguments
        {
            ["documentId"] = "abc", ["anchorChunkIds"] = Anchor101
        });
        var emptyAnchors = await read.Function.InvokeAsync(new AIFunctionArguments
        {
            ["documentId"] = "11", ["anchorChunkIds"] = Array.Empty<string>()
        });
        var tooMany = await read.Function.InvokeAsync(new AIFunctionArguments
        {
            ["documentId"] = "11",
            ["anchorChunkIds"] = Enumerable.Range(1, 21).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray()
        });
        var badNeighbor = await read.Function.InvokeAsync(new AIFunctionArguments
        {
            ["documentId"] = "11", ["anchorChunkIds"] = Anchor101, ["numberNeighbors"] = 21
        });

        Assert.Contains("invalid_argument", badDoc?.ToString(), StringComparison.Ordinal);
        Assert.Contains("invalid_argument", emptyAnchors?.ToString(), StringComparison.Ordinal);
        Assert.Contains("invalid_argument", tooMany?.ToString(), StringComparison.Ordinal);
        Assert.Contains("invalid_argument", badNeighbor?.ToString(), StringComparison.Ordinal);
        await reader.DidNotReceiveWithAnyArgs().ReadChunksWindowAsync(default, default, default!, default, default, default);
    }

    [Fact]
    public async Task 精读Claim优先_输出statement与exact引文及ref_未核实引文不输出quote()
    {
        var reader = Substitute.For<IAiKnowledgeDocumentReader>();
        reader.ReadChunksWindowAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<int>(), Arg.Any<IReadOnlyCollection<long>?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiDocumentChunkReadResult>>([
                new AiDocumentChunkReadResult(101, 11, 1, "库A", 5, "甲.md", "CODE-A", "锚点原文", "第5节", null, 0, 4)
            ]));
        var claimReader = Substitute.For<IAiKnowledgeClaimReader>();
        claimReader.ListByChunksAsync(Arg.Any<KnowledgeClaimQuery>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                new KnowledgeClaimItem(1, 101, 11, 1, "主张一", "逐字引文一", 0, 4, AiKnowledgeClaimQuoteStatus.Exact, 5, "甲.md"),
                new KnowledgeClaimItem(2, 101, 11, 1, "主张二", "未核对引文", null, null, AiKnowledgeClaimQuoteStatus.Unverified, 5, "甲.md")
            ]);
        var source = Create(reader: reader, claimReader: claimReader);
        var functions = await source.GetFunctionsAsync(Context(), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);

        var result = await read.Function.InvokeAsync(new AIFunctionArguments
        {
            ["documentId"] = "11", ["anchorChunkIds"] = Anchor101
        });
        var text = result?.ToString() ?? string.Empty;

        Assert.Contains("主张一", text, StringComparison.Ordinal);
        Assert.Contains("逐字引文一", text, StringComparison.Ordinal);
        Assert.Contains("\"ref\":\"[ID:1]\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("未核对引文", text, StringComparison.Ordinal);
        await claimReader.Received(1).ListByChunksAsync(Arg.Any<KnowledgeClaimQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 检索返回顶部带Claim区块且引用指向入账编号()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Result());
        var claimReader = Substitute.For<IAiKnowledgeClaimReader>();
        claimReader.ListByChunksAsync(Arg.Any<KnowledgeClaimQuery>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                new KnowledgeClaimItem(1, 3, 2, 1, "报销上限为五百", "五百元", 0, 3, AiKnowledgeClaimQuoteStatus.Exact, 4, "甲.md")
            ]);
        var source = Create(retriever: retriever, claimReader: claimReader);

        var result = await InvokeSearchAsync(source, "报销标准", Scope());

        Assert.True(result.IndexOf("claims", StringComparison.Ordinal) < result.IndexOf("hits", StringComparison.Ordinal));
        Assert.Contains("报销上限为五百", result, StringComparison.Ordinal);
        Assert.Contains("\"ref\":\"[ID:1]\"", result, StringComparison.Ordinal);
        Assert.True(claimReader.ReceivedCalls().Any());
    }

    [Fact]
    public async Task 字符预算耗尽_列举文档被拦截且不触达读取端口()
    {
        var reader = Substitute.For<IAiKnowledgeDocumentReader>();
        reader.ReadChunksWindowAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<int>(), Arg.Any<IReadOnlyCollection<long>?>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var anchors = callInfo.ArgAt<IReadOnlyCollection<long>>(2).First();
                return Task.FromResult<IReadOnlyList<AiDocumentChunkReadResult>>(
                    [new AiDocumentChunkReadResult(anchors, 11, 1, "库A", 5, "甲.md", "CODE-A",
                        new string('字', 8_000), null, null, 0, 8_000)]);
            });
        var source = Create(reader: reader);
        var functions = await source.GetFunctionsAsync(Context(depth: AiAgenticDepths.Low), CancellationToken.None);
        var read = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ReadChunkToolName);
        var list = functions.Single(item => item.Descriptor.Name == AiToolCatalog.ListDocumentsToolName);

        for (var i = 101; i <= 104; i++)
        {
            Assert.Contains("\"status\":\"ok\"",
                (await read.Function.InvokeAsync(new AIFunctionArguments
                {
                    ["documentId"] = "11", ["anchorChunkIds"] = new[] { i.ToString(CultureInfo.InvariantCulture) }
                }))?.ToString(), StringComparison.Ordinal);
        }

        var result = await list.Function.InvokeAsync(new AIFunctionArguments());

        Assert.Contains("retrieval_budget_exhausted", result?.ToString(), StringComparison.Ordinal);
        await reader.DidNotReceive().ListVisibleDocumentsAsync(Arg.Any<long>(), Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 命中未精读达到三条_看门狗提示只出现一次()
    {
        var retriever = Substitute.For<IKnowledgeRetriever>();
        retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeRetrievalResult([],
                [Hit, Hit with { ChunkId = 4 }, Hit with { ChunkId = 5 }]));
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
        // low 档墙钟上限 60 秒；推进到超限后，下一轮检索在发起前即被拦截
        clock.Advance(TimeSpan.FromSeconds(61));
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
        listener.EnableMeasurementEvents(AiKnowledgeMetrics.AgenticRoundCount);

        Assert.Contains("\"status\":\"ok\"", await InvokeSearchAsync(source, "问题一", scope));
        Assert.Contains("\"status\":\"ok\"", await InvokeSearchAsync(source, "问题二", scope));
        Assert.Contains("\"status\":\"ok\"", await InvokeSearchAsync(source, "问题二", scope));
        Assert.Contains("retrieval_repeat_blocked", await InvokeSearchAsync(source, "问题二", scope));

        var rounds = measurements
            .Where(item => item.Tags.Any(tag => tag.Key == "agentId" && Equals(tag.Value, 1L)))
            .ToList();
        Assert.Equal(3, rounds.Count);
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
        bool enabled = true, IAiKnowledgeClaimReader? claimReader = null, bool intentRequired = false)
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Rag = new AiRagOptions
            {
                AgenticRetrievalEnabled = enabled,
                Judge = new AiRagJudgeOptions { IntentRequired = intentRequired }
            },
            Tools = new AiToolRuntimeOptions { MaxCallsPerTurn = 8 }
        });
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => Task.FromResult(callInfo.ArgAt<string>(0)));
        IEnumerable<IKnowledgeRetriever> retrievers = retriever is null ? [] : [retriever];
        IEnumerable<IAiKnowledgeDocumentReader> readers = reader is null ? [] : [reader];
        IEnumerable<IAiKnowledgeGrepReader> grepReaders = grepReader is null ? [] : [grepReader];
        IEnumerable<IAiKnowledgeClaimReader> claimReaders = claimReader is null ? [] : [claimReader];
        return new RetrievalToolSource(
        [
            new SearchKnowledgeRetrievalTool(retrievers, claimReaders, masker, options,
                NullLogger<SearchKnowledgeRetrievalTool>.Instance),
            new ReadChunkRetrievalTool(readers, claimReaders, masker,
                NullLogger<ReadChunkRetrievalTool>.Instance),
            new ListDocumentsRetrievalTool(readers, masker),
            new GrepChunksRetrievalTool(grepReaders, masker, options),
            new SearchMetadataRetrievalTool([], masker)
        ],
            options,
            NullLogger<RetrievalToolSource>.Instance);
    }
}
