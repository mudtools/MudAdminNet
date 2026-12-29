using FreeSql;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using System.Linq.Expressions;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Search;

/// <summary>
/// 关键词召回编排：按配置模式与数据库类型选择方言；全文索引未启用、术语过短或执行失败时统一回退 LIKE。
/// </summary>
public sealed partial class AiKnowledgeKeywordSearchReader(
    IFreeSql fsql,
    IEnumerable<IAiKnowledgeKeywordSearchDialect> dialects,
    IOptions<AiRagOptions> ragOptions,
    AiKeywordQueryNormalizer normalizer,
    ILogger<AiKnowledgeKeywordSearchReader> logger) : IAiKnowledgeKeywordSearch
{
    private readonly IAiKnowledgeKeywordSearchDialect[] _dialects = dialects.ToArray();

    /// <summary>全文索引回退 LIKE 的 trace 阶段名：预览按 <c>keyword_channel_fallback=like</c> 展示。</summary>
    private const string KeywordChannelFallbackStage = "keyword_channel_fallback";

    public async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> ListKeywordChunksAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<string> keywords, int maxRows,
        string query, IReadOnlyCollection<long>? documentIds = null, IRetrievalTraceSink? trace = null,
        CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        var tokens = keywords.Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(AiKnowledgeKeywordSearch.MaxTokens).ToArray();
        if (ids.Length == 0 || tokens.Length == 0)
        {
            return [];
        }
        var documentFilter = documentIds?.Distinct().ToArray();
        if (documentFilter is { Length: 0 })
        {
            return [];
        }
        var limit = Math.Clamp(maxRows, 1, 200);
        var mode = AiRagOptions.NormalizeHybridSearchMode(ragOptions.Value.HybridSearchMode);
        if (mode == AiRagOptions.HybridSearchModeLike)
        {
            AiKnowledgeMetrics.OnKeywordSearch("like");
            return await SearchWithLikeAsync(ids, tokens, limit, documentFilter, ct);
        }

        // 与 SQLite 路径统一术语来源：pg_trgm 的 gin_trgm_ops 只对三字及以上片段有效，
        // 过短时直接回退 LIKE，既走不了索引又污染候选。
        // 检索词上限可配（默认 8）：长查询不再只用前 4 个词，超出部分由方言分批 OR 并合并去重。
        var termLimit = Math.Clamp(ragOptions.Value.HybridSearchTermLimit, 1, 32);
        var terms = AiKnowledgeKeywordSearch.FullTextTerms(query, normalizer).Take(termLimit).ToArray();
        if (terms.Length == 0)
        {
            // 查询没有可用的全文检索词：同样计一次通道尝试（zero_term），否则回退数会大于检索数、触发率失真。
            AiKnowledgeMetrics.OnKeywordSearch("zero_term");
            return await FallbackLikeAsync(ids, tokens, limit, documentFilter, "zero_hit", trace, ct);
        }

        AiKnowledgeMetrics.OnKeywordSearch("fulltext");
        var dialect = _dialects.FirstOrDefault(item =>
            item.Mode != AiRagOptions.HybridSearchModeLike
            && item.Supports(fsql.Ado.DataType)
            && (mode == AiRagOptions.HybridSearchModeAuto || item.Mode == mode));
        if (dialect is null)
        {
            return await FallbackLikeAsync(ids, tokens, limit, documentFilter, "zero_hit", trace, ct);
        }

        try
        {
            var rows = await dialect.SearchAsync(fsql, ids, terms, limit, documentFilter, ct);
            if (rows.Count > 0)
            {
                return rows;
            }
            // 全文索引按字符片段匹配，改写/同义问题可能零命中；此时用 LIKE 粗筛兜底，避免关键词通道整体失效。
            Log.LogKeywordSearchNoHitFallback(logger, dialect.Mode);
            return await FallbackLikeAsync(ids, tokens, limit, documentFilter, "zero_hit", trace, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogKeywordSearchFallback(logger, ex, dialect.Mode);
            return await FallbackLikeAsync(ids, tokens, limit, documentFilter, "exception", trace, ct);
        }
    }

    /// <summary>
    /// LIKE 粗筛回退：带超时、计数与 trace。
    /// <para>
    /// 超时（<see cref="AiRagOptions.HybridSearchLikeFallbackTimeoutSeconds"/>）按零命中处理并单独以
    /// <c>reason=timeout</c> 计数，避免慢查询拖垮整轮检索；回退原因（zero_hit/exception/timeout）与
    /// <c>keyword_channel_fallback=like</c> 一并可观测。
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> FallbackLikeAsync(long[] ids, string[] tokens,
        int limit, long[]? documentIds, string reason, IRetrievalTraceSink? trace, CancellationToken ct)
    {
        var timeoutSeconds = ragOptions.Value.HybridSearchLikeFallbackTimeoutSeconds;
        var timedOut = false;
        IReadOnlyList<AiKnowledgeKeywordChunk> rows = [];
        if (timeoutSeconds <= 0)
        {
            rows = await SearchWithLikeAsync(ids, tokens, limit, documentIds, ct);
        }
        else
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                rows = await SearchWithLikeAsync(ids, tokens, limit, documentIds, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                timedOut = true;
                Log.LogKeywordLikeFallbackTimeout(logger, timeoutSeconds);
            }
        }

        AiKnowledgeMetrics.OnKeywordLikeFallback(timedOut ? "timeout" : reason);
        trace?.AddStage(KeywordChannelFallbackStage, 0, 0, "like");
        return rows;
    }

    private Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchWithLikeAsync(long[] ids, string[] tokens,
        int limit, long[]? documentIds, CancellationToken ct)
        => _dialects.First(item => item.Mode == AiRagOptions.HybridSearchModeLike)
            .SearchAsync(fsql, ids, tokens, limit, documentIds, ct);

    /// <summary>
    /// 统计可见已发布块的词项文档频率。规模超过 <c>KeywordScoring:MaxStatisticsChunks</c> 时跳过逐词项统计，
    /// df 返回空字典（各词项 IDF 同值），既保留可用性也避免全库逐词扫描拖垮检索。
    /// </summary>
    public async Task<AiKeywordTermStatistics> GetTermStatisticsAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<string> terms,
        IReadOnlyCollection<long>? documentIds = null, CancellationToken ct = default)
    {
        var empty = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var ids = knowledgeIds.Distinct().ToArray();
        var words = terms.Where(a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(AiKnowledgeKeywordSearch.MaxTokens)
            .ToArray();
        if (ids.Length == 0 || words.Length == 0)
        {
            return new AiKeywordTermStatistics(0, empty);
        }

        var documentFilter = documentIds?.Distinct().ToArray();
        var total = await CountPublishedChunksAsync(ids, documentFilter, null, ct);
        if (total == 0 || total > ragOptions.Value.KeywordScoring.MaxStatisticsChunks)
        {
            return new AiKeywordTermStatistics(total, empty);
        }

        var frequency = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
#pragma warning disable CA1304, CA1311, CA1862 // FreeSql 将 ToLower/Contains 翻译为 SQL，无法改用不变文化 API
        foreach (var term in words)
        {
            frequency[term] = (int)await CountPublishedChunksAsync(ids, documentFilter,
                (chunk, document, knowledge, target) =>
                    chunk.Content.ToLower().Contains(term)
                    || (chunk.Keywords != null && chunk.Keywords.ToLower().Contains(term))
                    || (chunk.Questions != null && chunk.Questions.ToLower().Contains(term)), ct);
        }
#pragma warning restore CA1304, CA1311, CA1862
        return new AiKeywordTermStatistics(total, frequency);
    }

    /// <summary>
    /// 统计可见已发布块：每次调用重建查询，避免 FreeSql 选择器复用导致的后续过滤失效；
    /// 词项过滤与关键词通道内存打分同口径（大小写不敏感）。
    /// </summary>
    private Task<long> CountPublishedChunksAsync(
        long[] knowledgeIds, long[]? documentIds,
        Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeBase, AiKnowledgeVectorTarget, bool>>? termFilter,
        CancellationToken ct)
    {
        var query = fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeBase, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, knowledge, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, knowledge, target) => chunk.KnowledgeId == knowledge.Id)
            .InnerJoin((chunk, document, knowledge, target) =>
                chunk.VectorTargetId == target.Id && target.Id == document.PublishedTargetId)
            .Where((chunk, document, knowledge, target) => knowledgeIds.Contains(knowledge.Id)
                && chunk.IsVisible
                && chunk.IndexGeneration == target.IndexGeneration
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && knowledge.Status == AiKnowledgeStatus.Enabled);
        if (documentIds is { Length: > 0 })
        {
            query = query.Where((chunk, document, knowledge, target) =>
                documentIds.Contains(chunk.DocumentId));
        }
        return termFilter is null ? query.CountAsync(ct) : query.Where(termFilter).CountAsync(ct);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "关键词全文检索（{Mode}）失败，本次回退 LIKE 粗筛")]
        public static partial void LogKeywordSearchFallback(ILogger logger, Exception exception, string mode);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "关键词全文检索（{Mode}）零命中，本次回退 LIKE 粗筛")]
        public static partial void LogKeywordSearchNoHitFallback(ILogger logger, string mode);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "关键词 LIKE 回退查询超时（{TimeoutSeconds} 秒），本次按零命中处理")]
        public static partial void LogKeywordLikeFallbackTimeout(ILogger logger, int timeoutSeconds);
    }
}
