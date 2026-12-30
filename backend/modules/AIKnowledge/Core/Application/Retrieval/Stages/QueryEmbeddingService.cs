using System.Diagnostics;
using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

public sealed partial class QueryEmbeddingService(
    IAiKnowledgeRetrievalReadStore readStore,
    IAiModelCatalog modelCatalog,
    IEmbeddingClient embeddingClient,
    IEnumerable<IAiKnowledgeQueryExpander> queryExpanders,
    IEnumerable<IEmbeddingCache> embeddingCaches,
    ILogger<QueryEmbeddingService> logger)
{
    public async Task<IReadOnlyList<string>?> ExpandPreviewQueriesAsync(IReadOnlyCollection<long> knowledgeIds,
        string query, long userId, CancellationToken ct)
    {
        var queryExpander = queryExpanders.FirstOrDefault();
        if (queryExpander is null)
        {
            return null;
        }
        var enabled = (await readStore.ListQueryExpansionSettingsAsync(knowledgeIds, ct))
            .Where(static setting => setting.Enabled)
            .ToArray();
        if (enabled.Length == 0)
        {
            return null;
        }
        var modelKey = enabled.Select(static setting => setting.ModelKey)
            .FirstOrDefault(static key => !string.IsNullOrWhiteSpace(key));
        return await queryExpander.ExpandAsync(query, modelKey, userId, 0, ct);
    }

    public static List<string> BuildQueries(RetrievalPlan plan)
    {
        var queries = new List<string> { plan.Request.Question };
        if (plan.Request.AlternativeQueries is not { Count: > 0 })
        {
            return queries;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { plan.Request.Question };
        foreach (var alternative in plan.Request.AlternativeQueries)
        {
            var text = alternative?.Trim();
            if (!string.IsNullOrEmpty(text) && seen.Add(text))
            {
                queries.Add(text);
            }
        }

        return queries;
    }

    public async Task<QueryEmbeddingResult> EmbedAsync(RetrievalPlan plan, List<string> queries,
        CancellationToken timeoutToken)
    {
        var models = await modelCatalog.ListAsync(
            plan.Targets.Select(a => a.Target.EmbeddingModelKey).Distinct().ToArray(), timeoutToken);
        var modelMap = models.ToDictionary(a => a.ModelKey);
        var embeddedByModel = new Dictionary<string, IReadOnlyList<ReadOnlyMemory<float>>>(StringComparer.Ordinal);
        var queryVectors = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        foreach (var modelGroup in plan.Targets.GroupBy(a => a.Target.EmbeddingModelKey))
        {
            timeoutToken.ThrowIfCancellationRequested();
            if (!modelMap.TryGetValue(modelGroup.Key, out var model) || !model.Enabled || model.Dimension is not > 0)
            {
                throw new ServiceException("知识库 Embedding 模型不可用");
            }
            var embedded = await EmbedQueriesAsync(modelGroup.Key, model, queries, timeoutToken,
                new AiUsageContext(plan.Request.UserId, AiUsageScenes.Retrieval));
            embeddedByModel[modelGroup.Key] = embedded;
            queryVectors[modelGroup.Key] = embedded[0];
        }
        return new QueryEmbeddingResult(modelMap, embeddedByModel, queryVectors);
    }

    private async Task<ReadOnlyMemory<float>[]> EmbedQueriesAsync(string modelKey, AiModelCatalogItem model,
        List<string> queries, CancellationToken ct, AiUsageContext? usage = null)
    {
        var dimension = model.Dimension!.Value;
        var vectors = new ReadOnlyMemory<float>[queries.Count];
        var pending = new List<int>(queries.Count);
        var cacheKeys = new string[queries.Count];
        for (var i = 0; i < queries.Count; i++)
        {
            // 键由实际查询文本计算并与索引侧共用命名空间：同模型同词表下可直接命中复用。
            cacheKeys[i] = EmbeddingCacheKeyFactory.Key(modelKey, model.TokenizerAssetId, queries[i]);
        }

        var embeddingCache = embeddingCaches.FirstOrDefault();
        if (embeddingCache is null)
        {
            for (var i = 0; i < queries.Count; i++)
            {
                pending.Add(i);
            }
        }
        else
        {
            IReadOnlyDictionary<string, CachedEmbedding> cached;
            try
            {
                cached = await embeddingCache.GetManyAsync(modelKey, cacheKeys, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogEmbeddingCacheReadFailed(logger, modelKey, ex);
                cached = new Dictionary<string, CachedEmbedding>(StringComparer.Ordinal);
            }

            for (var i = 0; i < queries.Count; i++)
            {
                if (cached.TryGetValue(cacheKeys[i], out var item) && item.Vector.Length == dimension)
                {
                    vectors[i] = item.Vector;
                }
                else
                {
                    pending.Add(i);
                }
            }
        }

        if (pending.Count == 0)
        {
            return vectors;
        }

        var startedAt = Stopwatch.GetTimestamp();
        var embedded = await embeddingClient.EmbedAsync(modelKey,
            pending.Select(index => queries[index]).ToArray(), usage, ct);
        AiKnowledgeMetrics.EmbedDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        if (embedded.Vectors.Count != pending.Count)
        {
            throw new ServiceException("Embedding 返回数量与请求不一致");
        }

        var fresh = new Dictionary<string, CachedEmbedding>(pending.Count, StringComparer.Ordinal);
        for (var k = 0; k < pending.Count; k++)
        {
            var vector = embedded.Vectors[k];
            if (vector.Length != dimension)
            {
                throw new ServiceException("Embedding 返回维度与知识库配置不一致");
            }

            vectors[pending[k]] = vector;
            fresh[cacheKeys[pending[k]]] = new CachedEmbedding(vector.ToArray(), null, false);
        }

        if (embeddingCache is not null)
        {
            try
            {
                await embeddingCache.SetManyAsync(modelKey, fresh, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.LogEmbeddingCacheWriteFailed(logger, modelKey, ex);
            }
        }

        return vectors;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 读取失败，已按未命中处理")]
        public static partial void LogEmbeddingCacheReadFailed(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 写入失败，不影响本次检索")]
        public static partial void LogEmbeddingCacheWriteFailed(ILogger logger, string? modelKey, Exception exception);
    }
}
