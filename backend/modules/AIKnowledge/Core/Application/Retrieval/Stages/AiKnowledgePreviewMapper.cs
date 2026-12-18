using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public sealed class AiKnowledgePreviewMapper(IAiKnowledgeRetrievalReadStore readStore)
{
    public async Task<IReadOnlyList<AiKnowledgePreviewItem>> MapAsync(AiKnowledgeRetrievalResult result,
        string query, IReadOnlyDictionary<long, AiKnowledgeSimilarityBreakdown>? breakdowns,
        CancellationToken ct)
    {
        var citationChunkIds = result.Citations.Select(citation => citation.ChunkId).Distinct().ToArray();
        IReadOnlyList<AiKnowledgeCitationRow> rows = citationChunkIds.Length == 0
            ? []
            : await readStore.ListReadyCitationRowsAsync(citationChunkIds, ct);
        var rowMap = rows.ToDictionary(row => row.ChunkId);
        var queryTokens = AiKnowledgeKeywordSearch.Tokenize(query);
        return result.Citations
            .Select(citation =>
            {
                rowMap.TryGetValue(citation.ChunkId, out var row);
                return new AiKnowledgePreviewItem(citation.KnowledgeId, citation.KnowledgeName,
                    citation.DocumentId, citation.DocumentCode ?? "", citation.FileName, citation.ChunkId,
                    citation.ChunkNo, citation.Snippet, citation.Score,
                    row?.StartPosition ?? 0, row?.EndPosition ?? 0, row?.Heading, row?.Page,
                    row?.Top, row?.Left,
                    AiSnippetHighlighter.Compute(citation.Snippet, queryTokens),
                    breakdowns?.GetValueOrDefault(citation.ChunkId));
            })
            .ToArray();
    }
}
