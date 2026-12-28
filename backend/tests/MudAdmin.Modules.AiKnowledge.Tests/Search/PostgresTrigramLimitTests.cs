using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Persistence.Search;

namespace MudAdmin.Modules.AiKnowledge.Tests.Search;

/// <summary>
/// pg_trgm 分批 OR 合并的召回面回归：每批各取 limit，合并后必须再按调用方上限收敛。
/// </summary>
public sealed class PostgresTrigramLimitTests
{
    [Fact]
    public void 跨批合并结果应按候选预算截断()
    {
        var merged = Enumerable.Range(1, 9).Select(id => new AiKnowledgeKeywordChunk(
            id, 100, 200, $"正文 {id}", null, null)).ToArray();

        var capped = PostgresTrigramKeywordSearchDialect.TakeLimit(merged, 4);

        Assert.Equal(4, capped.Count);
        Assert.Equal([1L, 2L, 3L, 4L], capped.Select(chunk => chunk.ChunkId));
    }

    [Fact]
    public void 检索词应按固定批量切分供OR查询()
    {
        // TermBatchSize 是 pg_trgm GIN 收益与 SQL 复杂度之间的既定权衡，不得随意放大。
        Assert.Equal(4, PostgresTrigramKeywordSearchDialect.TermBatchSize);
    }
}
