using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Compile;

/// <summary>
/// 页索引构建回归：分页/纯文本/混排三种输入下都要给出可定位锚点行，
/// 且每行带确定性摘要预览（FR-A.3）。
/// </summary>
public sealed class PageIndexBuilderTests
{
    private static readonly long[] AnchorIds = Enumerable.Range(1, 64).Select(index => (long)(5000 + index)).ToArray();

    [Fact]
    public void 分页块_生成页码标题摘要与锚点()
    {
        var builder = new PageIndexBuilder(Ids());
        var chunks = new[]
        {
            Chunk(1, "第一章", 1, page: 1),
            Chunk(2, "细则", 2, page: 1),
            Chunk(3, null, 3, page: 2)
        };

        var rows = builder.Build(1, 11, chunks);

        Assert.Equal(2, rows.Count);
        Assert.Equal(1, rows[0].PageNo);
        Assert.Equal("第一章", rows[0].Title);
        Assert.NotNull(rows[0].Summary);
        Assert.Contains("第一章正文", rows[0].Summary);
        Assert.Equal([1L, 2L], rows[0].GetAnchorChunkIds());
        Assert.Equal(2, rows[1].PageNo);
        Assert.Equal([3L], rows[1].GetAnchorChunkIds());
    }

    [Fact]
    public void 纯文本块_按段落窗口从一起页()
    {
        var builder = new PageIndexBuilder(Ids());
        var chunks = Enumerable.Range(1, 12)
            .Select(index => Chunk(index, null, index, page: null))
            .ToArray();

        var rows = builder.Build(1, 11, chunks, paragraphWindowSize: 5);

        Assert.Equal(3, rows.Count);
        Assert.Equal([1, 2, 3], rows.Select(row => row.PageNo));
        Assert.Equal(12, rows.Sum(row => row.GetAnchorChunkIds().Count));
    }

    [Fact]
    public void 混排页码_无页块续接最大页码且不丢块()
    {
        var builder = new PageIndexBuilder(Ids());
        var chunks = new List<AiKnowledgeCompileChunkView>
        {
            Chunk(1, "分页一", 1, page: 1),
            Chunk(2, "分页二", 2, page: 2),
            Chunk(3, "无页一", 3, page: null),
            Chunk(4, "无页二", 4, page: null),
            Chunk(5, "无页三", 5, page: null)
        };

        var rows = builder.Build(1, 11, chunks, paragraphWindowSize: 2);

        Assert.Equal(4, rows.Count);
        Assert.Equal([1, 2, 3, 4], rows.Select(row => row.PageNo));
        var anchored = rows.SelectMany(row => row.GetAnchorChunkIds()).ToList();
        Assert.Equal([1L, 2L, 3L, 4L, 5L], anchored.Order().ToList());
    }

    [Fact]
    public void 摘要_折叠空白并按上限截断()
    {
        var builder = new PageIndexBuilder(Ids());
        var longText = string.Concat(Enumerable.Repeat("甲 乙\n丙\t丁 ", 60));
        var chunks = new[] { Chunk(1, null, 1, content: longText) };

        var rows = builder.Build(1, 11, chunks);

        Assert.Single(rows);
        var summary = rows[0].Summary;
        Assert.NotNull(summary);
        Assert.InRange(summary!.Length, PageIndexBuilder.SummaryPreviewChars - 4,
            PageIndexBuilder.SummaryPreviewChars);
        Assert.DoesNotContain('\n', summary);
        Assert.DoesNotContain('\t', summary);
        Assert.DoesNotContain("  ", summary);
    }

    private static AiKnowledgeCompileChunkView Chunk(long chunkId, string? heading, int chunkNo,
        string? content = null, int? page = null)
        => new(chunkId, chunkNo, content ?? $"{heading ?? "正文"}正文", heading,
            heading is null ? null : 1, page, 0, 6, IsVisible: true);
    private static IIdGenerator Ids()
    {
        var generator = Substitute.For<IIdGenerator>();
        var sequence = AnchorIds.GetEnumerator();
        generator.NextId().Returns(_ => sequence.MoveNext() ? sequence.Current : 99_999L);
        return generator;
    }
}
