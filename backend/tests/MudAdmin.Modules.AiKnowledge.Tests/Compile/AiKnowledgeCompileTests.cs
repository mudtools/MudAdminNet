using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Compile;

/// <summary>
/// 结构树构建、编译 digest 与 Wiki 摘要编译测试：
/// 标题层级还原、无标题退化、预算耗尽不丢内容；digest 稳定性与敏感性；
/// Wiki 行数上限、失败降级保留标题、关键词口径。
/// </summary>
public sealed class AiKnowledgeCompileTests
{
    private static readonly long[] Ids = [101, 102, 103, 104, 105];

    [Fact]
    public void 有标题层级_还原树并挂载分段引用()
    {
        var chunks = new[]
        {
            Chunk(1, "引言正文", null, null, 1),
            Chunk(2, "第一章 总则", "第一章 总则", 1, 1),
            Chunk(3, "第一节 细则", "第一节 细则", 2, 1),
            Chunk(4, "细则正文", null, null, 1),
            Chunk(5, "第二章 附录", "第二章 附录", 1, 2)
        };

        var nodes = Builder().Build(1, 11, "甲.md", chunks);

        Assert.Equal(4, nodes.Count);
        Assert.Equal(["root", "section", "subsection", "section"],
            nodes.Select(node => node.NodeType));
        Assert.Equal(["1", "1.1", "1.1.1", "1.2"], nodes.Select(node => node.Path));
        Assert.Null(nodes[0].ParentId);
        Assert.Equal(nodes[0].Id, nodes[1].ParentId);
        Assert.Equal(nodes[1].Id, nodes[2].ParentId);
        Assert.Equal(nodes[0].Id, nodes[3].ParentId);
        Assert.Equal([1L], nodes[0].GetChunkRefs());
        Assert.Equal([2L], nodes[1].GetChunkRefs());
        Assert.Equal([3L, 4L], nodes[2].GetChunkRefs());
        Assert.Equal([5L], nodes[3].GetChunkRefs());
    }

    [Fact]
    public void 无标题文档_退化为单层根节点()
    {
        var chunks = new[] { Chunk(1, "第一段", null, null, 1), Chunk(2, "第二段", null, null, 1) };

        var nodes = Builder().Build(1, 11, "纯文本文档", chunks);

        var root = Assert.Single(nodes);
        Assert.Equal("root", root.NodeType);
        Assert.Equal("纯文本文档", root.Title);
        Assert.Equal([1L, 2L], root.GetChunkRefs());
    }

    [Fact]
    public void 节点预算耗尽_后续内容挂到最近节点且不丢()
    {
        var chunks = new[]
        {
            Chunk(1, "第一章", "第一章", 1, 1),
            Chunk(2, "正文一", null, null, 1),
            Chunk(3, "第二章", "第二章", 1, 1),
            Chunk(4, "正文二", null, null, 1)
        };

        var nodes = Builder().Build(1, 11, "甲.md", chunks, maxNodes: 2);

        Assert.Equal(2, nodes.Count);
        Assert.Equal([1L, 2L, 3L, 4L], nodes[0].GetChunkRefs().Concat(nodes[1].GetChunkRefs()).OrderBy(id => id));
        Assert.All(chunks, chunk => Assert.Contains(chunk.ChunkId,
            nodes.SelectMany(node => node.GetChunkRefs())));
    }

