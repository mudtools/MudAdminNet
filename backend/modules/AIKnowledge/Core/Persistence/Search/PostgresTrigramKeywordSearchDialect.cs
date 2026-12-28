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
/// <para>
/// 检索词按 <see cref="TermBatchSize"/> 分批 OR：单条 SQL 塞入过多 OR 分支会让计划器放弃索引、
/// 退化为全表扫描；分批后合并去重（按 ChunkId），保证长查询的尾部检索词也参与召回。
/// </para>
/// </summary>
public sealed class PostgresTrigramKeywordSearchDialect : IAiKnowledgeKeywordSearchDialect
{
    /// <summary>单批 OR 分支的检索词数：超过该规模 pg_trgm 的 GIN 索引收益迅速衰减。</summary>
    internal const int TermBatchSize = 4;

    public string Mode => AiRagOptions.HybridSearchModePostgresTrigram;

    public bool Supports(DataType dataType) => dataType == DataType.PostgreSQL;

    public async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchAsync(IFreeSql fsql,
        IReadOnlyList<long> knowledgeIds, IReadOnlyList<string> terms, int limit, IReadOnlyList<long>? documentIds,
        CancellationToken ct)
    {
        var batches = Batch(terms, TermBatchSize);
        if (batches.Count == 0)
        {
            return [];
        }
        var documentClause = documentIds is { Count: > 0 }
            ? $" and c.document_id in ({string.Join(",", documentIds)})"
            : "";
        var knowledgeClause = string.Join(",", knowledgeIds);

        // 各批结果合并去重：同一块可能被多个检索词命中，保留首次出现顺序（后续内存打分仍会归一化）。
        var merged = new List<AiKnowledgeKeywordChunk>();
        var seen = new HashSet<long>();
        foreach (var batch in batches)
        {
            // 前几批已凑满 limit 时不再查询：尾部检索词只是补充，不应让召回面超过候选预算。
            if (seen.Count >= limit)
            {
                break;
            }

            var likes = string.Join(" or ", batch.Select(term =>
            {
                var pattern = SqlStringLiteral("%" + EscapeLike(term) + "%");
                return $"(c.content ilike {pattern} or c.keywords ilike {pattern}"
                       + $" or c.questions ilike {pattern})";
            }));
            var sql = $"""
                select c.id as "ChunkId", c.knowledge_id as "KnowledgeId",
                       c.document_id as "DocumentId", c.content as "Content",
                       c.keywords as "Keywords", c.questions as "Questions"
                from ai_knowledge_chunk c
                join ai_knowledge_document d on d.id = c.document_id
                join ai_knowledge k on k.id = c.knowledge_id
                join ai_knowledge_vector_target t on t.id = c.vector_target_id and t.id = d.published_target_id
                where ({likes})
                  and c.knowledge_id in ({knowledgeClause}){documentClause}
                  and c.index_generation = t.index_generation
                  and c.is_visible
                  and d.status = '{AiKnowledgeDocumentStatus.Ready}'
                  and k.status = '{AiKnowledgeStatus.Enabled}'
                  and k.del_flag = '0'
                limit {limit}
                """;
            var rows = await fsql.Ado.QueryAsync<AiKnowledgeKeywordRow>(sql, cancellationToken: ct);
            foreach (var row in rows)
            {
                var chunk = AiKnowledgeKeywordRowMapper.ToChunk(row);
                if (seen.Add(chunk.ChunkId))
                {
                    merged.Add(chunk);
                }
            }
        }
        // 跨批合并会超过单批 limit（每批各取 limit），最终仍须按调用方上限收敛。
        return TakeLimit(merged, limit);
    }

    /// <summary>按调用方候选预算收敛合并结果；纯函数便于单测召回面上限。</summary>
    internal static IReadOnlyList<AiKnowledgeKeywordChunk> TakeLimit(
        IReadOnlyList<AiKnowledgeKeywordChunk> merged, int limit)
        => merged.Count > limit ? merged.Take(limit).ToArray() : merged.ToArray();

    private static List<IReadOnlyList<string>> Batch(IReadOnlyList<string> terms, int size)
    {
        var batches = new List<IReadOnlyList<string>>();
        for (var index = 0; index < terms.Count; index += size)
        {
            batches.Add(terms.Skip(index).Take(size).ToArray());
        }
        return batches;
    }

    private static string SqlStringLiteral(string value)
        => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string EscapeLike(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
