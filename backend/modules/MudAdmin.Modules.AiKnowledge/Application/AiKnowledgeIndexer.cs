using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application;

public sealed partial class AiKnowledgeIndexer(
    IAiKnowledgeRepository repository,
    IStoredFileReader fileReader,
    IDocumentTextExtractor textExtractor,
    IEmbeddingClient embeddingClient,
    IAiModelCatalog modelCatalog,
    IMediator mediator,
    IIdGenerator idGenerator,
    KnowledgeChunker chunker,
    IOptions<AiRagOptions> ragOptions,
    IOptions<AiVectorStoreOptions> vectorOptions,
    ILogger<AiKnowledgeIndexer> logger,
    IEmbeddingCache? embeddingCache = null,
    IAiKnowledgeChunkEnhancer? chunkEnhancer = null)
{
    public async Task<bool> IndexAsync(long documentId, CancellationToken ct = default)
    {
        var document = await repository.GetDocumentAsync(documentId, ct);
        if (document is null)
        {
            return false;
        }
        var knowledge = await repository.GetAsync(document.KnowledgeId, ct);
        if (knowledge is null || knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            return false;
        }
        var lease = await mediator.Send(new ClaimAiKnowledgeDocumentCommand(documentId), ct);
        if (lease is null)
        {
            return false;
        }
        try
        {
            var model = await modelCatalog.FindAsync(knowledge.EmbeddingModelKey, ct)
                         ?? throw new ServiceException("Embedding 模型不存在");
            if (!model.Enabled || model.Dimension is not > 0)
            {
                throw new ServiceException("Embedding 模型未启用或维度无效");
            }
            var stored = await fileReader.ReadAsync(lease.OssId, ct)
                         ?? throw new ServiceException("知识文档原文件不存在");
            var limits = ragOptions.Value;
            if (stored.Content.Length > limits.MaxDocumentBytes || stored.Content.Length == 0)
            {
                throw new ServiceException("知识文档为空或超过索引大小上限");
            }
            var extracted = await textExtractor.ExtractAsync(stored.Content, lease.FileName,
                new DocumentExtractionLimits(limits.MaxDocumentChars, limits.MaxPdfPages,
                    MaxOcrPages: limits.PdfOcrMaxPages,
                    OcrBudgetSeconds: limits.PdfOcrBudgetSeconds), ct);
            // 判据只保留“无可用文本”与“被字符上限截断”：部分页不可读不再伪失败——
            // 有可读页就照常索引（否则扫描件中夹一张转曲页会让整篇白跑），不可读页仅记告警
            if (!extracted.Success || extracted.Truncated)
            {
                throw new ServiceException(extracted.Error ?? "知识文档无法抽取有效文本");
            }
            if (extracted.UnreadablePages.Count > 0)
            {
                Log.PagesUnreadable(logger, lease.DocumentId, extracted.UnreadablePages.Count, extracted.Note);
            }
            var batchSize = Math.Clamp(limits.IndexBatchSize, 1, 100);
            // 知识库级数值覆盖；未配置时两个字段均为 null，等价于全用全局值。
            var sizing = new ChunkSizingOverride(knowledge.ChunkTargetChars, knowledge.ChunkOverlapChars);
            IReadOnlyList<SentenceVector>? sentenceVectors = null;
            if (chunker.RequiresSentenceEmbeddings)
            {
                // 语义分块：先对句子取向量（用于断点判定），再交给策略分组；
                // 代价是句子与块各 embedding 一次，仅在该策略显式开启时发生。
                var sentences = chunker.SplitSentences(extracted.Text, sizing);
                var sentenceEmbeddings = await EmbedTextsAsync(model, knowledge.EmbeddingModelKey,
                    sentences.Select(sentence => sentence.Text).ToArray(), batchSize, ct);
                sentenceVectors = sentences
                    .Select((sentence, index) => new SentenceVector(sentence, sentenceEmbeddings[index]))
                    .ToArray();
            }

            var textChunks = chunker.ChunkForIndex(extracted.Sections, extracted.Text, sentenceVectors, sizing);
            var texts = textChunks.Select(chunk => chunk.Text).ToArray();
            // 关键词/问题增强在 embedding 之前完成：字段只进关键词通道，向量仍只对正文生成。
            var enhancement = await EnhanceChunksAsync(lease.DocumentId, document.OwnerId, texts, limits, ct);
            var vectors = await EmbedTextsAsync(model, knowledge.EmbeddingModelKey, texts, batchSize, ct);
            var chunks = textChunks.Select((chunk, index) =>
            {
                // 上下文预算按”实际送入模型的文本”计量：父子分块喂的是父块正文，
                // 若只算子块 token 会低估约 parent/child 倍，导致 MaxContextTokens 失效。
                var contextText = string.IsNullOrEmpty(chunk.ParentText) ? chunk.Text : chunk.ParentText!;
                var enriched = enhancement?.Items is { } items && index < items.Count ? items[index] : null;
                return new AiKnowledgeIndexChunk(index + 1, chunk.Text,
                    KnowledgeTokenizer.Count(limits.ChunkTokenizerModel, contextText), vectors[index],
                    chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page, chunk.ParentText,
                    chunk.PrefixText, enriched?.Keywords, enriched?.Questions);
            }).ToArray();
            var enhanceNote = CombineNotes(extracted.Note, enhancement?.Note);
            var collection = $"{vectorOptions.Value.CollectionPrefix.TrimEnd('_')}_knowledge_{knowledge.Id}";
            var target = new AiVectorTargetSnapshot(idGenerator.NextId(), knowledge.Id, lease.DocumentId,
                lease.Generation, lease.Attempts, vectorOptions.Value.Provider, collection,
                model.Dimension.Value, knowledge.EmbeddingModelKey);
            if (string.Equals(target.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase))
            {
                // BuiltIn 是进程内余弦兜底，分段数超限时索引直接失败并给出切换指引，
                // 而不是”索引成功、检索超时”。
                var maxChunks = vectorOptions.Value.BuiltInMaxChunks;
                if (maxChunks > 0 && chunks.Length > maxChunks)
                {
                    throw new ServiceException(
                        $"内置向量存储仅支持不超过 {maxChunks} 分段的知识库（当前 {chunks.Length}），" +
                        "请切换 PgVector/Qdrant 或拆分知识库");
                }

                return await mediator.Send(
                    new CompleteAiKnowledgeDocumentCommand(lease, chunks, target, enhanceNote), ct);
            }
            await mediator.Send(
                new PrepareExternalAiKnowledgeDocumentCommand(lease, chunks, target, enhanceNote), ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ConcurrencyConflictException)
        {
            return false;
        }
        catch (Exception ex)
        {
            // 领域/业务异常自带可读中文文案（如分块数值非法、文档无可索引文本），
            // 直接透出到文档 LastError，运维在列表里就能定位；其余一律收敛为通用文案，避免泄露内部细节。
            var message = ex is ServiceException or DomainException
                ? ex.Message
                : "知识文档索引失败，请检查文件、模型或向量存储";
            await mediator.Send(new FailAiKnowledgeDocumentCommand(lease, message), ct);
            Log.IndexFailed(logger, lease.DocumentId, lease.Generation, ex);
            return false;
        }
    }

    /// <summary>
    /// 索引期关键词/问题增强：端口缺失、总开关关闭或预算为 0 时直接跳过；
    /// 端口实现异常不得击穿索引，统一降级为空并写文档注记。
    /// </summary>
    private async Task<AiKnowledgeChunkEnhanceResult?> EnhanceChunksAsync(long documentId, long ownerId,
        string[] texts, AiRagOptions options, CancellationToken ct)
    {
        if (chunkEnhancer is null || texts.Length == 0
            || (!options.AutoKeywords && !options.AutoQuestions))
        {
            return null;
        }
        var budget = Math.Clamp(options.MaxEnhanceBlocksPerDocument, 0, texts.Length);
        if (budget == 0)
        {
            return null;
        }

        try
        {
            var result = await chunkEnhancer.EnhanceAsync(
                new AiKnowledgeChunkEnhanceRequest(texts, ownerId, budget), ct);
            if (!string.IsNullOrWhiteSpace(result.Note))
            {
                Log.EnhancementNote(logger, documentId, result.Note);
            }
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.EnhancementFailed(logger, ex);
            return new AiKnowledgeChunkEnhanceResult(
                Array.Empty<AiKnowledgeChunkEnhancement>(), "分块增强异常，已跳过（索引继续）");
        }
    }

    private static string? CombineNotes(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first))
        {
            return string.IsNullOrWhiteSpace(second) ? null : second;
        }
        return string.IsNullOrWhiteSpace(second) ? first : $"{first}；{second}";
    }

    /// <summary>
    /// 按批次把文本向量化并校验数量/维度。
    /// <para>
    /// 先查 <see cref="IEmbeddingCache"/>，命中且维度一致的直接复用，只把未命中的送去 embedding，
    /// 成功后回填缓存。缓存读取异常按未命中处理、写入异常只告警，都不影响索引结果；
    /// embedding 本身的返回校验保持原有语义（不一致即 <see cref="ServiceException"/>）。
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedTextsAsync(AiModelCatalogItem model,
        string modelKey, string[] texts, int batchSize, CancellationToken ct)
    {
        var dimension = model.Dimension!.Value;
        var vectors = new ReadOnlyMemory<float>[texts.Length];
        var pending = new List<int>(texts.Length);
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
                // 维度不符的缓存项一律作废（更换 embedding 模型后旧向量不可复用）。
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
        for (var offset = 0; offset < pending.Count; offset += batchSize)
        {
            var batchIndexes = pending.Skip(offset).Take(batchSize).ToArray();
            var batch = batchIndexes.Select(index => texts[index]).ToArray();
            var embedded = await embeddingClient.EmbedAsync(modelKey, batch, ct);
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "知识文档索引失败：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexFailed(ILogger logger, long documentId, int generation, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 读取失败，已按未命中处理")]
        public static partial void EmbeddingCacheReadFailed(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 写入失败，不影响本次索引")]
        public static partial void EmbeddingCacheWriteFailed(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "知识文档有 {Count} 页未能识别文字（documentId={DocumentId}，{Note}），已按可用内容建索引")]
        public static partial void PagesUnreadable(ILogger logger, long documentId, int count, string? note);

        [LoggerMessage(Level = LogLevel.Debug, Message = "分块增强注记：documentId={DocumentId}，{Note}")]
        public static partial void EnhancementNote(ILogger logger, long documentId, string? note);

        [LoggerMessage(Level = LogLevel.Warning, Message = "分块关键词/问题增强异常，已跳过分块增强")]
        public static partial void EnhancementFailed(ILogger logger, Exception exception);
    }
}
