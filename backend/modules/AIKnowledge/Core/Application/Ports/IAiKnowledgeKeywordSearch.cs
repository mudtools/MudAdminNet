namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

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
    /// <para>
    /// <paramref name="trace"/> 为可选的召回调试采集器：全文索引回退 LIKE 时记
    /// <c>keyword_channel_fallback=like</c>；传空实现（默认）时不产生任何额外开销。
    /// </para>
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeKeywordChunk>> ListKeywordChunksAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<string> keywords, int maxRows,
        string query, IReadOnlyCollection<long>? documentIds = null, IRetrievalTraceSink? trace = null,
        CancellationToken ct = default);

    /// <summary>
    /// 词项文档频率统计：N 为可见已发布块总数，df 为包含该词项的块数（按块去重）。
    /// 规模超过配置阈值时 df 返回空字典（各词项 IDF 退化为同值），不阻断检索。
    /// </summary>
    Task<AiKeywordTermStatistics> GetTermStatisticsAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<string> terms,
        IReadOnlyCollection<long>? documentIds = null, CancellationToken ct = default);
}

public sealed record AiKnowledgeKeywordChunk(
    long ChunkId,
    long KnowledgeId,
    long DocumentId,
    string Content,
    string? Keywords = null,
    string? Questions = null);

/// <summary>关键词通道 IDF 统计快照（N 与逐词项 df）。</summary>
public sealed record AiKeywordTermStatistics(
    long TotalChunks,
    IReadOnlyDictionary<string, int> DocumentFrequency);
