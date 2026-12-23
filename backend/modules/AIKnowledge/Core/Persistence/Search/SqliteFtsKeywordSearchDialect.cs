using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Search;

/// <summary>SQLite FTS5 external-content 表（trigram 分词）；索引与触发器由启动初始化创建。</summary>
public sealed class SqliteFtsKeywordSearchDialect : IAiKnowledgeKeywordSearchDialect
{
    public string Mode => AiRagOptions.HybridSearchModeSqliteFts;

    public bool Supports(DataType dataType) => dataType == DataType.Sqlite;

    public async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchAsync(IFreeSql fsql,
        IReadOnlyList<long> knowledgeIds, IReadOnlyList<string> terms, int limit, IReadOnlyList<long>? documentIds,
        CancellationToken ct)
    {
        // 每个词加双引号作为短语，避免 FTS5 语法字符（AND/OR/NOT/-）被解释为运算符。
        var match = string.Join(" OR ", terms.Select(term => $"\"{term.Replace("\"", "\"\"", StringComparison.Ordinal)}\""));
        var documentClause = documentIds is { Count: > 0 }
            ? $" and c.document_id in ({string.Join(",", documentIds)})"
            : "";
        var sql = $"""
            select c.id as "ChunkId", c.knowledge_id as "KnowledgeId",
                   c.document_id as "DocumentId", c.content as "Content",
                   c.keywords as "Keywords", c.questions as "Questions"
            from ai_knowledge_chunk_fts
            join ai_knowledge_chunk c on c.id = ai_knowledge_chunk_fts.rowid
            join ai_knowledge_document d on d.id = c.document_id
            join ai_knowledge k on k.id = c.knowledge_id
            join ai_knowledge_vector_target t on t.id = c.vector_target_id and t.id = d.published_target_id
            where ai_knowledge_chunk_fts match @match
              and c.knowledge_id in ({string.Join(",", knowledgeIds)}){documentClause}
              and c.index_generation = t.index_generation
              and c.is_visible = 1
              and d.status = '{AiKnowledgeDocumentStatus.Ready}'
              and k.status = '{AiKnowledgeStatus.Enabled}'
              and k.del_flag = '0'
            limit {limit}
            """;
        var rows = await fsql.Ado.QueryAsync<AiKnowledgeKeywordRow>(sql, new { match }, ct);
        return rows.Select(AiKnowledgeKeywordRowMapper.ToChunk).ToArray();
    }
}
