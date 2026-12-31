using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 单次嵌入调用的预算上限：块数或时长任一先耗尽即停止后续派发，已完成的向量保留。
/// 任一项取值为 0 表示不限制该维度（与区域描述预算口径一致），负数按不限制处理并建议启动期拦下。
/// </summary>
public readonly record struct EmbeddingBudget(int MaxBlocks, TimeSpan MaxDuration);

/// <summary>
/// 索引侧嵌入编排：缓存键与模型输入严格同源、预算与超窗降级逐块留痕、文件名加权不再引爆缺向量块。
/// </summary>
public sealed partial class IndexEmbeddingService(
    IEmbeddingClient embeddingClient,
    IAiModelCatalog modelCatalog,
    IEnumerable<IEmbeddingCache> embeddingCaches,
    IEmbeddingTokenCounter tokenCounter,
    IOptions<AiRagOptions> ragOptions,
    ILogger<IndexEmbeddingService> logger)
{
    /// <summary>超窗裁剪比例阶梯：整窗 → 3/4 → 1/2 → 1/4 → 1/8，逐级收敛而不是对半硬切。</summary>
    private static readonly double[] WindowLadder = [1d, 0.75d, 0.5d, 0.25d, 0.125d];

    /// <summary>裁剪地板：即使窗口很小也保留至少 64 token，避免单块被切成无意义碎片。</summary>
    private const int MinWindowTokens = 64;

    /// <summary>单批条数下限（与 SysAiModel.MinEmbeddingBatchSize 同口径）。</summary>
    private const int MinBatchSize = 1;

    /// <summary>单批条数上限（与 SysAiModel.MaxEmbeddingBatchSize 同口径）。</summary>
    private const int MaxBatchSize = 256;

    /// <summary>模型卡未配置输入窗口时的 provider 约定默认值（对齐主流 OpenAI 兼容端点）。</summary>
    private const int DefaultWindowTokens = 8_192;

    /// <summary>ada/cl100k/text-embedding-3 系列约定的输入窗口。</summary>
    private const int OpenAiWindowTokens = 8_191;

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

    /// <summary>
    /// 批量嵌入并返回逐块结果。缓存键默认由 <paramref name="inputTexts"/> 实际输入计算，
    /// 与送入模型的文本严格一一对应；超窗裁剪结果只写裁剪后文本的键，绝不回填原文键。
    /// <para>
    /// <paramref name="cacheKeysOverride"/> 仅供文件名加权这类「模型输入与缓存命名空间分离」的场景：
    /// 传入后与 <paramref name="inputTexts"/> 等长且按下标对应，缓存只按该键寻址，模型输入仍是纯文本。
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<ChunkVectorOutcome>> EmbedTextsWithOutcomeAsync(AiModelCatalogItem model,
        string modelKey, string[] inputTexts, int batchSize, Func<int, int, CancellationToken, Task>? onBatch,
        CancellationToken ct, AiUsageContext? usage = null, EmbeddingBudget? budget = null,
        Action<string>? onDegraded = null, string[]? cacheKeysOverride = null)
    {
        var dimension = model.Dimension!.Value;
        if (cacheKeysOverride is not null && cacheKeysOverride.Length != inputTexts.Length)
        {
            throw new ServiceException("Embedding 缓存键覆盖数组与输入文本数量不一致");
        }

        var outcomes = new ChunkVectorOutcome[inputTexts.Length];
        var pending = new List<int>(inputTexts.Length);
        var cachedTruncatedCount = 0;
        var cachedTruncatedTokens = 0L;
        var cacheKeys = new string[inputTexts.Length];
        for (var i = 0; i < inputTexts.Length; i++)
        {
            cacheKeys[i] = cacheKeysOverride?[i]
                ?? EmbeddingCacheKeyFactory.Key(modelKey, model.TokenizerAssetId, inputTexts[i]);
        }

        var embeddingCache = embeddingCaches.FirstOrDefault();
        if (embeddingCache is null)
        {
            for (var i = 0; i < inputTexts.Length; i++)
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
                Log.EmbeddingCacheReadFailed(logger, modelKey, ex);
                cached = new Dictionary<string, CachedEmbedding>(StringComparer.Ordinal);
            }

            for (var i = 0; i < inputTexts.Length; i++)
            {
                if (cached.TryGetValue(cacheKeys[i], out var item) && item.Vector.Length == dimension)
                {
                    outcomes[i] = new ChunkVectorOutcome(i, item.Vector, item.Truncated
                        ? AiKnowledgeChunkVectorStatus.TruncatedEmbedded
                        : AiKnowledgeChunkVectorStatus.Embedded, null, item.EffectiveTokens, item.Truncated);
                    if (item.Truncated)
                    {
                        cachedTruncatedCount++;
                        cachedTruncatedTokens += item.EffectiveTokens ?? 0;
                    }
                }
                else
                {
                    pending.Add(i);
                }
            }

            // 缓存命中裁剪向量与实时裁剪同为降级事实：还原状态与 token 数之外必须回放逐块注记，避免复用路径静默丢诊断。
            if (cachedTruncatedCount > 0 && onDegraded is not null)
            {
                onDegraded($"缓存命中 {cachedTruncatedCount} 个超窗裁剪向量（合计 {cachedTruncatedTokens} token），按 truncated_embedded 复用");
            }
        }

        if (pending.Count == 0)
        {
            return outcomes;
        }

        var budgetNoteRaised = false;
        var budgetStopwatch = budget is null ? null : Stopwatch.StartNew();
        var effectiveTotal = budget is null || budget.Value.MaxBlocks <= 0
            ? pending.Count
            : Math.Clamp(budget.Value.MaxBlocks, 0, pending.Count);
        var totalBatches = (effectiveTotal + batchSize - 1) / batchSize;
        var completedBatches = 0;
        var offset = 0;
        while (offset < effectiveTotal)
        {
            if (IsDurationExhausted(budget, budgetStopwatch))
            {
                var remaining = pending.Count - offset;
                MarkRemaining(outcomes, pending, offset, AiKnowledgeChunkVectorStatus.SkippedDurationBudget,
                    AiKnowledgeVectorReasonCodes.DurationBudget);
                AiKnowledgeMetrics.OnEmbeddingDegradedBlocks(remaining, AiKnowledgeVectorReasonCodes.DurationBudget);
                budgetNoteRaised = true;
                onDegraded?.Invoke(
                    $"嵌入时长预算耗尽（上限 {budget!.Value.MaxDuration.TotalSeconds:0} 秒），剩余 {remaining} 块未向量化");
                break;
            }

            // 预算按逻辑块数计：截断重发不额外计数，避免同一块多次尝试放大预算
            var take = Math.Min(batchSize, effectiveTotal - offset);
            var batchIndexes = pending.Skip(offset).Take(take).ToArray();
            var batchTexts = batchIndexes.Select(index => inputTexts[index]).ToArray();
            try
            {
                var embedded = await embeddingClient.EmbedAsync(modelKey, batchTexts, usage, ct);
                ValidateEmbedded(embedded, model, batchTexts.Length);
                var fresh = new Dictionary<string, CachedEmbedding>(batchIndexes.Length, StringComparer.Ordinal);
                for (var k = 0; k < batchIndexes.Length; k++)
                {
                    var index = batchIndexes[k];
                    outcomes[index] = new ChunkVectorOutcome(index, embedded.Vectors[k],
                        AiKnowledgeChunkVectorStatus.Embedded);
                    fresh[cacheKeys[index]] = new CachedEmbedding(embedded.Vectors[k].ToArray(), null, false);
                }

                await WriteCacheAsync(embeddingCache, modelKey, fresh, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (EmbeddingFailureClassifier.IsInputTooLong(ex))
            {
                // 个别输入超窗会让整批被上游拒绝，逐块收缩重发而不是让整批失败
                Log.EmbeddingBatchRejectedByWindow(logger, modelKey, batchTexts.Length);
                foreach (var index in batchIndexes)
                {
                    var (vector, status, reasonCode, tokens, truncated, cacheKey, note) =
                        await EmbedSingleWithLadderAsync(model, modelKey, inputTexts[index], usage, ct);
                    outcomes[index] = new ChunkVectorOutcome(index, vector, status, reasonCode, tokens, truncated);
                    if (note is not null)
                    {
                        onDegraded?.Invoke(note);
                    }

                    if (!vector.IsEmpty)
                    {
                        await WriteCacheAsync(embeddingCache, modelKey,
                            new Dictionary<string, CachedEmbedding>
                            {
                                [cacheKey] = new CachedEmbedding(vector.ToArray(), tokens, truncated)
                            }, ct);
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
            var remaining = pending.Count - offset;
            MarkRemaining(outcomes, pending, offset, AiKnowledgeChunkVectorStatus.SkippedBlocksBudget,
                AiKnowledgeVectorReasonCodes.BlocksBudget);
            AiKnowledgeMetrics.OnEmbeddingDegradedBlocks(remaining, AiKnowledgeVectorReasonCodes.BlocksBudget);
            onDegraded?.Invoke(
                $"嵌入块数预算耗尽（上限 {budget.Value.MaxBlocks} 块），剩余 {remaining} 块未向量化");
        }

        return outcomes;
    }

    /// <summary>
    /// 文件名加权：以 <see cref="ChunkVectorOutcome"/> 列表为输入输出，缺向量块原样保留（状态与原因码不变），
    /// 只有有效向量块参与加权，绝不因个别块缺向量导致整篇索引失败。
    /// </summary>
    public async Task<IReadOnlyList<ChunkVectorOutcome>> ApplyFileNameWeightAsync(AiModelCatalogItem model,
        string modelKey, string fileName, IReadOnlyList<ChunkVectorOutcome> items, int batchSize,
        CancellationToken ct, AiUsageContext? usage = null, Action<string>? onDegraded = null)
    {
        var weight = Math.Clamp(ragOptions.Value.FileNameEmbdWeight, 0d, 0.5d);
        if (weight <= 0d || items.Count == 0 || items.All(item => !item.HasVector))
        {
            return items;
        }

        var dimension = model.Dimension!.Value;
        var titleVector = await EmbedFileNameVectorAsync(model, modelKey, fileName, batchSize, ct, usage);
        if (titleVector.IsEmpty || titleVector.Length != dimension)
        {
            Log.FileNameEmbeddingUnavailable(logger, fileName, dimension, titleVector.Length);
            onDegraded?.Invoke("文件名向量不可用，本次按纯内容向量索引（缺文件名加权不阻断索引）");
            return items;
        }

        var merged = new ChunkVectorOutcome[items.Count];
        var title = titleVector.Span;
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var content = item.Vector.Span;
            if (!item.HasVector)
            {
                // 缺向量块保持原状：不加权、不抛错，状态与原因码继续如实表达缺向量事实。
                merged[index] = item;
                continue;
            }

            if (content.Length != dimension)
            {
                throw new ServiceException("Embedding 返回数量或维度与模型配置不一致");
            }

            var buffer = new float[dimension];
            for (var d = 0; d < dimension; d++)
            {
                buffer[d] = (float)(weight * title[d] + (1d - weight) * content[d]);
            }

            // 加权只改变向量数值，不改变该块原有的状态、原因码与裁剪事实：
            // 标题向量本次可用却给正常块盖“文件名不可用”会把降级统计与界面提示带偏。
            merged[index] = item with
            {
                Vector = new ReadOnlyMemory<float>(buffer)
            };
        }

        return merged;
    }

    private async Task<ReadOnlyMemory<float>> EmbedFileNameVectorAsync(AiModelCatalogItem model, string modelKey,
        string fileName, int batchSize, CancellationToken ct, AiUsageContext? usage = null)
    {
        // 模型输入恒为纯文件名；缓存只按独立命名空间的文件名键寻址，避免污染普通文本键空间，
        // 也不再出现同一向量双键存储。缓存命中、写入与降级均由统一嵌入入口负责。
        var cacheKey = EmbeddingCacheKeyFactory.FileNameKey(modelKey, model.TokenizerAssetId, fileName);
        var vectors = await EmbedTextsWithOutcomeAsync(model, modelKey, [fileName], batchSize, null, ct, usage,
            cacheKeysOverride: [cacheKey]);
        return vectors.Count == 1 && vectors[0].HasVector ? vectors[0].Vector : ReadOnlyMemory<float>.Empty;
    }

    private static void MarkRemaining(ChunkVectorOutcome[] outcomes, List<int> pending, int offset,
        string status, string reasonCode)
    {
        for (var i = offset; i < pending.Count; i++)
        {
            outcomes[pending[i]] = ChunkVectorOutcome.Empty(pending[i], status, reasonCode);
        }
    }

    private async Task WriteCacheAsync(IEmbeddingCache? embeddingCache, string modelKey,
        Dictionary<string, CachedEmbedding> fresh, CancellationToken ct)
    {
        if (embeddingCache is null || fresh.Count == 0)
        {
            return;
        }

        try
        {
            // 每批落一次缓存：长文档中途失败时已完成的批次仍可命中，重跑不重复付费。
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

    private static bool IsDurationExhausted(EmbeddingBudget? budget, Stopwatch? budgetStopwatch)
        => budget is not null && budgetStopwatch is not null && budget.Value.MaxDuration > TimeSpan.Zero
           && budgetStopwatch.Elapsed >= budget.Value.MaxDuration;

    /// <summary>
    /// 单条嵌入并按比例阶梯裁剪重发：1 → 0.75 → 0.5 → 0.25 → 0.125（地板 64 token），
    /// 每档都从原文重新裁剪而不是在上次结果上继续切，避免误差累积；全部档位失败才置空该块。
    /// 返回值中的缓存键按实际送入模型的候选文本计算，保证键与输入同源。
    /// </summary>
    private async Task<(ReadOnlyMemory<float> Vector, string Status, string? ReasonCode, int? Tokens, bool Truncated,
        string CacheKey, string? Note)> EmbedSingleWithLadderAsync(AiModelCatalogItem model, string modelKey,
        string text, AiUsageContext? usage, CancellationToken ct)
    {
        var window = ResolveEmbeddingWindow(model);
        var floor = Math.Clamp(MinWindowTokens, 1, Math.Max(1, window));
        for (var step = 0; step < WindowLadder.Length; step++)
        {
            var target = Math.Max(floor, (int)Math.Floor(window * WindowLadder[step]));
            // 比例取整可能让最后一档与上一档同值，去掉重复档位
            if (step > 0 && target >= (int)Math.Floor(window * WindowLadder[step - 1]))
            {
                continue;
            }

            var candidate = TokenCounter.TruncateToTokenBudget(modelKey, model.TokenizerAssetId, text, target);
            var candidateKey = EmbeddingCacheKeyFactory.Key(modelKey, model.TokenizerAssetId, candidate);
            AiEmbeddingResult embedded;
            try
            {
                embedded = await embeddingClient.EmbedAsync(modelKey, [candidate], usage, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (EmbeddingFailureClassifier.IsInputTooLong(ex))
            {
                Log.EmbeddingLadderRetry(logger, modelKey, step + 1, target);
                continue;
            }

            ValidateEmbedded(embedded, model, 1);
            var shrunk = candidate.Length < text.Length;
            if (!shrunk)
            {
                return (embedded.Vectors[0], AiKnowledgeChunkVectorStatus.Embedded, null, null, false, candidateKey, null);
            }

            if (step > 0)
            {
                AiKnowledgeMetrics.OnEmbeddingWindowShrink();
            }

            var count = tokenCounter.Count(modelKey, model.TokenizerAssetId, candidate);
            TrackTokenizerMode(count);
            Log.EmbeddingChunkShrunk(logger, modelKey, window, step + 1, count.Tokens);
            return (embedded.Vectors[0], AiKnowledgeChunkVectorStatus.TruncatedEmbedded, null, count.Tokens, true,
                candidateKey,
                $"文本超出模型窗口，按阶梯第 {step + 1} 档裁剪为 {count.Tokens} token" +
                $"（窗口 {window}，tokenizer_mode={count.FallbackLabel}）后完成嵌入");
        }

        Log.EmbeddingChunkDegraded(logger, modelKey, window);
        AiKnowledgeMetrics.OnEmbeddingDegradedBlocks(1, AiKnowledgeVectorReasonCodes.WindowExhausted);
        return (ReadOnlyMemory<float>.Empty, AiKnowledgeChunkVectorStatus.FailedWindow,
            AiKnowledgeVectorReasonCodes.WindowExhausted, null, false, string.Empty,
            $"文本超出模型窗口且逐档裁剪到地板 {floor} token 仍不可嵌入，已置空该块向量");
    }

    /// <summary>
    /// 输入窗口：模型卡显式配置优先；未配置时按 provider 约定解析（ada/cl100k/text-embedding-3 为 8191，其余默认 8192）。
    /// </summary>
    public static int ResolveEmbeddingWindow(AiModelCatalogItem model)
    {
        if (model.MaxTokens is > 0)
        {
            return model.MaxTokens.Value;
        }

        var key = model.ModelKey ?? string.Empty;
        return key.Contains("ada", StringComparison.OrdinalIgnoreCase)
               || key.Contains("cl100k", StringComparison.OrdinalIgnoreCase)
               || key.Contains("embedding-3", StringComparison.OrdinalIgnoreCase)
            ? OpenAiWindowTokens
            : DefaultWindowTokens;
    }

    /// <summary>单批条数：模型卡可覆盖全局配置，两者统一钳到实体允许区间（与 SysAiModel 同口径）。</summary>
    public static int ResolveBatchSize(AiModelCatalogItem model, int configuredBatchSize)
        => model.BatchSize is > 0
            ? Math.Clamp(model.BatchSize.Value, MinBatchSize, MaxBatchSize)
            : Math.Clamp(configuredBatchSize, MinBatchSize, MaxBatchSize);

    /// <summary>
    /// fallback 一律留痕：档位偏离模型卡口径（启发式，或词表资产加载失败）时按标签计数，禁止静默。
    /// </summary>
    private static void TrackTokenizerMode(EmbeddingTokenCount count)
    {
        if (count.FallbackLabel is EmbeddingTokenizerModes.Real or EmbeddingTokenizerModes.Asset)
        {
            return;
        }

        AiKnowledgeMetrics.OnTokenizerFallback(count.FallbackLabel);
    }

    private static void ValidateEmbedded(AiEmbeddingResult embedded, AiModelCatalogItem model, int expectedCount)
    {
        if (embedded.Dimension != model.Dimension || embedded.Vectors.Count != expectedCount
            || embedded.Vectors.Any(vector => vector.Length != model.Dimension))
        {
            throw new ServiceException("Embedding 返回数量或维度与模型配置不一致");
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Embedding 批次因输入超出模型窗口被上游拒绝：modelKey={ModelKey} count={Count}，改为逐块按比例阶梯裁剪重发")]
        public static partial void EmbeddingBatchRejectedByWindow(ILogger logger, string? modelKey, int count);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "Embedding 超窗裁剪第 {Step} 档仍被拒（target={TargetTokens} token），继续下一档：modelKey={ModelKey}")]
        public static partial void EmbeddingLadderRetry(ILogger logger, string? modelKey, int step, int targetTokens);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "文本嵌入超窗按阶梯第 {Step} 档裁剪后完成：modelKey={ModelKey} window={Window} tokens={Tokens}")]
        public static partial void EmbeddingChunkShrunk(ILogger logger, string? modelKey, int window, int step, int tokens);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "文本嵌入逐档裁剪到地板仍超窗，该块向量置空：modelKey={ModelKey} window={Window}")]
        public static partial void EmbeddingChunkDegraded(ILogger logger, string? modelKey, int window);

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