    [Fact]
    public void digest同输入稳定且随内容与开关变化()
    {
        var chunks = new[] { Chunk(1, "正文甲", "标题甲", 1, 1), Chunk(2, "正文乙", null, null, 1) };
        var baseline = Digest(chunks);

        Assert.Equal(5, AiKnowledgeCompileDigest.CurrentVersion);
        Assert.Equal(64, baseline.Length);
        Assert.Equal(baseline, Digest(chunks));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { WikiSummaryEnabled = true }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { SummarizerModelKey = "other-model" }));

        // 图谱/本体/Claim/语义合并开关是编译产物的一部分：变化必须重编，避免旧产物与新语义不一致。
        Assert.NotEqual(baseline, Digest(chunks, input => input with { GraphEnabled = true }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { OntologyEnabled = true }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { ClaimsEnabled = true }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { GraphMergeEnabled = true }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { IndexGeneration = 2 }));

        var changed = new[] { Chunk(1, "正文甲改", "标题甲", 1, 1), Chunk(2, "正文乙", null, null, 1) };
        Assert.NotEqual(baseline, Digest(changed));

        // 产物形态与证据门参数、提示词版本变化必须触发重建。
        Assert.NotEqual(baseline, Digest(chunks, input => input with { MaxEntitiesPerDoc = 50 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { StructureMaxNodes = 50 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { ParagraphWindowSize = 3 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { WikiMaxSections = 10 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { WikiMaxContentChars = 1_000 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { MaxClaimsPerDoc = 10 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { ClaimPerChunk = 3 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { ClaimBatchSize = 2 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { ClaimEvidenceGate = "hard" }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { MaxQuoteChars = 128 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { GraphMergeCandidateThreshold = 0.8 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { GraphMergeBatchWindowUsage = 0.3 }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { ClaimPromptVersion = "claim-v2" }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { WikiPromptVersion = "wiki-v2" }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { GraphExtractPromptVersion = "ge-v2" }));
        Assert.NotEqual(baseline, Digest(chunks, input => input with { GraphMergePromptVersion = "gm-v2" }));
    }

    private static string Digest(IReadOnlyList<AiKnowledgeCompileChunkView> chunks,
        Func<AiKnowledgeCompileDigestInput, AiKnowledgeCompileDigestInput>? mutate = null)
    {
        // digest v5 起严格绑定索引代次：同内容不同代次必须重编。
        var input = new AiKnowledgeCompileDigestInput(chunks, IndexGeneration: 1,
            WikiSummaryEnabled: false, SummarizerModelKey: "ai", GraphEnabled: false, OntologyEnabled: false,
            ClaimsEnabled: false, GraphMergeEnabled: false);
        return AiKnowledgeCompileDigest.Compute(mutate?.Invoke(input) ?? input);
    }

    [Fact]
    public async Task Wiki摘要关闭_不产出且不调用端口()
    {
        var summarizer = Substitute.For<IAiKnowledgeWikiSummarizer>();
        var compiler = new WikiSummarizer([summarizer], NullLogger<WikiSummarizer>.Instance);

        var rows = await compiler.SummarizeAsync(1, 11, 7, "甲.md",
            [Root(1), Section(2)], [Chunk(1, "正文", null, null, 1)], wikiSummaryEnabled: false);

        Assert.Empty(rows);
        await summarizer.DidNotReceive().SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Wiki摘要按文档与章节产出行并回传关键词()
    {
        var summarizer = Substitute.For<IAiKnowledgeWikiSummarizer>();
        summarizer.SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var request = callInfo.ArgAt<AiKnowledgeWikiRequest>(0);
                return Task.FromResult(new AiKnowledgeWikiResult(
                    $"摘要-{request.Title}", "甲,乙", Note: null));
            });
        var compiler = new WikiSummarizer([summarizer], NullLogger<WikiSummarizer>.Instance);

        var rows = await compiler.SummarizeAsync(1, 11, 7, "甲.md",
            [Root(100), Section(200), Section(201)],
            [Chunk(1, "第一章正文", "第一章", 1, 1), Chunk(2, "第二章正文", "第二章", 1, 1)],
            wikiSummaryEnabled: true);

        Assert.Equal(3, rows.Count);
        Assert.Equal(["document", "section", "section"], rows.Select(row => row.Scope));
        Assert.Equal([0L, 200L, 201L], rows.Select(row => row.RefId));
        Assert.All(rows, row => Assert.Equal(["甲", "乙"], row.GetKeywords()));
        Assert.Equal("摘要-甲.md", rows[0].Summary);
        await summarizer.Received(3).SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Wiki摘要章节数超限只取前若干章()
    {
        var summarizer = Substitute.For<IAiKnowledgeWikiSummarizer>();
        summarizer.SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AiKnowledgeWikiResult("摘要", null, Note: null)));
        var compiler = new WikiSummarizer([summarizer], NullLogger<WikiSummarizer>.Instance);
        var nodes = Enumerable.Range(0, WikiSummarizer.MaxSections + 6)
            .Select(index => Section(1000 + index)).ToArray();

        var rows = await compiler.SummarizeAsync(1, 11, 7, "甲.md", nodes,
            [Chunk(1, "正文", null, null, 1)], wikiSummaryEnabled: true);

        // 1 条文档级 + MaxSections 条章节级
        Assert.Equal(WikiSummarizer.MaxSections + 1, rows.Count);
        await summarizer.Received(WikiSummarizer.MaxSections + 1)
            .SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Wiki摘要端口失败_保留标题且摘要置空()
    {
        var summarizer = Substitute.For<IAiKnowledgeWikiSummarizer>();
        summarizer.SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AiKnowledgeWikiResult(null, null, "模型不可用")));
        var compiler = new WikiSummarizer([summarizer], NullLogger<WikiSummarizer>.Instance);

        var rows = await compiler.SummarizeAsync(1, 11, 7, "甲.md", [Root(100)],
            [Chunk(1, "正文", null, null, 1)], wikiSummaryEnabled: true);

        var row = Assert.Single(rows);
        Assert.Equal("甲.md", row.Title);
        Assert.Null(row.Summary);
        Assert.Empty(row.GetKeywords());
    }

    [Fact]
    public async Task Wiki摘要端口抛异常_降级为无摘要且不抛出()
    {
        var summarizer = Substitute.For<IAiKnowledgeWikiSummarizer>();
        summarizer.SummarizeAsync(Arg.Any<AiKnowledgeWikiRequest>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("模型不可用"));
        var compiler = new WikiSummarizer([summarizer], NullLogger<WikiSummarizer>.Instance);

        var rows = await compiler.SummarizeAsync(1, 11, 7, "甲.md", [Root(100), Section(200)],
            [Chunk(1, "正文", null, null, 1)], wikiSummaryEnabled: true);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.NotNull(row.Title);
            Assert.Null(row.Summary);
        });
    }

    private static StructureTreeBuilder Builder()
    {
        var ids = Substitute.For<IIdGenerator>();
        var sequence = Ids.Select(id => (long)id).GetEnumerator();
        ids.NextId().Returns(_ => sequence.MoveNext() ? sequence.Current : 999L);
        return new StructureTreeBuilder(ids);
    }

    private static AiKnowledgeCompileChunkView Chunk(long chunkId, string content, string? heading,
        int? headingLevel, int? page) =>
        new(chunkId, 1, content, heading, headingLevel, page, 0, content.Length, IsVisible: true);

    private static AiKnowledgeStructureNode Root(long id)
    {
        var node = AiKnowledgeStructureNode.Create(1, 11, parentId: null, AiKnowledgeStructureNode.TypeRoot,
            "甲.md", 0, 1, "1", null);
        node.Id = id;
        return node;
    }

    private static AiKnowledgeStructureNode Section(long id)
    {
        var node = AiKnowledgeStructureNode.Create(1, 11, 100, AiKnowledgeStructureNode.TypeSection,
            "章节", 1, 1, "1.1", null);
        node.Id = id;
        return node;
    }
}
