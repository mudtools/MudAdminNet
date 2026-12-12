using MudAdmin.Modules.AiKnowledge.Application.Chunking;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// Recursive 策略的表格感知切片：整段 Markdown 表格按数据行打包并重复表头；
/// 表头过大、只有表头、混合区间等场景必须退回通用递归且不丢内容。
/// </summary>
public sealed class RecursiveTableChunkingTests
{
    private const int TargetChars = 120;
    private const string TableHeader = "| 编号 | 名称 |\n| --- | --- |";

    private static ChunkingOptions CreateOptions() => new()
    {
        TargetChars = TargetChars,
        OverlapChars = 0
    };

    [Fact]
    public void 大表格应按行切片且每片重复表头()
    {
        const int rows = 40;
        var text = BuildTable(rows);

        var chunks = new RecursiveChunkingStrategy().Chunk(text, CreateOptions());

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk =>
        {
            Assert.Equal(TableHeader + "\n", chunk.PrefixText);
            Assert.Equal(chunk.PrefixText + text[chunk.StartPosition..chunk.EndPosition], chunk.Text);
            Assert.True(chunk.Text.Length <= TargetChars);
        });

        // 各片正文拼起来应恰好还原全部数据行（无内容丢失、无重复）。
        var expectedBody = string.Join("\n", Enumerable.Range(1, rows).Select(index => $"| {index} | 项目{index} |"));
        var actualBody = string.Join("\n", chunks.Select(chunk => chunk.Text[(TableHeader.Length + 1)..]));
        Assert.Equal(expectedBody, actualBody);
    }

    [Fact]
    public void 切片起始偏移应按文档顺序单调不回退()
    {
        var text = BuildTable(40);

        var chunks = new RecursiveChunkingStrategy().Chunk(text, CreateOptions());

        for (var index = 1; index < chunks.Count; index++)
        {
            Assert.True(chunks[index].StartPosition > chunks[index - 1].EndPosition);
            Assert.Equal(index, chunks[index].ChunkIndex);
        }
    }

    [Fact]
    public void 极宽表头应退化通用递归且不注入表格前缀()
    {
        var wideHeader = "| " + string.Join(" | ", Enumerable.Range(1, 30).Select(index => $"列{index}")) + " |";
        var text = wideHeader + "\n| --- | --- |\n| 1 | 数据 |";

        var chunks = new RecursiveChunkingStrategy().Chunk(text, CreateOptions());

        Assert.NotEmpty(chunks);
        Assert.Equal(0, chunks[0].StartPosition);
        Assert.All(chunks, chunk =>
        {
            Assert.Equal("", chunk.PrefixText);
            Assert.Equal(text[chunk.StartPosition..chunk.EndPosition], chunk.Text);
            Assert.True(chunk.Text.Length <= TargetChars);
        });
    }

    [Fact]
    public void 只有表头没有数据行时不应吞掉后续内容()
    {
        var wideHeader = "| " + string.Join(" | ", Enumerable.Range(1, 30).Select(index => $"列{index}")) + " |";
        var text = wideHeader + "\n| --- | --- |\n\n后续段落一。后续段落二。";

        var chunks = new RecursiveChunkingStrategy().Chunk(text, CreateOptions());

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk =>
        {
            Assert.Equal("", chunk.PrefixText);
            Assert.Equal(text[chunk.StartPosition..chunk.EndPosition], chunk.Text);
        });
        Assert.Equal(text.Length, chunks[^1].EndPosition);
    }

    [Fact]
    public void 表格后的普通段落不应把数据行当重叠前缀()
    {
        var text = BuildTable(40) + "\n\n后续说明段落。";

        var chunks = new RecursiveChunkingStrategy().Chunk(text, CreateOptions());

        var paragraphChunk = chunks[^1];
        Assert.Equal("后续说明段落。", paragraphChunk.Text);
        Assert.Equal("", paragraphChunk.PrefixText);
    }

    private static string BuildTable(int rows)
    {
        var lines = new List<string> { "| 编号 | 名称 |", "| --- | --- |" };
        for (var index = 1; index <= rows; index++)
        {
            lines.Add($"| {index} | 项目{index} |");
        }

        return string.Join("\n", lines) + "\n";
    }
}
