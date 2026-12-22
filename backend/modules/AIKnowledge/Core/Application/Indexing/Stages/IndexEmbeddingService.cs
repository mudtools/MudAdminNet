using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

/// <summary>
/// 单次嵌入调用的预算上限：块数或时长任一先耗尽即停止后续派发，已完成的向量保留。
/// 任一项取值为 0 表示不限制该维度（与区域描述预算口径一致），负数按不限制处理并建议启动期拦下。
/// </summary>
public readonly record struct EmbeddingBudget(int MaxBlocks, TimeSpan MaxDuration);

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

    private const int MinShrinkChars = 1;

    public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedTextsAsync(AiModelCatalogItem model,
        string modelKey, string[] texts, int batchSize, Func<int, int, CancellationToken, Task>? onBatch,
        CancellationToken ct, AiUsageContext? usage = null, EmbeddingBudget? budget = null,
        Action<string>? onDegraded = null)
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

        var budgetNoteRaised = false;
        var budgetStopwatch = budget is null ? null : Stopwatch.StartNew();
        var effectiveTotal = budget is null || budget.Value.MaxBlocks <= 0
            ? pending.Count
            : Math.Clamp(budget.Value.MaxBlocks, 0, pending.Count);
        var fresh = new Dictionary<string, ReadOnlyMemory<float>>(effectiveTotal, StringComparer.Ordinal);
        var totalBatches = (effectiveTotal + batchSize - 1) / batchSize;
        var completedBatches = 0;
        var offset = 0;
        while (offset < effectiveTotal)
        {
            if (IsDurationExhausted(budget, budgetStopwatch))
            {
                budgetNoteRaised = true;
                onDegraded?.Invoke(
                    $"嵌入时长预算耗尽（上限 {budget!.Value.MaxDuration.TotalSeconds:0} 秒），剩余 {pending.Count - offset} 块未向量化");
                break;
            }

            // 预算按逻辑块数计：截断重发不额外计数，避免同一块多次尝试放大预算
            var take = Math.Min(batchSize, effectiveTotal - offset);
            var batchIndexes = pending.Skip(offset).Take(take).ToArray();
            var batch = batchIndexes.Select(index => texts[index]).ToArray();
            try
            {
                var embedded = await embeddingClient.EmbedAsync(modelKey, batch, usage, ct);
                ValidateEmbedded(embedded, model, batch.Length);
                for (var k = 0; k < batchIndexes.Length; k++)
                {
                    vectors[batchIndexes[k]] = embedded.Vectors[k];
                    fresh[batch[k]] = embedded.Vectors[k];
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (EmbeddingFailureClassifier.IsInputTooLong(ex))
            {
                // 个别输入超窗会让整批被上游拒绝，逐块收缩重发而不是让整批失败
                Log.EmbeddingBatchRejectedByWindow(logger, modelKey, batch.Length);
                foreach (var index in batchIndexes)
                {
                    var (vector, note) = await EmbedSingleWithShrinkAsync(model, modelKey, texts[index], usage, ct);
                    vectors[index] = vector;
                    if (note is not null)
                    {
                        onDegraded?.Invoke(note);
                    }
                    if (!vector.IsEmpty)
                    {
                        fresh[texts[index]] = vector;
                    }
                }
            }

            offset += batchIndexes.Length;
            completedBatches++;
            if (onBatch is not null)
            {
                await onBatch(completedBatches, totalBatches, ct);
            }
        }

        // 块数刚好用尽时循环正常退出，这里补一条注记说明剩余未派发的块
        if (!budgetNoteRaised && budget is not null && offset < pending.Count)
        {
            onDegraded?.Invoke(
                $"嵌入块数预算耗尽（上限 {budget.Value.MaxBlocks} 块），剩余 {pending.Count - offset} 块未向量化");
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

    private static bool IsDurationExhausted(EmbeddingBudget? budget, Stopwatch? budgetStopwatch)
        => budget is not null && budgetStopwatch is not null && budget.Value.MaxDuration > TimeSpan.Zero
           && budgetStopwatch.Elapsed >= budget.Value.MaxDuration;

    /// <summary>
    /// 单条嵌入并在超窗时逐级减半重发；收缩到下限仍超窗则置空该块并注记，不牵连整篇文档。
    /// </summary>
    private async Task<(ReadOnlyMemory<float> Vector, string? Note)> EmbedSingleWithShrinkAsync(
        AiModelCatalogItem model, string modelKey, string text, AiUsageContext? usage, CancellationToken ct)
    {
        var candidate = text;
        var shrunk = false;
        while (true)
        {
            AiEmbeddingResult embedded;
            try
            {
                embedded = await embeddingClient.EmbedAsync(modelKey, [candidate], usage, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (!EmbeddingFailureClassifier.IsInputTooLong(ex))
                {
                    throw;
                }
                if (candidate.Length <= MinShrinkChars)
                {
                    Log.EmbeddingChunkDegraded(logger, modelKey);
                    return (ReadOnlyMemory<float>.Empty, "文本超出模型窗口且收缩到下限仍不可嵌入，已置空该块向量");
                }
                candidate = ShrinkHead(candidate);
                shrunk = true;
                continue;
            }

            ValidateEmbedded(embedded, model, 1);
            if (!shrunk)
            {
                return (embedded.Vectors[0], null);
            }
            Log.EmbeddingChunkShrunk(logger, modelKey, candidate.Length);
            return (embedded.Vectors[0], $"文本超出模型窗口，已截断为 {candidate.Length} 字后完成嵌入");
        }
    }

    private static void ValidateEmbedded(AiEmbeddingResult embedded, AiModelCatalogItem model, int expectedCount)
    {
        if (embedded.Dimension != model.Dimension || embedded.Vectors.Count != expectedCount
            || embedded.Vectors.Any(vector => vector.Length != model.Dimension))
        {
            throw new ServiceException("Embedding 返回数量或维度与模型配置不一致");
        }
    }

    private static string ShrinkHead(string text)
    {
        var length = Math.Max(MinShrinkChars, text.Length / 2);
        if (length >= text.Length)
        {
            return text;
        }
        // 避免把代理对切成两半产生无效字符
        if (char.IsHighSurrogate(text[length - 1]) && length > MinShrinkChars)
        {
            length--;
        }
        return text[..length];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Embedding 批次因输入超出模型窗口被上游拒绝：modelKey={ModelKey} count={Count}，改为逐块收缩重发")]
        public static partial void EmbeddingBatchRejectedByWindow(ILogger logger, string? modelKey, int count);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "文本嵌入超窗收缩后完成：modelKey={ModelKey} length={Length}")]
        public static partial void EmbeddingChunkShrunk(ILogger logger, string? modelKey, int length);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "文本嵌入收缩到下限仍超窗，该块向量置空：modelKey={ModelKey}")]
        public static partial void EmbeddingChunkDegraded(ILogger logger, string? modelKey);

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
