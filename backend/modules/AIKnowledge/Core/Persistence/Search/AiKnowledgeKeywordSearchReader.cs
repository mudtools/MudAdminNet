using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Search;

/// <summary>
/// 关键词召回编排：按配置模式与数据库类型选择方言；全文索引未启用、术语过短或执行失败时统一回退 LIKE。
/// </summary>
public sealed partial class AiKnowledgeKeywordSearchReader(
    IFreeSql fsql,
    IEnumerable<IAiKnowledgeKeywordSearchDialect> dialects,
    IOptions<AiRagOptions> ragOptions,
    ILogger<AiKnowledgeKeywordSearchReader> logger) : IAiKnowledgeKeywordSearch
{
    private readonly IAiKnowledgeKeywordSearchDialect[] _dialects = dialects.ToArray();

    public async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> ListKeywordChunksAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<string> keywords, int maxRows,
        string query, IReadOnlyCollection<long>? documentIds = null, CancellationToken ct = default)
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
            return await SearchWithLikeAsync(ids, tokens, limit, documentFilter, ct);
        }

        // 与 SQLite 路径统一术语来源：pg_trgm 的 gin_trgm_ops 只对三字及以上片段有效，
        // 过短时直接回退 LIKE，既走不了索引又污染候选。
        var terms = AiKnowledgeKeywordSearch.FullTextTerms(query);
        if (terms.Count == 0)
        {
            return await SearchWithLikeAsync(ids, tokens, limit, documentFilter, ct);
        }

        var dialect = _dialects.FirstOrDefault(item =>
            item.Mode != AiRagOptions.HybridSearchModeLike
            && item.Supports(fsql.Ado.DataType)
            && (mode == AiRagOptions.HybridSearchModeAuto || item.Mode == mode));
        if (dialect is null)
        {
            return await SearchWithLikeAsync(ids, tokens, limit, documentFilter, ct);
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
            return await SearchWithLikeAsync(ids, tokens, limit, documentFilter, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogKeywordSearchFallback(logger, ex, dialect.Mode);
            return await SearchWithLikeAsync(ids, tokens, limit, documentFilter, ct);
        }
    }

    private Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchWithLikeAsync(long[] ids, string[] tokens,
        int limit, long[]? documentIds, CancellationToken ct)
        => _dialects.First(item => item.Mode == AiRagOptions.HybridSearchModeLike)
            .SearchAsync(fsql, ids, tokens, limit, documentIds, ct);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "关键词全文检索（{Mode}）失败，本次回退 LIKE 粗筛")]
        public static partial void LogKeywordSearchFallback(ILogger logger, Exception exception, string mode);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "关键词全文检索（{Mode}）零命中，本次回退 LIKE 粗筛")]
        public static partial void LogKeywordSearchNoHitFallback(ILogger logger, string mode);
    }
}
