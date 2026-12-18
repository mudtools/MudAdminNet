using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Search;

/// <summary>
/// PostgreSQL pg_trgm：GIN 索引加速 ILIKE；索引不可用时查询仍可执行（全表扫描）。
/// <para>
/// 入参必须是三字及以上的全文术语：二元组/单字抽不出 trigram，拼进 OR 分支只会让整句退化为全表扫描。
/// </para>
/// <para>
/// keywords/questions 不套 coalesce：表达式会直接让 gin_trgm_ops 索引失效（函数包裹列不可走索引），
/// 而 NULL 参与 ILIKE 本就不命中，语义与套 coalesce 完全一致。
/// </para>
/// </summary>
public sealed class PostgresTrigramKeywordSearchDialect : IAiKnowledgeKeywordSearchDialect
{
    public string Mode => AiRagOptions.HybridSearchModePostgresTrigram;

    public bool Supports(DataType dataType) => dataType == DataType.PostgreSQL;

    public async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchAsync(IFreeSql fsql,
        IReadOnlyList<long> knowledgeIds, IReadOnlyList<string> terms, int limit, IReadOnlyList<long>? documentIds,
        CancellationToken ct)
    {
        var likes = string.Join(" or ", terms.Take(4)
            .Select(term =>
            {
                var pattern = SqlStringLiteral("%" + EscapeLike(term) + "%");
                return $"(c.content ilike {pattern} or c.keywords ilike {pattern}"
                       + $" or c.questions ilike {pattern})";
            }));
        var documentClause = documentIds is { Count: > 0 }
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
              and c.knowledge_id in ({string.Join(",", knowledgeIds)}){documentClause}
              and c.index_generation = t.index_generation
              and c.is_visible
              and d.status = '{AiKnowledgeDocumentStatus.Ready}'
              and k.status = '{AiKnowledgeStatus.Enabled}'
              and k.del_flag = '0'
            limit {limit}
            """;
        var rows = await fsql.Ado.QueryAsync<AiKnowledgeKeywordRow>(sql, cancellationToken: ct);
        return rows.Select(AiKnowledgeKeywordRowMapper.ToChunk).ToArray();
    }

    private static string SqlStringLiteral(string value)
        => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string EscapeLike(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
