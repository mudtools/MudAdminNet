using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class RetrievalByChildrenTests
{
    private static AiKnowledgeCitationRow Row(long chunkId, string content, string? parentKey,
        long documentId = 1)
        => new(chunkId, 10, documentId, (int)chunkId, content, "文件.txt", "T1", "测试知识库", 10, 0, 0, null, null,
            parentKey);

    [Fact]
    public void 同一父块下的子块应聚合为一条候选并取均值()
    {
        var candidates = new (AiKnowledgeCitationRow, double)[]
        {
            (Row(1, "子块一", "p1"), 0.9),
            (Row(2, "子块二", "p1"), 0.5)
        };
        var parents = new Dictionary<(long DocumentId, string ParentKey), string> { [(1, "p1")] = "父块正文" };

        var promoted = RetrievalByChildren.Promote(candidates, parents);

        var single = Assert.Single(promoted);
        Assert.Equal(1, single.Row.ChunkId);
        Assert.Equal("父块正文", single.Feed);
        Assert.Equal(0.7, single.Score, 6);
        Assert.Equal(2, single.ChildCount);
    }

    [Fact]
    public void 父行缺失时应保留子块原文()
    {
        var candidates = new (AiKnowledgeCitationRow, double)[]
        {
            (Row(1, "子块一", "p1"), 0.9),
            (Row(2, "子块二", "p1"), 0.8)
        };

        var promoted = RetrievalByChildren.Promote(candidates,
            new Dictionary<(long DocumentId, string ParentKey), string>());

        Assert.Equal(2, promoted.Count);
        Assert.All(promoted, candidate => Assert.Equal(candidate.Row.Content, candidate.Feed));
    }

    [Fact]
    public void 无父块键的短文档块应原样保留()
    {
        var candidates = new (AiKnowledgeCitationRow, double)[] { (Row(1, "整篇", null), 0.9) };

        var promoted = RetrievalByChildren.Promote(candidates,
            new Dictionary<(long DocumentId, string ParentKey), string> { [(1, "p1")] = "父块正文" });

        var single = Assert.Single(promoted);
        Assert.Equal("整篇", single.Feed);
        Assert.Equal(1, single.ChildCount);
    }

    [Fact]
    public void 不同文档的同名父块键不应合并()
    {
        var candidates = new (AiKnowledgeCitationRow, double)[]
        {
            (Row(1, "文档一子块", "p1", documentId: 1), 0.9),
            (Row(2, "文档二子块", "p1", documentId: 2), 0.8)
        };
        var parents = new Dictionary<(long DocumentId, string ParentKey), string>
        {
            [(1, "p1")] = "文档一父块",
            [(2, "p1")] = "文档二父块"
        };

        var promoted = RetrievalByChildren.Promote(candidates, parents);

        Assert.Equal(2, promoted.Count);
        Assert.Equal("文档一父块", promoted[0].Feed);
        Assert.Equal("文档二父块", promoted[1].Feed);
    }

    [Fact]
    public void 提升后应按均值分重新降序且引用指向最高分子块()
    {
        var candidates = new (AiKnowledgeCitationRow, double)[]
        {
            (Row(1, "A1", "pa"), 0.9),
            (Row(2, "A2", "pa"), 0.3),
            (Row(3, "B1", "pb"), 0.8)
        };
        var parents = new Dictionary<(long DocumentId, string ParentKey), string>
        {
            [(1, "pa")] = "父块A",
            [(1, "pb")] = "父块B"
        };

        var promoted = RetrievalByChildren.Promote(candidates, parents);

        // A 组均值 0.6，低于 B 组 0.8，排序应随之翻转。
        Assert.Equal([3L, 1L], promoted.Select(a => a.Row.ChunkId));
        Assert.Equal("父块B", promoted[0].Feed);
    }
}
