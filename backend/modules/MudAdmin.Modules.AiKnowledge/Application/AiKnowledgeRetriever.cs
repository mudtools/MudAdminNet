using System.Text;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application;

/// <summary>
/// 知识检索实现。
/// <para>
/// <b>数据范围口径（docs/ai-dialog-multiclient-enhancement-plan.md D3）</b>：知识库是治理侧统一维护的
/// "公开资产"——是否可被提问由 <c>sys_ai_agent_version</c> 的知识库绑定 + 知识库启用状态决定，
/// 检索本身不按调用者部门/角色再裁剪。若将来需要"部门私有知识库"，应在资产侧增加归属维度并在
/// 绑定校验处拦截，而不是在本方法内做行级过滤（此处没有、也不应引入 ICurrentUser）。
/// </para>
/// </summary>
public sealed class AiKnowledgeRetriever(
    IAiKnowledgeRepository repository,
    IAiKnowledgeCatalog knowledgeCatalog,
    IAiModelCatalog modelCatalog,
    IEmbeddingClient embeddingClient,
    IAiVectorStoreResolver vectorStoreResolver,
    IOptions<AiRagOptions> ragOptions) : IKnowledgeRetriever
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
        var targets = await repository.ListRetrievalTargetsAsync(knowledgeIds, timeout.Token);
        if (targets.Count == 0)
        {
            return Empty();
        }
        var models = await modelCatalog.ListAsync(targets.Select(a => a.Target.EmbeddingModelKey).Distinct().ToArray(),
            timeout.Token);
        var modelMap = models.ToDictionary(a => a.ModelKey);
        var rankings = new List<IReadOnlyList<AiVectorMatch>>();
        foreach (var modelGroup in targets.GroupBy(a => a.Target.EmbeddingModelKey))
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (!modelMap.TryGetValue(modelGroup.Key, out var model) || !model.Enabled || model.Dimension is not > 0)
            {
                throw new ServiceException("知识库 Embedding 模型不可用");
            }
            var embedded = await embeddingClient.EmbedAsync(modelGroup.Key, [request.Question], timeout.Token);
            if (embedded.Vectors.Count != 1 || embedded.Vectors[0].Length != model.Dimension)
            {
                throw new ServiceException("Embedding 返回维度与知识库配置不一致");
            }
            foreach (var storeGroup in modelGroup.GroupBy(a => (a.Target.Provider, a.Target.Collection,
                         a.Target.Dimension)))
            {
                var first = storeGroup.First();
                if (first.Target.Dimension != model.Dimension)
                {
                    throw new ServiceException("知识向量维度与冻结目标不一致");
                }
                try
                {
                    var store = await vectorStoreResolver.ResolveAsync(first.Target, timeout.Token);
                    var generations = storeGroup.ToDictionary(a => a.DocumentId, a => a.Generation);
                    var found = await store.SearchAsync(first.Target.Collection, embedded.Vectors[0],
                        Math.Clamp(request.Config.TopK, 1, 100),
                        new AiVectorFilter(storeGroup.Select(a => a.KnowledgeId).Distinct().ToArray(),
                            generations.Keys.ToArray(), generations), timeout.Token);
                    rankings.Add(found.Where(a => a.Score >= request.Config.Threshold).ToArray());
                }
                catch (OperationCanceledException) when (timeout.Token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    throw new ServiceException("retrieval_unavailable", "知识检索服务暂不可用", 503);
                }
            }
        }
        var best = AiVectorRrf.Fuse(rankings, Math.Clamp(request.Config.TopK, 1, 100)).ToArray();
        if (best.Length == 0)
        {
            return Empty();
        }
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
