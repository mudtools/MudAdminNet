using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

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
                    breakdowns?.GetValueOrDefault(citation.ChunkId),
                    MapMedia(row?.MediaRefsJson));
            })
            .ToArray();
    }

    /// <summary>
    /// 块级多模态引用投影：列值由索引侧以 <see cref="JsonDefaults.Storage"/> 口径写入，预览只读反序列化；
    /// 非法或截断的列值按无媒体降级，不阻断预览主链路（媒体仅用于前端展示，不参与召回打分）。
    /// </summary>
    private static AiKnowledgePreviewMedia[]? MapMedia(string? mediaRefsJson)
    {
        if (string.IsNullOrWhiteSpace(mediaRefsJson))
        {
            return null;
        }
        try
        {
            var refs = JsonSerializer.Deserialize<List<DocumentMediaRef>>(mediaRefsJson, JsonDefaults.Storage);
            return refs is { Count: > 0 }
                ? refs.Select(reference => new AiKnowledgePreviewMedia(reference.SourceOssId,
                        reference.Page, reference.StartPosition, reference.EndPosition, reference.ThumbnailOssId))
                    .ToArray()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
