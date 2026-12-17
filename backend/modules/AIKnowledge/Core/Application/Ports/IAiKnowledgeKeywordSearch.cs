namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>关键词召回端口：在可见且已发布的知识库分段中检索，返回候选（未打分）。</summary>
public interface IAiKnowledgeKeywordSearch
{
    /// <summary>
    /// 关键词召回：在可见且已发布的知识库分段中检索，返回候选（未打分）。
    /// <para>
    /// <paramref name="query"/> 为原始问题，用于数据库全文索引（SQLite FTS5 / PostgreSQL pg_trgm）；
    /// <paramref name="keywords"/> 仍由 <c>AiKnowledgeKeywordSearch.Tokenize</c> 产生，供 LIKE 降级与内存打分。
    /// 全文索引不可用、未启用或查询词过短时自动回退 LIKE，打分与排序始终由
    /// <c>AiKnowledgeKeywordSearch</c> 在内存完成，保证 RRF 语义不变。
    /// </para>
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeKeywordChunk>> ListKeywordChunksAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<string> keywords, int maxRows,
        string query, IReadOnlyCollection<long>? documentIds = null, CancellationToken ct = default);
}

public sealed record AiKnowledgeKeywordChunk(
    long ChunkId,
    long KnowledgeId,
    long DocumentId,
    string Content,
    string? Keywords = null,
    string? Questions = null);
