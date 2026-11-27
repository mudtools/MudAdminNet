using System.Globalization;
using System.Text;

using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application;

public sealed class AiKnowledgeRetriever(
    IAiKnowledgeRepository repository,
    IAiKnowledgeCatalog knowledgeCatalog,
    IAiModelCatalog modelCatalog,
    IEmbeddingClient embeddingClient,
    IVectorStore vectorStore,
    IOptions<AiRagOptions> ragOptions,
    IOptions<AiVectorStoreOptions> vectorOptions) : IKnowledgeRetriever
{
    public async Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        CancellationToken ct = default)
    {
        var knowledgeIds = request.KnowledgeIds.Distinct().ToArray();
        if (knowledgeIds.Length == 0 || string.IsNullOrWhiteSpace(request.Question))
        {
            return Empty();
        }
        if (!double.IsFinite(request.Config.Threshold) || request.Config.Threshold is < 0 or > 1)
        {
            throw new ServiceException("知识检索阈值配置无效");
        }
        var unavailable = await knowledgeCatalog.FindUnavailableAsync(knowledgeIds, ct);
        if (unavailable.Count > 0)
        {
            throw new ServiceException($"智能体绑定的知识库不可用：{string.Join("、", unavailable)}");
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(ragOptions.Value.RetrievalTimeoutSeconds, 1, 120)));
        var knowledgeRows = await repository.ListEmbeddingTargetsAsync(knowledgeIds, timeout.Token);
        var models = await modelCatalog.ListAsync(knowledgeRows.Select(a => a.EmbeddingModelKey).Distinct().ToArray(),
            timeout.Token);
        var modelMap = models.ToDictionary(a => a.ModelKey);
        var matches = new List<AiVectorMatch>();
        foreach (var knowledge in knowledgeRows)
        {
            timeout.Token.ThrowIfCancellationRequested();
            var model = modelMap[knowledge.EmbeddingModelKey];
            if (!model.Enabled || model.Dimension is not > 0)
            {
                throw new ServiceException("知识库 Embedding 模型不可用");
            }
            var embedded = await embeddingClient.EmbedAsync(knowledge.EmbeddingModelKey, [request.Question],
                timeout.Token);
            if (embedded.Vectors.Count != 1 || embedded.Vectors[0].Length != model.Dimension)
            {
                throw new ServiceException("Embedding 返回维度与知识库配置不一致");
            }
            var collection = $"{vectorOptions.Value.CollectionPrefix.TrimEnd('_')}_knowledge_{knowledge.KnowledgeId}";
            await vectorStore.EnsureCollectionAsync(new AiVectorCollectionSpec(collection, model.Dimension ?? 0),
                timeout.Token);
            var found = await vectorStore.SearchAsync(collection, embedded.Vectors[0],
                Math.Clamp(request.Config.TopK, 1, 100), new AiVectorFilter([knowledge.KnowledgeId]), timeout.Token);
            matches.AddRange(found.Where(a => a.Score >= request.Config.Threshold));
        }
        if (matches.Count == 0)
        {
            return Empty();
        }
        var best = matches.GroupBy(a => a.ChunkId).Select(group => group.OrderByDescending(a => a.Score).First())
            .OrderByDescending(a => a.Score).ThenBy(a => a.ChunkId).ToArray();
        var chunkIds = best.Select(a => a.ChunkId).ToArray();
        var rows = await repository.ListReadyCitationRowsAsync(chunkIds, timeout.Token);
        var rowMap = rows.ToDictionary(a => a.ChunkId);
        var budget = Math.Clamp(request.MaxContextChars, 500, 200_000);
        var context = new StringBuilder("<knowledge_context>");
        var citations = new List<AiChatCitation>();
        var citationNo = 0;
        foreach (var match in best)
        {
            if (!rowMap.TryGetValue(match.ChunkId, out var row))
            {
                continue;
            }
            var prefix = $"[引用{++citationNo}] 知识库：{row.KnowledgeName}；文件：{row.FileName}\n";
            var remaining = budget - context.Length;
            var contentLength = Math.Min(row.Content.Length, remaining - prefix.Length - 30);
            if (contentLength <= 0)
            {
                citationNo--;
                break;
            }
            var content = row.Content[..contentLength];
            context.Append(prefix).Append(content).Append('\n');
            citations.Add(new AiChatCitation(row.KnowledgeId, row.KnowledgeName, row.DocumentId,
                row.FileName, row.ChunkId, row.ChunkNo, content, match.Score));
        }
        if (citations.Count > 0)
        {
            context.Append("</knowledge_context>");
        }
        return citations.Count == 0
            ? Empty()
            : new AiKnowledgeRetrievalResult([new AiChatHistoryMessage("system", context.ToString())], citations);
    }

    private static AiKnowledgeRetrievalResult Empty() => new([], []);
}
