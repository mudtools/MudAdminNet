using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// 库级表格行粒度：<c>table</c> 预设下每 N 个数据行一片，
/// 表头原文进 <see cref="TextChunk.PrefixText"/>；未配置时必须逐位沿用既有整表路径。
/// </summary>
public sealed class TableRowsPerChunkTests
{
    private const string Header = "| 编号 | 名称 |\n| --- | --- |";

    // 目标字符刻意小于整表：否则 B3「全文不超过一个目标块」会先短路，根本走不到表格行粒度分支。
    private static KnowledgeChunker CreateChunker(int targetChars = 50)
        => new(Options.Create(new AiRagOptions
        {
            ChunkTargetChars = targetChars,
            ChunkOverlapChars = 0,
            ParentChildEnabled = false
        }));

    private static (List<DocumentSection> Sections, string FullText) BuildTable(int rows)
    {
        var body = string.Join('\n', Enumerable.Range(1, rows).Select(index => $"| {index} | 项目{index} |"));
        var text = $"{Header}\n{body}";
        return ([new DocumentSection(text, Kind: DocumentSectionKind.Table, Page: 1)], text);
    }

    [Fact]
    public void 表格预设计每两块应产出三片且表头进前缀()
    {
        var (sections, text) = BuildTable(5);

        var chunks = CreateChunker().Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = "table", TableRowsPerChunk = 2 });

        Assert.Equal(3, chunks.Count);
        Assert.All(chunks, chunk =>
        {
            Assert.Equal($"{Header}\n", chunk.PrefixText);
            // 坐标契约：Text == PrefixText + fullText[Start..End]。
            Assert.Equal(chunk.PrefixText + text[chunk.StartPosition..chunk.EndPosition], chunk.Text);
            Assert.True(chunk.IsVisible);
        });
        Assert.Equal(2, CountDataRows(chunks[0].Text));
        Assert.Equal(2, CountDataRows(chunks[1].Text));
        Assert.Equal(1, CountDataRows(chunks[2].Text));
    }

    [Fact]
    public void 行粒度切片应保持全文顺序且不丢数据行()
    {
        var (sections, text) = BuildTable(7);

        var chunks = CreateChunker().Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = "table", TableRowsPerChunk = 3 });

        Assert.Equal(3, chunks.Count);
        for (var index = 1; index < chunks.Count; index++)
        {
            Assert.True(chunks[index].StartPosition >= chunks[index - 1].EndPosition);
        }

        var expected = string.Join("\n", Enumerable.Range(1, 7).Select(index => $"| {index} | 项目{index} |"));
        var actual = string.Join("\n", chunks.Select(chunk => chunk.Text[(Header.Length + 1)..]));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void 未配置或配置零行粒度时应沿用既有路径()
    {
        var (sections, text) = BuildTable(5);

        var disabledNull = CreateChunker().Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = "table" });
        var disabledZero = CreateChunker().Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = "table", TableRowsPerChunk = 0 });
        var configured = CreateChunker().Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = "table", TableRowsPerChunk = 2 });

        // null 与 0 同义（关闭），两者必须逐位一致；显式配置则产出固定行分组。
        Assert.Equal(disabledNull.Count, disabledZero.Count);
        for (var index = 0; index < disabledNull.Count; index++)
        {
            Assert.Equal(disabledNull[index].StartPosition, disabledZero[index].StartPosition);
            Assert.Equal(disabledNull[index].EndPosition, disabledZero[index].EndPosition);
        }
        Assert.True(configured.Count > 1);
        Assert.All(configured, chunk => Assert.Equal($"{Header}\n", chunk.PrefixText));
    }

    private static int CountDataRows(string chunkText)
        => chunkText.Split('\n').Count(line => line.StartsWith("| ", StringComparison.Ordinal)
            && !line.StartsWith("| 编号", StringComparison.Ordinal)
            && !line.StartsWith("| ---", StringComparison.Ordinal));
}
