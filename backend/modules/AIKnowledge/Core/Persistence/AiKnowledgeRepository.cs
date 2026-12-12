using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed partial class AiKnowledgeRepository(
    IFreeSql fsql,
    TimeProvider timeProvider,
    ICurrentUser currentUser,
    IAiKnowledgeAccessGuard accessGuard,
    IDocumentKnowledgeImportGuard documentImportGuard,
    IOptions<AiRagOptions> ragOptions,
    ILogger<AiKnowledgeRepository> logger) : IAiKnowledgeRepository
{
    public async Task<AiKnowledgeRow?> GetAsync(long id, CancellationToken ct = default)
    {
        var select = await ApplyPermissionsAsync(fsql.Select<AiKnowledgeRow>().Where(a => a.Id == id), ct);
        return await select.FirstAsync(ct);
    }

    public Task<bool> ExistsByNameAsync(string name, long? excludeId, CancellationToken ct = default)
    {
        var target = name.Trim();
        var select = fsql.Select<AiKnowledgeRow>().Where(a => a.Name == target);
        if (excludeId is { } id)
        {
            select = select.Where(a => a.Id != id);
        }
        return select.AnyAsync(ct);
    }

    public async Task AddAsync(AiKnowledgeRow entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(AiKnowledgeRow entity, bool requiresReindex, DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(entity.Id, ct))
        {
            return false;
        }
        var currentVersion = entity.Version ?? 1;
        var affected = await fsql.Update<AiKnowledgeRow>()
            .Set(a => a.Name, entity.Name)
            .Set(a => a.Description, entity.Description)
            .Set(a => a.EmbeddingModelKey, entity.EmbeddingModelKey)
            .Set(a => a.RerankModelKey, entity.RerankModelKey)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.ChunkTargetChars, entity.ChunkTargetChars)
            .Set(a => a.ChunkOverlapChars, entity.ChunkOverlapChars)
            .Set(a => a.MetadataSchemaJson, entity.MetadataSchemaJson)
            .Set(a => a.ChunkingPreset, entity.ChunkingPreset)
            .Set(a => a.ChunkOverlapPercent, entity.ChunkOverlapPercent)
            .Set(a => a.AutoQuestions, entity.AutoQuestions)
            .Set(a => a.ParentChild, entity.ParentChild)
            .Set(a => a.VectorSimilarityWeight, entity.VectorSimilarityWeight)
            .Set(a => a.VectorOnly, entity.VectorOnly)
            .Set(a => a.RankFeatureEnabled, entity.RankFeatureEnabled)
            .Set(a => a.TableRowsPerChunk, entity.TableRowsPerChunk)
            .Set(a => a.QueryExpansionEnabled, entity.QueryExpansionEnabled)
            .Set(a => a.QueryExpansionModelKey, entity.QueryExpansionModelKey)
            .Set(a => a.DefaultOcrMode, entity.DefaultOcrMode)
            .Set(a => a.VisualModelKey, entity.VisualModelKey)
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        if (requiresReindex)
        {
            await fsql.Update<AiKnowledgeDocument>()
                .Set(a => a.Status, AiKnowledgeDocumentStatus.Pending)
                .Set(a => new AiKnowledgeDocument
                {
                    IndexGeneration = a.IndexGeneration + 1,
                    Version = (a.Version ?? 1) + 1,
                    VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                    VectorSyncError = null,
                    IndexStage = AiKnowledgeIndexProgress.StageIdle,
                    IndexProgress = 0,
                    CancelRequested = false
                })
                .Set(a => a.Attempts, 0)
                .Set(a => a.LeaseUntil, null)
                .Set(a => a.LastError, null)
                .Set(a => a.ChunkCount, 0)
                .Set(a => a.IndexedAt, null)
                .Set(a => a.UpdateTime, nowUtc)
                .Where(a => a.KnowledgeId == entity.Id)
                .ExecuteAffrowsAsync(ct);
            await CreateDeleteTombstonesAsync(entity.Id, null, nowUtc,
                TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
            await SupersedeOutboxesAsync(entity.Id, null, ct);
        }
        entity.Version = currentVersion + 1;
        entity.UpdateTime = nowUtc;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    /// <summary>
    /// 仅推进知识库并发版本（不改其它字段）：用于授权等"资源行未变但需串行化"的写路径，
    /// 使并发基于同一期望版本的第二次保存触发 ConcurrencyConflictException，避免静默覆盖。
    /// </summary>
    public async Task<bool> TouchVersionAsync(long id, int expectedVersion, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<AiKnowledgeRow>()
            .Set(a => a.Version, expectedVersion + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == id && a.Version == expectedVersion && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(AiKnowledgeRow entity, CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(entity.Id, ct))
        {
            return false;
        }
        var currentVersion = entity.Version ?? 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<AiKnowledgeRow>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.Version, currentVersion + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Version = (a.Version ?? 1) + 1,
                LeaseUntil = null,
                UpdateTime = now
            })
            .Where(a => a.KnowledgeId == entity.Id)
            .ExecuteAffrowsAsync(ct);
        await CreateDeleteTombstonesAsync(entity.Id, null, now,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await SupersedeOutboxesAsync(entity.Id, null, ct);
        // 连同逻辑删除的历史文档一并物理清理（DisableGlobalFilter），避免删库后残留孤行。
        await fsql.Delete<AiKnowledgeChunk>().Where(a => a.KnowledgeId == entity.Id).ExecuteAffrowsAsync(ct);
        await fsql.Delete<AiKnowledgeDocument>().DisableGlobalFilter()
            .Where(a => a.KnowledgeId == entity.Id).ExecuteAffrowsAsync(ct);
        entity.DelFlag = "1";
        entity.Version = currentVersion + 1;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<AiKnowledgeDocument?> GetDocumentAsync(long id, CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<IReadOnlyList<AiKnowledgeEmbeddingTarget>> ListEmbeddingTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeRow>()
            .Where(a => ids.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .OrderBy(a => a.Id)
            .ToListAsync(a => new AiKnowledgeEmbeddingTarget(a.Id, a.EmbeddingModelKey), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeCitationRow>> ListReadyCitationRowsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default)
    {
        var ids = chunkIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, knowledge, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, knowledge, target) => chunk.KnowledgeId == knowledge.Id)
            .InnerJoin((chunk, document, knowledge, target) =>
                chunk.VectorTargetId == target.Id && target.Id == document.PublishedTargetId)
            .Where((chunk, document, knowledge, target) => ids.Contains(chunk.Id)
                && chunk.IsVisible
                && chunk.IndexGeneration == target.IndexGeneration
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && knowledge.Status == AiKnowledgeStatus.Enabled)
.ToListAsync((chunk, document, knowledge, target) => new AiKnowledgeCitationRow(
chunk.Id, chunk.KnowledgeId, chunk.DocumentId, chunk.ChunkNo, chunk.Content,
document.FileName, document.Code, knowledge.Name, chunk.TokenCount, chunk.StartPosition,
chunk.EndPosition, chunk.Heading, chunk.Page, chunk.ParentKey, chunk.PrefixText,
chunk.Keywords, chunk.Questions,
// 术语加权的两个强信号位：标题与增强关键词都回表到引用行，避免送排时再查一次库。
Title: chunk.Heading, ImportantKeyword: chunk.Keywords,
Top: chunk.Top, Left: chunk.Left), ct);
    }

    public async Task<IReadOnlyDictionary<(long DocumentId, string ParentKey), string>> ListParentContentsAsync(
        IReadOnlyCollection<long> documentIds, IReadOnlyCollection<string> parentKeys,
        CancellationToken ct = default)
    {
        var documents = documentIds.Distinct().ToArray();
        var keys = parentKeys.Where(key => !string.IsNullOrEmpty(key)).Distinct().ToArray();
        if (documents.Length == 0 || keys.Length == 0)
        {
            return new Dictionary<(long DocumentId, string ParentKey), string>();
        }
        var rows = await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, target) =>
                chunk.VectorTargetId == target.Id && target.Id == document.PublishedTargetId)
            .Where((chunk, document, target) => documents.Contains(chunk.DocumentId)
                && keys.Contains(chunk.ParentKey!)
                && !chunk.IsVisible
                && chunk.IndexGeneration == target.IndexGeneration)
            .ToListAsync((chunk, document, target) => new { chunk.DocumentId, chunk.ParentKey, chunk.Content }, ct);
        var map = new Dictionary<(long DocumentId, string ParentKey), string>(rows.Count);
        foreach (var row in rows)
        {
            if (!string.IsNullOrEmpty(row.ParentKey))
            {
                map[(row.DocumentId, row.ParentKey)] = row.Content;
            }
        }
        return map;
    }

    public async Task<IReadOnlyDictionary<long, ReadOnlyMemory<float>>> ListChunkVectorsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default)
    {
        var ids = chunkIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, ReadOnlyMemory<float>>();
        }
        var rows = await fsql.Select<AiKnowledgeChunk>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Vector }, ct);
        var map = new Dictionary<long, ReadOnlyMemory<float>>(rows.Count);
        foreach (var row in rows)
        {
            if (row.Vector is { Length: > 0 })
            {
                map[row.Id] = new ReadOnlyMemory<float>(
                    System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(row.Vector.AsSpan()).ToArray());
            }
        }
        return map;
    }

    public async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> ListKeywordChunksAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<string> keywords, int maxRows,
        string query, IReadOnlyCollection<long>? documentIds = null, CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        var tokens = keywords.Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8).ToArray();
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
        var fullText = await TrySearchFullTextAsync(ids, query, limit, documentFilter, ct);
        return fullText ?? await SearchWithLikeAsync(ids, tokens, limit, documentFilter, ct);
    }

    /// <summary>读取有元数据的文档行；无元数据的文档不返回（过滤时等价于不命中任何元数据条件）。</summary>
    public async Task<IReadOnlyList<AiKnowledgeDocumentMetaRow>> ListDocumentMetadataAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<long>? documentIds = null,
        CancellationToken ct = default)
    {
        var ids = knowledgeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        var documentFilter = documentIds?.Distinct().ToArray();
        if (documentFilter is { Length: 0 })
        {
            return [];
        }
        var query = fsql.Select<AiKnowledgeDocument>()
            .Where(a => ids.Contains(a.KnowledgeId) && a.MetaFieldsJson != null
                && a.Status == AiKnowledgeDocumentStatus.Ready);
        if (documentFilter is { Length: > 0 })
        {
            query = query.Where(a => documentFilter.Contains(a.Id));
        }
        return await query.ToListAsync(
            a => new AiKnowledgeDocumentMetaRow(a.Id, a.KnowledgeId, a.MetaFieldsJson), ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiKnowledgeReusableChunk>> ListReusableChunksAsync(long documentId,
        int generation, CancellationToken ct = default)
    {
        if (documentId <= 0 || generation <= 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == documentId && a.IndexGeneration == generation)
            .OrderBy(a => a.ChunkNo)
            .ToListAsync(a => new AiKnowledgeReusableChunk(a.ChunkNo, a.Content, a.TokenCount,
                a.StartPosition, a.EndPosition, a.Heading, a.Page, a.Top, a.Left, a.ParentKey, a.IsVisible,
                a.PrefixText, a.Keywords, a.Questions, a.SemanticSource, a.SemanticDescription, a.Summary), ct);
    }

    /// <summary>
    /// 按配置与数据库能力尝试全文索引；返回 null 表示应回退 LIKE（未启用、词过短或索引不可用）。
    /// 查询失败只降级召回方式，不阻断检索主链路。
    /// </summary>
    private async Task<IReadOnlyList<AiKnowledgeKeywordChunk>?> TrySearchFullTextAsync(long[] ids,
        string query, int limit, long[]? documentIds, CancellationToken ct)
    {
        var mode = AiRagOptions.NormalizeHybridSearchMode(ragOptions.Value.HybridSearchMode);
        if (mode == AiRagOptions.HybridSearchModeLike)
        {
            return null;
        }
        var dataType = fsql.Ado.DataType;
        if ((mode == AiRagOptions.HybridSearchModeAuto || mode == AiRagOptions.HybridSearchModeSqliteFts)
            && dataType == DataType.Sqlite)
        {
            var terms = AiKnowledgeKeywordSearch.FullTextTerms(query);
            if (terms.Count == 0)
            {
                return null;
            }
            try
            {
                return await SearchSqliteFtsAsync(ids, terms, limit, documentIds, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogKeywordSearchFallback(logger, ex, "SqliteFts");
                return null;
            }
        }
        if ((mode == AiRagOptions.HybridSearchModeAuto || mode == AiRagOptions.HybridSearchModePostgresTrigram)
            && dataType == DataType.PostgreSQL)
        {
            // 与 SQLite 路径统一术语来源：pg_trgm 的 gin_trgm_ops 只对三字及以上片段有效，
            // 把二元组/单字拼进 ILIKE 的 OR 分支既走不了索引又污染候选；过短时直接回退 LIKE。
            var terms = AiKnowledgeKeywordSearch.FullTextTerms(query);
            if (terms.Count == 0)
            {
                return null;
            }
            try
            {
                return await SearchPostgresTrigramAsync(ids, terms, limit, documentIds, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogKeywordSearchFallback(logger, ex, "PostgresTrigram");
                return null;
            }
        }
        return null;
    }

    /// <summary>SQLite FTS5 external-content 表（trigram 分词）；索引与触发器由启动初始化创建。</summary>
    private async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchSqliteFtsAsync(long[] ids,
        IReadOnlyList<string> terms, int limit, long[]? documentIds, CancellationToken ct)
    {
        // 每个词加双引号作为短语，避免 FTS5 语法字符（AND/OR/NOT/-）被解释为运算符。
        var match = string.Join(" OR ", terms.Select(term => $"\"{term.Replace("\"", "\"\"", StringComparison.Ordinal)}\""));
        var documentClause = documentIds is { Length: > 0 }
            ? $" and c.document_id in ({string.Join(",", documentIds)})"
            : "";
        var sql = $"""
            select c.id as "ChunkId", c.knowledge_id as "KnowledgeId",
                   c.document_id as "DocumentId", c.content as "Content",
                   c.keywords as "Keywords", c.questions as "Questions"
            from ai_knowledge_chunk_fts f
            join ai_knowledge_chunk c on c.id = f.rowid
            join ai_knowledge_document d on d.id = c.document_id
            join ai_knowledge k on k.id = c.knowledge_id
            join ai_knowledge_vector_target t on t.id = c.vector_target_id and t.id = d.published_target_id
            where f match @match
              and c.knowledge_id in ({string.Join(",", ids)}){documentClause}
              and c.index_generation = t.index_generation
              and c.is_visible = 1
              and d.status = '{AiKnowledgeDocumentStatus.Ready}'
              and k.status = '{AiKnowledgeStatus.Enabled}'
              and k.del_flag = '0'
            limit {limit}
            """;
        var rows = await fsql.Ado.QueryAsync<KeywordChunkRow>(sql, new { match }, ct);
        return rows.Select(ToKeywordChunk).ToArray();
    }

    /// <summary>
    /// PostgreSQL pg_trgm：GIN 索引加速 ILIKE；索引不可用时查询仍可执行（全表扫描）。
    /// <para>
    /// 入参必须是三字及以上的全文术语（<see cref="AiKnowledgeKeywordSearch.FullTextTerms"/>）：
    /// 二元组/单字抽不出 trigram，拼进 OR 分支只会让整句退化为全表扫描。
    /// </para>
    /// <para>
    /// keywords/questions 不套 coalesce：表达式会直接让 gin_trgm_ops 索引失效（函数包裹列不可走索引），
    /// 而 NULL 参与 ILIKE 本就不命中，语义与套 coalesce 完全一致。
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchPostgresTrigramAsync(long[] ids,
        IReadOnlyList<string> terms, int limit, long[]? documentIds, CancellationToken ct)
    {
        var likes = string.Join(" or ", terms.Take(4)
            .Select(term =>
            {
                var pattern = SqlStringLiteral("%" + EscapeLike(term) + "%");
                return $"(c.content ilike {pattern} or c.keywords ilike {pattern}"
                       + $" or c.questions ilike {pattern})";
            }));
        var documentClause = documentIds is { Length: > 0 }
            ? $" and c.document_id in ({string.Join(",", documentIds)})"
            : "";
        var sql = $"""
            select c.id as "ChunkId", c.knowledge_id as "KnowledgeId",
                   c.document_id as "DocumentId", c.content as "Content",
                   c.keywords as "Keywords", c.questions as "Questions"
            from ai_knowledge_chunk c
            join ai_knowledge_document d on d.id = c.document_id
            join ai_knowledge k on k.id = c.knowledge_id
            join ai_knowledge_vector_target t on t.id = c.vector_target_id and t.id = d.published_target_id
            where ({likes})
              and c.knowledge_id in ({string.Join(",", ids)}){documentClause}
              and c.index_generation = t.index_generation
              and c.is_visible
              and d.status = '{AiKnowledgeDocumentStatus.Ready}'
              and k.status = '{AiKnowledgeStatus.Enabled}'
              and k.del_flag = '0'
            limit {limit}
            """;
        var rows = await fsql.Ado.QueryAsync<KeywordChunkRow>(sql, cancellationToken: ct);
        return rows.Select(ToKeywordChunk).ToArray();
    }

    private async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchWithLikeAsync(long[] ids,
        string[] tokens, int limit, long[]? documentIds, CancellationToken ct)
    {
        var predicate = BuildKeywordPredicate(tokens);
        var query = fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, knowledge, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, knowledge, target) => chunk.KnowledgeId == knowledge.Id)
            .InnerJoin((chunk, document, knowledge, target) =>
                chunk.VectorTargetId == target.Id && target.Id == document.PublishedTargetId)
            .Where(predicate)
            .Where((chunk, document, knowledge, target) => ids.Contains(knowledge.Id)
                && chunk.IsVisible
                && chunk.IndexGeneration == target.IndexGeneration
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && knowledge.Status == AiKnowledgeStatus.Enabled);
        if (documentIds is { Length: > 0 })
        {
            query = query.Where((chunk, document, knowledge, target) => documentIds.Contains(chunk.DocumentId));
        }
        return await query
            .Limit(limit)
            .ToListAsync((chunk, document, knowledge, target) => new AiKnowledgeKeywordChunk(
                chunk.Id, chunk.KnowledgeId, chunk.DocumentId, chunk.Content, chunk.Keywords, chunk.Questions),
                ct);
    }

    private static string SqlStringLiteral(string value)
        => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string EscapeLike(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static AiKnowledgeKeywordChunk ToKeywordChunk(KeywordChunkRow row)
        => new(row.ChunkId, row.KnowledgeId, row.DocumentId, row.Content, row.Keywords, row.Questions);

    private sealed class KeywordChunkRow
    {
        public long ChunkId { get; set; }
        public long KnowledgeId { get; set; }
        public long DocumentId { get; set; }
        public string Content { get; set; } = string.Empty;
        public string? Keywords { get; set; }
        public string? Questions { get; set; }
    }

    private static System.Linq.Expressions.Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument,
        AiKnowledgeRow, AiKnowledgeVectorTarget, bool>> BuildKeywordPredicate(IReadOnlyList<string> tokens)
    {
        System.Linq.Expressions.Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow,
            AiKnowledgeVectorTarget, bool>>? predicate = null;
        foreach (var token in tokens)
        {
            var keyword = token;
            System.Linq.Expressions.Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow,
                AiKnowledgeVectorTarget, bool>> next =
                (chunk, document, knowledge, target) => chunk.Content.Contains(keyword)
                    || (chunk.Keywords != null && chunk.Keywords.Contains(keyword))
                    || (chunk.Questions != null && chunk.Questions.Contains(keyword));
            predicate = predicate is null ? next : Or(predicate, next);
        }
        return predicate!;
    }

    private static System.Linq.Expressions.Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument,
        AiKnowledgeRow, AiKnowledgeVectorTarget, bool>> Or(
        System.Linq.Expressions.Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow,
            AiKnowledgeVectorTarget, bool>> left,
        System.Linq.Expressions.Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow,
            AiKnowledgeVectorTarget, bool>> right)
    {
        var visitor = new ParameterReplacer(right.Parameters, left.Parameters);
        return System.Linq.Expressions.Expression.Lambda<Func<AiKnowledgeChunk, AiKnowledgeDocument,
            AiKnowledgeRow, AiKnowledgeVectorTarget, bool>>(
            System.Linq.Expressions.Expression.OrElse(left.Body, visitor.Visit(right.Body)!), left.Parameters);
    }

    private sealed class ParameterReplacer(
        IReadOnlyList<System.Linq.Expressions.ParameterExpression> source,
        IReadOnlyList<System.Linq.Expressions.ParameterExpression> target)
        : System.Linq.Expressions.ExpressionVisitor
    {
        protected override System.Linq.Expressions.Expression VisitParameter(
            System.Linq.Expressions.ParameterExpression node)
        {
            for (var index = 0; index < source.Count; index++)
            {
                if (ReferenceEquals(source[index], node))
                {
                    return target[index];
                }
            }
            return base.VisitParameter(node);
        }
    }

    public async Task AddDocumentAsync(AiKnowledgeDocument entity, CancellationToken ct = default)
        => await fsql.Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task<int> ImportDocumentAsync(DocumentImportToKnowledgeRequestedEvent request,
        Func<CancellationToken, Task<string>> allocateCode, DateTime nowUtc, CancellationToken ct = default)
    {
        var knowledgeIds = request.KnowledgeIds.Distinct().ToArray();
        if (knowledgeIds.Length == 0)
        {
            return 0;
        }
        if (!await documentImportGuard.LockAvailableAsync(request.DocumentId, ct))
        {
            return 0;
        }
        var enabledIds = await fsql.Select<AiKnowledgeRow>()
            .Where(a => knowledgeIds.Contains(a.Id) && a.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync(a => a.Id, ct);
        var imported = 0;
        foreach (var knowledgeId in enabledIds)
        {
            // 忽略逻辑删除过滤器：软删的历史导入行仍占用 (source_document_id, knowledge_id) 唯一索引，
            // 若无视它们会引发唯一索引冲突；检测到软删行即视为已导入，跳过即可。
            var exists = await fsql.Select<AiKnowledgeDocument>()
                .DisableGlobalFilter()
                .Where(a => a.SourceDocumentId == request.DocumentId && a.KnowledgeId == knowledgeId)
                .AnyAsync(ct);
            if (exists)
            {
                continue;
            }
            var code = await allocateCode(ct);
            var document = AiKnowledgeDocument.Create(knowledgeId, request.OssId, request.FileName,
                request.ContentType, request.FileSize, request.OperatorId, code, request.DocumentId);
            document.CreateBy = request.OperatorId;
            document.CreateTime = nowUtc;
            await fsql.Insert(document).ExecuteAffrowsAsync(ct);
            imported++;
        }
        return imported;
    }

    public async Task<bool> DeleteDocumentAsync(long knowledgeId, long documentId, CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(knowledgeId, ct))
        {
            return false;
        }
        var now = timeProvider.GetUtcNow().UtcDateTime;
        // 逻辑删除文档（保留行用于审计/后续恢复入口）：置 del_flag='1' 并经全局过滤器在所有查询中隐藏。
        var softDeleted = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Version = (a.Version ?? 1) + 1,
                LeaseUntil = null,
                UpdateTime = now
            })
            .Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (softDeleted == 0)
        {
            return false;
        }
        await CreateDeleteTombstonesAsync(knowledgeId, documentId, now,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await SupersedeOutboxesAsync(knowledgeId, documentId, ct);
        // 分段物理删除：删除后检索（含手写全文/trigram SQL）不再命中，避免软删文档的旧分段泄漏。
        await fsql.Delete<AiKnowledgeChunk>().Where(a => a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<long>> ListDirectDocumentOssIdsAsync(long knowledgeId,
        CancellationToken ct = default)
        // 含逻辑删除的直传文档：删除知识库时一并清理其 OSS，避免软删文档的对象存储成为孤儿。
        => await fsql.Select<AiKnowledgeDocument>()
            .DisableGlobalFilter()
            .Where(a => a.KnowledgeId == knowledgeId && a.SourceDocumentId == null)
            .ToListAsync(a => a.OssId, ct);

    public async Task<bool> ReprocessAsync(long knowledgeId, long documentId, string ocrMode, DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (!await IsVisibleAsync(knowledgeId, ct))
        {
            return false;
        }
        var document = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId).FirstAsync(ct);
        if (document is null)
        {
            return false;
        }
        document.Reprocess(nowUtc, ocrMode);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, document.Status)
            .Set(a => a.IndexGeneration, document.IndexGeneration)
            .Set(a => a.Attempts, 0)
            .Set(a => a.LeaseUntil, null)
            .Set(a => a.LastError, null)
            .Set(a => a.ChunkCount, 0)
            .Set(a => a.IndexedAt, null)
            .Set(a => new AiKnowledgeDocument
            {
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                VectorSyncError = null,
                OcrMode = document.OcrMode,
                OcrApplied = false,
                OcrPages = null,
                UnreadablePages = null,
                OcrFailureKind = null,
                IndexStage = AiKnowledgeIndexProgress.StageIdle,
                IndexProgress = 0,
                CancelRequested = false
            })
            .Set(a => a.Version, (document.Version ?? 1) + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == document.Id && a.Version == document.Version)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException();
        }
        document.Version = (document.Version ?? 1) + 1;
        document.UpdateTime = nowUtc;
        await CreateUnpublishedDeleteTombstonesAsync(document.Id, document.PublishedTargetId, nowUtc,
            TimeSpan.FromMinutes(Math.Clamp(ragOptions.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)), ct);
        await SupersedeOutboxesAsync(knowledgeId, documentId, ct);
        return true;
    }

    public async Task<IReadOnlyList<long>> GetPendingDocumentIdsAsync(int batchSize, DateTime nowUtc,
        CancellationToken ct = default)
        // 只扫描「启用且未软删」知识库：停用库不会被索引器 Claim（IndexAsync 直接返回），
        // 若仍进入批次会按 UpdateTime 排序长期占满前 N 条，把启用库的新文档饿死。
        => await fsql.Select<AiKnowledgeDocument, AiKnowledgeRow>()
            .InnerJoin((document, knowledge) => document.KnowledgeId == knowledge.Id)
            .Where((document, knowledge) => knowledge.Status == AiKnowledgeStatus.Enabled
                                            && knowledge.DelFlag == "0"
                                            && (document.Status == AiKnowledgeDocumentStatus.Pending
                                                || (document.Status == AiKnowledgeDocumentStatus.Processing
                                                    && document.LeaseUntil <= nowUtc)))
            .OrderBy((document, knowledge) => document.UpdateTime)
            .OrderBy((document, knowledge) => document.Id)
            .Limit(batchSize)
            .ToListAsync((document, knowledge) => document.Id, ct);

    public async Task<AiKnowledgeIndexLease?> ClaimAsync(long documentId, DateTime nowUtc, int leaseMinutes,
        int maxAttempts, CancellationToken ct = default)
    {
        var leaseUntil = nowUtc.AddMinutes(leaseMinutes);
        // 秒级精度足以表达租约，并避免 SQLite 文本时间比较受亚秒精度影响。
        leaseUntil = new DateTime(leaseUntil.Ticks - leaseUntil.Ticks % TimeSpan.TicksPerSecond, leaseUntil.Kind);
        var affected = await fsql.Update<AiKnowledgeDocument>()
            .Set(a => a.Status, AiKnowledgeDocumentStatus.Processing)
            .Set(a => new AiKnowledgeDocument
            {
                Attempts = a.Attempts + 1,
                VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending,
                VectorSyncError = null,
                IndexStage = AiKnowledgeIndexProgress.StageIdle,
                IndexProgress = 0
            })
            .Set(a => a.LeaseUntil, leaseUntil)
            .Set(a => a.LastError, null)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.Id == documentId && a.Attempts < maxAttempts
                        && (a.Status == AiKnowledgeDocumentStatus.Pending
                            || (a.Status == AiKnowledgeDocumentStatus.Processing && a.LeaseUntil <= nowUtc)))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            var exhausted = await fsql.Update<AiKnowledgeDocument>()
                .Set(a => a.Status, AiKnowledgeDocumentStatus.Failed)
                .Set(a => new AiKnowledgeDocument
                {
                    LastError = "索引已达到最大重试次数",
                    VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed,
                    VectorSyncError = "索引已达到最大重试次数",
                    IndexStage = AiKnowledgeIndexProgress.StageFailed,
                    CancelRequested = false
                })
                .Set(a => a.LeaseUntil, null)
                .Set(a => new AiKnowledgeDocument { Version = a.Version + 1 })
                .Set(a => a.UpdateTime, nowUtc)
                .Where(a => a.Id == documentId && a.Attempts >= maxAttempts
                            && a.Status == AiKnowledgeDocumentStatus.Processing && a.LeaseUntil <= nowUtc)
                .ExecuteAffrowsAsync(ct);
            if (exhausted > 0)
            {
                Log.LogIndexAttemptsExhausted(logger, documentId, maxAttempts);
            }

            return null;
        }
        var document = await fsql.Select<AiKnowledgeDocument>().Where(a => a.Id == documentId).FirstAsync(ct);
        // SQLite 等数据库可能截断时间精度，fencing token 必须使用实际读回的值。
        leaseUntil = document?.LeaseUntil ?? leaseUntil;
        return document is null ? null : new AiKnowledgeIndexLease(document.Id, document.KnowledgeId, document.OssId,
            document.FileName, document.ContentType, document.FileSize, document.IndexGeneration, document.Attempts,
            leaseUntil);
    }
    private async Task<bool> IsVisibleAsync(long id, CancellationToken ct)
    {
        var select = await ApplyPermissionsAsync(fsql.Select<AiKnowledgeRow>().Where(a => a.Id == id), ct);
        return await select.AnyAsync(ct);
    }

    private async Task<ISelect<AiKnowledgeRow>> ApplyPermissionsAsync(ISelect<AiKnowledgeRow> select,
        CancellationToken ct)
        // 系统任务（索引 Job、事件消费）没有登录上下文，保持系统级读写；用户请求统一走资源授权守卫。
        => currentUser.LoginUser is null
            ? select
            : await accessGuard.ApplyAnyAccessAsync(select, ct);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "关键词全文检索（{Mode}）失败，本次回退 LIKE 粗筛")]
        public static partial void LogKeywordSearchFallback(ILogger logger, Exception exception, string mode);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档索引重试次数耗尽，已置为失败：documentId={DocumentId} attempts={Attempts}")]
        public static partial void LogIndexAttemptsExhausted(ILogger logger, long documentId, int attempts);
    }
}
