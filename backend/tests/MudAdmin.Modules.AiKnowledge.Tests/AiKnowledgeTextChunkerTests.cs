using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Tests;

public sealed class AiKnowledgeTextChunkerTests
{
    private static readonly int[] ExpectedChunkLengths = [100, 100, 90];

    [Fact]
    public void 分段应优先在句末边界切分并保留指定重叠()
    {
        var text = string.Concat(Enumerable.Repeat("甲。", 80));

        var chunks = AiKnowledgeTextChunker.Split(text, 100, 10);

        Assert.Equal(2, chunks.Count);
        Assert.Equal(string.Concat(Enumerable.Repeat("甲。", 50)), chunks[0]);
        Assert.Equal(string.Concat(Enumerable.Repeat("甲。", 35)), chunks[1]);
        Assert.StartsWith(chunks[0][^10..], chunks[1], StringComparison.Ordinal);
        Assert.Equal(chunks, AiKnowledgeTextChunker.Split(text, 100, 10));
    }

    [Fact]
    public void 无分隔符文本应按目标长度切分并保留重叠()
    {
        var text = new string('a', 250);

        var chunks = AiKnowledgeTextChunker.Split(text, 100, 20);

        Assert.Equal(ExpectedChunkLengths, chunks.Select(chunk => chunk.Length));
        Assert.Equal(chunks[0][^20..], chunks[1][..20]);
        Assert.Equal(chunks[1][^20..], chunks[2][..20]);
        Assert.Equal(text[^90..], chunks[2]);
    }

    [Fact]
    public void 空文本应拒绝索引()
    {
        Assert.Throws<DomainException>(() => AiKnowledgeTextChunker.Split(" \r\n ", 100, 20));
    }

    [Theory]
    [InlineData(99, 0)]
    [InlineData(100, -1)]
    [InlineData(100, 100)]
    [InlineData(100, 101)]
    public void 非法分段配置应拒绝启动(int targetChars, int overlapChars)
    {
        Assert.Throws<InvalidOperationException>(() =>
            AiKnowledgeTextChunker.Split("有效文本", targetChars, overlapChars));
    }

    [Fact]
    public void Token估算应按英文四字符和中文单字符计算()
    {
        Assert.Equal(3, AiKnowledgeTextChunker.EstimateTokens("abcd中文"));
        Assert.Equal(1, AiKnowledgeTextChunker.EstimateTokens("ab"));
        Assert.Equal(2, AiKnowledgeTextChunker.EstimateTokens("中文"));
    }
}
