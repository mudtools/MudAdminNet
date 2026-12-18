using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Search;

/// <summary>全文检索原行：列名与手写 SQL 的别名一致，交由 RowMapper 投影为对外 DTO。</summary>
internal sealed class AiKnowledgeKeywordRow
{
    public long ChunkId { get; set; }
    public long KnowledgeId { get; set; }
    public long DocumentId { get; set; }
    public string Content { get; set; } = string.Empty;
    public string? Keywords { get; set; }
    public string? Questions { get; set; }
}

internal static class AiKnowledgeKeywordRowMapper
{
    public static AiKnowledgeKeywordChunk ToChunk(AiKnowledgeKeywordRow row)
        => new(row.ChunkId, row.KnowledgeId, row.DocumentId, row.Content, row.Keywords, row.Questions);
}
