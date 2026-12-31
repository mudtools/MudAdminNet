using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

using Microsoft.Extensions.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// 表格行分组器：<c>table</c> 预设按数据行数切片的唯一实现，
/// 与递归策略的字符预算切片共用同一套“什么算表格行 / 表头含不含分隔行”口径。
/// </summary>
public sealed class TableRowGrouperTests
{
    private static string BuildTable(int rows)
    {
        var lines = new List<string> { "| 编号 | 名称 |", "| --- | --- |" };
        for (var index = 1; index <= rows; index++)
        {
            lines.Add($"| {index} | 项目{index} |");
        }

        return string.Join("\n", lines);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    public void 按行数分组应每片复制表头且区间为连续原文切片(int rowsPerChunk)
    {
        const int rows = 7;
        var table = BuildTable(rows);

        var hit = TableRowGrouper.TryGroupByRowCount(table, 0, table.Length, rowsPerChunk, out var slices);

        Assert.True(hit);
        var expectedSlices = (int)Math.Ceiling(rows / (double)rowsPerChunk);
        Assert.Equal(expectedSlices, slices.Count);
        var header = "| 编号 | 名称 |\n| --- | --- |\n";
        Assert.All(slices, slice => Assert.Equal(header, slice.Prefix));
        foreach (var slice in slices)
        {
            // 每片必须完整覆盖若干数据行：起点是行首、终点是行尾（不含换行）
            Assert.Equal('|', table[slice.Span.Start]);
            Assert.True(slice.Span.End == table.Length || table[slice.Span.End] == '\n');
        }

        // 各片正文拼接后必须恰好覆盖全部数据行，且不重叠、不回退
        var covered = string.Join("\n", slices.Select(slice => table[slice.Span.Start..slice.Span.End]));
        var dataRows = table.Split('\n').Skip(2);
        Assert.Equal(string.Join("\n", dataRows), covered);
    }

    [Fact]
    public void 表格预设切片应显式标记表格内容类别()
    {
        var table = BuildTable(7);
        var chunker = CreateChunker(AiRagOptions.ChunkingStrategyRecursive, parentChild: false);

        var request = new ChunkRequest(
            [new DocumentSection(table, Kind: DocumentSectionKind.Table)], table);
        var chunks = chunker.Chunk(request,
            new ChunkPolicy(Preset: AiKnowledgeChunkingPresets.Table, TableRowsPerChunk: 2));

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk => Assert.Equal(ChunkContentKind.Table, chunk.ContentKind));
    }

    [Fact]
    public void 非表格文本不应被当作表格分组()
    {
        const string text = "普通段落第一行。\n普通段落第二行。";

        Assert.False(TableRowGrouper.TryGroupByRowCount(text, 0, text.Length, 2, out _));
        Assert.False(TableRowGrouper.TrySliceByChars(text, 0, text.Length, 100, out _));
    }

    [Fact]
    public void 行数非法时应返回false而不是抛异常()
    {
        var table = BuildTable(3);

        Assert.False(TableRowGrouper.TryGroupByRowCount(table, 0, table.Length, 0, out _));
        Assert.False(TableRowGrouper.TryGroupByRowCount(table, 0, table.Length, -1, out _));
    }

    [Fact]
    public void 空正文区域不应让分块失败且坐标契约仍成立()
    {
        //：纯图形区域 Text 为空，但必须存活到索引侧；分块阶段不得因此抛异常或产出越界坐标
        var sections = new List<DocumentSection>
        {
            new(string.Empty, Page: 1, Top: 300, Left: 50, Kind: DocumentSectionKind.Figure,
                RegionLabel: "image"),
            new("正文段落" + new string('甲', 200), Page: 1)
        };
        var text = string.Join("\n", sections.Select(section => section.Text));

        var chunker = CreateChunker(AiRagOptions.ChunkingStrategyHierarchical, parentChild: true);
        var chunks = chunker.Chunk(new ChunkRequest(sections, text));

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk =>
        {
            Assert.True(chunk.StartPosition <= chunk.EndPosition);
            Assert.True(chunk.EndPosition <= text.Length);
            var body = text[chunk.StartPosition..chunk.EndPosition];
            Assert.Equal(chunk.PrefixText.Length == 0 ? body : chunk.PrefixText + body, chunk.Text);
        });
        Assert.Contains(chunks, chunk => chunk.Page == 1);
    }

    [Fact]
    public void 零长占位块的坐标契约自检应通过而非空间区间被拒()
    {
        const string text = "正文";
        var chunks = new List<TextChunk>
        {
            new()
            {
                Text = string.Empty,
                PrefixText = string.Empty,
                ChunkIndex = 0,
                StartPosition = 0,
                EndPosition = 0,
                ContentKind = ChunkContentKind.Placeholder
            }
        };

        ChunkCoordinateContract.Verify(text, chunks);
    }

    [Fact]
    public void 区间非空但正文为空的块应被坐标契约拒绝()
    {
        const string text = "正文";
        var chunks = new List<TextChunk>
        {
            new() { Text = string.Empty, PrefixText = string.Empty, ChunkIndex = 0, StartPosition = 0, EndPosition = 2 }
        };

        var exception = Assert.Throws<MudAdmin.SharedKernel.Exceptions.DomainException>(
            () => ChunkCoordinateContract.Verify(text, chunks));

        Assert.Contains("正文与坐标区间不一致", exception.Message, StringComparison.Ordinal);
    }

    private static KnowledgeChunker CreateChunker(string strategyName, bool parentChild)
        => new(Options.Create(new AiRagOptions
        {
            ChunkingStrategy = strategyName,
            ChunkTargetChars = 60,
            ChunkOverlapChars = 0,
            ParentChildEnabled = parentChild,
            ParentChunkTargetChars = 180
        }));
}
