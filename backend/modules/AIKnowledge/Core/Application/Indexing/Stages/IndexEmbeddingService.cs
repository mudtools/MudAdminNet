using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

public sealed partial class IndexEmbeddingService(
    IEmbeddingClient embeddingClient,
    IAiModelCatalog modelCatalog,
    IEnumerable<IEmbeddingCache> embeddingCaches,
    IOptions<AiRagOptions> ragOptions,
    ILogger<IndexEmbeddingService> logger)
{
    public async Task<AiModelCatalogItem> ResolveModelAsync(string modelKey, CancellationToken ct)
    {
        var model = await modelCatalog.FindAsync(modelKey, ct)
                    ?? throw new ServiceException("Embedding 模型不存在");
        if (!model.Enabled || model.Dimension is not > 0)
        {
            throw new ServiceException("Embedding 模型未启用或维度无效");
        }
        return model;
    }

    public async Task<IReadOnlyList<ReadOnlyMemory<float>>> ApplyFileNameWeightAsync(AiModelCatalogItem model,
        string modelKey, string fileName, IReadOnlyList<ReadOnlyMemory<float>> contentVectors, int batchSize,
        CancellationToken ct, AiUsageContext? usage = null)
    {
        var weight = Math.Clamp(ragOptions.Value.FileNameEmbdWeight, 0d, 0.5d);
        if (weight <= 0d || contentVectors.Count == 0)
        {
            return contentVectors;
        }

        var dimension = model.Dimension!.Value;
        var titleVector = await EmbedFileNameVectorAsync(model, modelKey, fileName, batchSize, ct, usage);
        if (titleVector.IsEmpty || titleVector.Length != dimension)
        {
            Log.FileNameEmbeddingUnavailable(logger, fileName, dimension, titleVector.Length);
            return contentVectors;
        }

        var merged = new ReadOnlyMemory<float>[contentVectors.Count];
        var title = titleVector.Span;
        for (var index = 0; index < contentVectors.Count; index++)
        {
            var content = contentVectors[index].Span;
            if (content.Length != dimension)
            {
                throw new ServiceException("Embedding 返回数量或维度与模型配置不一致");
            }
            var buffer = new float[dimension];
            for (var d = 0; d < dimension; d++)
            {
                buffer[d] = (float)(weight * title[d] + (1d - weight) * content[d]);
            }
            merged[index] = new ReadOnlyMemory<float>(buffer);
        }

        return merged;
    }

    private async Task<ReadOnlyMemory<float>> EmbedFileNameVectorAsync(AiModelCatalogItem model, string modelKey,
        string fileName, int batchSize, CancellationToken ct, AiUsageContext? usage = null)
    {
        var cacheKey = $"__mud_filename__:{fileName}";
        var embeddingCache = embeddingCaches.FirstOrDefault();
        if (embeddingCache is not null)
        {
            try
            {
                var cached = await embeddingCache.GetManyAsync(modelKey, [cacheKey], ct);
                if (cached.TryGetValue(cacheKey, out var vector) && vector.Length == model.Dimension)
                {
                    return vector;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.EmbeddingCacheReadFailed(logger, modelKey, ex);
            }
        }

        var vectors = await EmbedTextsAsync(model, modelKey, [cacheKey], batchSize, null, ct, usage);
        var fileNameVector = vectors.Count == 1 ? vectors[0] : ReadOnlyMemory<float>.Empty;
        if (embeddingCache is not null && !fileNameVector.IsEmpty)
        {
            try
            {
                await embeddingCache.SetManyAsync(modelKey,
                    new Dictionary<string, ReadOnlyMemory<float>> { [cacheKey] = fileNameVector }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.EmbeddingCacheWriteFailed(logger, modelKey, ex);
            }
        }
        return fileNameVector;
    }

    public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedTextsAsync(AiModelCatalogItem model,
        string modelKey, string[] texts, int batchSize, Func<int, int, CancellationToken, Task>? onBatch,
        CancellationToken ct, AiUsageContext? usage = null)
    {
        var dimension = model.Dimension!.Value;
        var vectors = new ReadOnlyMemory<float>[texts.Length];
        var pending = new List<int>(texts.Length);
        var embeddingCache = embeddingCaches.FirstOrDefault();
        if (embeddingCache is null)
        {
            for (var i = 0; i < texts.Length; i++)
            {
                pending.Add(i);
            }
        }
        else
        {
            IReadOnlyDictionary<string, ReadOnlyMemory<float>> cached;
            try
            {
                cached = await embeddingCache.GetManyAsync(modelKey, texts, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.EmbeddingCacheReadFailed(logger, modelKey, ex);
                cached = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
            }

            for (var i = 0; i < texts.Length; i++)
            {
                if (cached.TryGetValue(texts[i], out var vector) && vector.Length == dimension)
                {
                    vectors[i] = vector;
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

        var fresh = new Dictionary<string, ReadOnlyMemory<float>>(pending.Count, StringComparer.Ordinal);
        var totalBatches = (pending.Count + batchSize - 1) / batchSize;
        var completedBatches = 0;
        for (var offset = 0; offset < pending.Count; offset += batchSize)
        {
            var batchIndexes = pending.Skip(offset).Take(batchSize).ToArray();
            var batch = batchIndexes.Select(index => texts[index]).ToArray();
            var embedded = await embeddingClient.EmbedAsync(modelKey, batch, usage, ct);
            if (embedded.Dimension != model.Dimension || embedded.Vectors.Count != batch.Length
                || embedded.Vectors.Any(vector => vector.Length != model.Dimension))
            {
                throw new ServiceException("Embedding 返回数量或维度与模型配置不一致");
            }

            for (var k = 0; k < batchIndexes.Length; k++)
            {
                vectors[batchIndexes[k]] = embedded.Vectors[k];
                fresh[batch[k]] = embedded.Vectors[k];
            }

            completedBatches++;
            if (onBatch is not null)
            {
                await onBatch(completedBatches, totalBatches, ct);
            }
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
                Log.EmbeddingCacheWriteFailed(logger, modelKey, ex);
            }
        }

        return vectors;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 读取失败，已按未命中处理")]
        public static partial void EmbeddingCacheReadFailed(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 写入失败，不影响本次索引")]
        public static partial void EmbeddingCacheWriteFailed(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "文件名加权向量不可用（fileName={FileName}），本次按纯内容向量索引：期望维度 {ExpectedDimension}，实际 {ActualDimension}")]
        public static partial void FileNameEmbeddingUnavailable(ILogger logger, string? fileName,
            int expectedDimension, int actualDimension);
    }
}
