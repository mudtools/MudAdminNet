using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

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
using MudAdmin.SharedKernel.Serialization;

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
    IAiKnowledgeChunkEnhancer? chunkEnhancer = null,
    IAiMetadataExtractor? metadataExtractor = null)
{
    /// <summary>增强识别的整页渲染 DPI（Standard 用 <see cref="AiAttachmentOptions.PdfRenderDpi"/>）。</summary>
    private const int ThoroughRenderDpi = 300;

    /// <summary>增强识别的 OCR 页数上限（仍需不超过 <see cref="AiRagOptions.MaxPdfPages"/>）。</summary>
    private const int ThoroughMaxOcrPages = 300;

    /// <summary>增强识别的 OCR 时长预算（秒）。</summary>
    private const int ThoroughOcrBudgetSeconds = 300;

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
                         ?? throw new ServiceException(
                             "知识文档原文件不存在（请检查执行端与 Api 的 Oss:RootPath 是否指向同一存储目录，或改用 S3）");
            var limits = ragOptions.Value;
            if (stored.Content.Length > limits.MaxDocumentBytes || stored.Content.Length == 0)
            {
                throw new ServiceException("知识文档为空或超过索引大小上限");
            }
            var batchSize = Math.Clamp(limits.IndexBatchSize, 1, 100);
            // FR-E1：内容 + 分块/增强配置一致时复用上一代分段，跳过解析与 LLM 增强，仅重做 embedding。
            var digest = ComputeIndexDigest(stored.Content, knowledge, document.OcrMode, limits);
            if (string.Equals(document.IndexDigest, digest, StringComparison.Ordinal)
                && document.IndexGeneration > 1)
            {
                var reusable = await repository.ListReusableChunksAsync(document.Id,
                    document.IndexGeneration - 1, ct);
                if (reusable.Count > 0)
                {
                    return await ReuseChunksAsync(lease, document, knowledge, model, reusable, digest, batchSize, ct);
                }
            }
            var extracted = await textExtractor.ExtractAsync(stored.Content, lease.FileName,
                BuildExtractionLimits(limits, document.OcrMode), ct);
            // 判据只保留“无可用文本”与“被字符上限截断”：部分页不可读不再伪失败——
            // 有可读页就照常索引（否则扫描件中夹一张转曲页会让整篇白跑），不可读页仅记告警
            if (!extracted.Success)
            {
                throw new ServiceException(AppendOcrGuidance(
                    extracted.Error ?? "知识文档无法抽取有效文本", extracted.OcrFailureKind));
            }
            // 截断不落索引：只索引前半篇会让引用悄悄缺失后半部分，必须按“长度受限”明确失败，
            // 并给出可操作出口（拆分文档或调大 Ai:Rag:MaxDocumentChars）。
            if (extracted.Truncated)
            {
                throw new ServiceException(
                    $"文档超过知识库索引字符上限（{limits.MaxDocumentChars} 字符），请拆分文档后重新上传，" +
                    "或通过环境变量 Ai__Rag__MaxDocumentChars 调大上限后重新索引");
            }
            if (extracted.UnreadablePages.Count > 0)
            {
                Log.PagesUnreadable(logger, lease.DocumentId, extracted.UnreadablePages.Count, extracted.Note);
            }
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

            var textChunks = chunker.ChunkForIndex(extracted.Sections, extracted.Text, sentenceVectors, sizing,
                knowledge.ChunkingPreset, knowledge.ChunkOverlapPercent);
            var texts = textChunks.Select(chunk => chunk.Text).ToArray();
            // 文档元数据抽取：仅当库级 schema 已声明时执行；失败只留空并注记，不阻断索引。
            var metadata = await ExtractMetadataAsync(lease.DocumentId, document.OwnerId,
                knowledge.MetadataSchemaJson, extracted.Text, ct);
            // 关键词/问题增强在 embedding 之前完成：字段只进关键词通道，向量仍只对正文生成。
            var enhancement = await EnhanceChunksAsync(lease.DocumentId, document.OwnerId, texts, limits,
                knowledge.AutoQuestions, ct);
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
            var enhanceNote = CombineNotes(extracted.Note, CombineNotes(enhancement?.Note, metadata?.Note));
            var diagnostics = AiKnowledgeExtractionDiagnostics.FromPages(extracted.OcrPages,
                extracted.UnreadablePages);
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
                    new CompleteAiKnowledgeDocumentCommand(lease, chunks, target, enhanceNote,
                        metadata?.FieldsJson, digest, diagnostics), ct);
            }
            await mediator.Send(
                new PrepareExternalAiKnowledgeDocumentCommand(lease, chunks, target, enhanceNote,
                    metadata?.FieldsJson, digest, diagnostics), ct);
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
            // 连接断开、命令超时、死锁等基础设施瞬态故障不是文档本身的问题：
            // 若直接写成失败，会把一次连接抖动升级为“永久失败”，需要人工重跑。
            // 保留 Processing，让租约到期后由下一轮自动重试；耗尽 MaxIndexAttempts 后再由 Claim 兜底置失败。
            if (IsTransientInfrastructureFailure(ex))
            {
                Log.IndexTransientFailure(logger, lease.DocumentId, lease.Generation, ex);
                return false;
            }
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
    /// digest 命中：复用上一代分段（正文/关键词/问题/父块/坐标），只重算 embedding 并发布新目标。
    /// </summary>
    private async Task<bool> ReuseChunksAsync(AiKnowledgeIndexLease lease, AiKnowledgeDocument document,
        AiKnowledgeRow knowledge, AiModelCatalogItem model, IReadOnlyList<AiKnowledgeReusableChunk> reusable,
        string digest, int batchSize, CancellationToken ct)
    {
        // IndexAsync 已校验维度有效；此处显式落地非空局部量，供后续复用而不重复解包可空值。
        var dimension = model.Dimension ?? throw new ServiceException("Embedding 模型维度无效");
        var vectors = await EmbedTextsAsync(model, knowledge.EmbeddingModelKey,
            reusable.Select(chunk => chunk.Content).ToArray(), batchSize, ct);
        var chunks = reusable.Select((chunk, index) => new AiKnowledgeIndexChunk(chunk.ChunkNo, chunk.Content,
            chunk.TokenCount, vectors[index], chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page,
            chunk.ParentContent, chunk.PrefixText, chunk.Keywords, chunk.Questions)).ToArray();
        var collection = $"{vectorOptions.Value.CollectionPrefix.TrimEnd('_')}_knowledge_{knowledge.Id}";
        var target = new AiVectorTargetSnapshot(idGenerator.NextId(), knowledge.Id, lease.DocumentId,
            lease.Generation, lease.Attempts, vectorOptions.Value.Provider, collection,
            dimension, knowledge.EmbeddingModelKey);
        Log.ChunksReused(logger, lease.DocumentId, chunks.Length);
        if (string.Equals(target.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase))
        {
            var maxChunks = vectorOptions.Value.BuiltInMaxChunks;
            if (maxChunks > 0 && chunks.Length > maxChunks)
            {
                throw new ServiceException(
                    $"内置向量存储仅支持不超过 {maxChunks} 分段的知识库（当前 {chunks.Length}），" +
                    "请切换 PgVector/Qdrant 或拆分知识库");
            }
            return await mediator.Send(new CompleteAiKnowledgeDocumentCommand(lease, chunks, target,
                document.EnhanceNote, document.MetaFieldsJson, digest,
                AiKnowledgeExtractionDiagnostics.FromDocument(document)), ct);
        }
        await mediator.Send(new PrepareExternalAiKnowledgeDocumentCommand(lease, chunks, target,
            document.EnhanceNote, document.MetaFieldsJson, digest,
            AiKnowledgeExtractionDiagnostics.FromDocument(document)), ct);
        return true;
    }

    /// <summary>
    /// 按文档 OCR 模式解析抽取预算（FR-OCR-7）：Thorough 用更高 DPI、更多页数与更长时长，
    /// 页数不超过 PDF 解析页数上限（没有第 N 页的识别是无意义成本）。
    /// </summary>
    private static DocumentExtractionLimits BuildExtractionLimits(AiRagOptions limits, string? ocrMode)
    {
        if (ocrMode != AiKnowledgeOcrMode.Thorough)
        {
            return new DocumentExtractionLimits(limits.MaxDocumentChars, limits.MaxPdfPages,
                MaxOcrPages: limits.PdfOcrMaxPages,
                OcrBudgetSeconds: limits.PdfOcrBudgetSeconds);
        }
        return new DocumentExtractionLimits(limits.MaxDocumentChars, limits.MaxPdfPages,
            MaxOcrPages: Math.Min(limits.MaxPdfPages, ThoroughMaxOcrPages),
            OcrBudgetSeconds: ThoroughOcrBudgetSeconds,
            RenderDpi: ThoroughRenderDpi);
    }

    /// <summary>
    /// 知识库侧的可操作指引：增强识别只对“识别了但没出字/预算不够”有效，
    /// 引擎不可用时直接提示检查执行端模型加载，避免用户白点重跑。
    /// </summary>
    private static string AppendOcrGuidance(string message, DocumentOcrFailureKind failureKind) => failureKind switch
    {
        DocumentOcrFailureKind.NoTextFound or DocumentOcrFailureKind.BudgetExhausted
            => $"{message}；可在文档列表使用「增强识别重跑」再试",
        DocumentOcrFailureKind.EngineUnavailable
            => $"{message}；请确认执行端已加载 OCR 模型后再重跑",
        _ => message
    };

    /// <summary>
    /// 计算索引 digest：文件内容 + 分块配置 + 策略/预设 + 增强开关 + 元数据 schema + OCR 模式。
    /// 任一配置变化都会改变 digest，从而不复用旧分段（换 Embedding 模型或升级增强识别也视为变化）。
    /// </summary>
    private static string ComputeIndexDigest(ReadOnlySpan<byte> content, AiKnowledgeRow knowledge, string ocrMode,
        AiRagOptions rag)
    {
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(knowledge.ChunkTargetChars,
            knowledge.ChunkOverlapChars, rag.ChunkTargetChars, rag.ChunkOverlapChars);
        var config = JsonSerializer.Serialize(new
        {
            knowledge.EmbeddingModelKey,
            TargetChars = targetChars,
            OverlapChars = overlapChars,
            knowledge.ChunkingPreset,
            knowledge.ChunkOverlapPercent,
            rag.ChunkingStrategy,
            rag.ParentChildEnabled,
            rag.ParentChunkTargetChars,
            rag.AutoKeywords,
            AutoQuestions = knowledge.AutoQuestions ?? rag.AutoQuestions,
            rag.ChunkTokenizerModel,
            knowledge.MetadataSchemaJson,
            OcrMode = AiKnowledgeOcrMode.Normalize(ocrMode),
        }, JsonDefaults.Web);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(content);
        hash.AppendData(Encoding.UTF8.GetBytes(config));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// 索引期关键词/问题增强：端口缺失、总开关关闭或预算为 0 时直接跳过；
    /// 端口实现异常不得击穿索引，统一降级为空并写文档注记。
    /// </summary>
    private async Task<AiKnowledgeChunkEnhanceResult?> EnhanceChunksAsync(long documentId, long ownerId,
        string[] texts, AiRagOptions options, bool? autoQuestionsOverride, CancellationToken ct)
    {
        var autoQuestions = autoQuestionsOverride ?? options.AutoQuestions;
        if (chunkEnhancer is null || texts.Length == 0
            || (!options.AutoKeywords && !autoQuestions))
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
                new AiKnowledgeChunkEnhanceRequest(texts, ownerId, budget, autoQuestions), ct);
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

    /// <summary>
    /// 文档元数据抽取：库级 schema 为空、抽取器未注册或内容为空时跳过；
    /// 抽取器异常不得击穿索引，降级为空对象 + 注记。
    /// </summary>
    private async Task<AiMetadataExtractionResult?> ExtractMetadataAsync(long documentId, long ownerId,
        string? metadataSchemaJson, string content, CancellationToken ct)
    {
        var schema = AiKnowledgeMetadataSchema.Parse(metadataSchemaJson);
        if (schema.Count == 0 || string.IsNullOrWhiteSpace(content))
        {
            return null;
        }
        if (metadataExtractor is null)
        {
            return new AiMetadataExtractionResult(null, "元数据抽取器未注册，已跳过文档元数据抽取");
        }

        try
        {
            var result = await metadataExtractor.ExtractAsync(
                new AiMetadataExtractionRequest(schema, content, ownerId), ct);
            if (!string.IsNullOrWhiteSpace(result.Note))
            {
                Log.MetadataNote(logger, documentId, result.Note);
            }
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.MetadataFailed(logger, documentId, ex);
            return new AiMetadataExtractionResult(null, "文档元数据抽取异常，已跳过（索引继续）");
        }
    }

    /// <summary>
    /// 识别数据库/网络类瞬态基础设施故障（连接断开、命令超时、死锁）。
    /// 模块不允许引用具体数据库驱动，只能沿异常链按类型名与消息关键字判断；
    /// 这类故障重试即可恢复，不应把文档写成永久失败。
    /// </summary>
    private static bool IsTransientInfrastructureFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException)
            {
                return true;
            }
            var message = current.Message;
            if (message.Contains("Connection must be Open", StringComparison.OrdinalIgnoreCase)
                || message.Contains("current state is Broken", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Lost connection", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Connection reset", StringComparison.OrdinalIgnoreCase)
                || message.Contains("connection is not open", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Deadlock", StringComparison.OrdinalIgnoreCase)
                || message.Contains("lock wait timeout", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Command Timeout", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Timeout expired", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            // 驱动异常仅在消息确实指向连接/超时/断连时按瞬态处理，避免把约束冲突等确定性错误当可重试。
            var typeName = current.GetType().FullName;
            if (typeName is not null
                && (typeName.StartsWith("MySqlConnector.", StringComparison.Ordinal)
                    || typeName.StartsWith("MySql.Data.", StringComparison.Ordinal)
                    || typeName.StartsWith("Npgsql.", StringComparison.Ordinal)
                    || typeName.StartsWith("Microsoft.Data.SqlClient.", StringComparison.Ordinal))
                && (message.Contains("connection", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("timeout", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("broken", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("reset", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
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

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档索引遇到瞬态基础设施故障，保留租约等待自动重试：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexTransientFailure(ILogger logger, long documentId, int generation,
            Exception exception);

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

        [LoggerMessage(Level = LogLevel.Debug, Message = "文档元数据抽取注记：documentId={DocumentId}，{Note}")]
        public static partial void MetadataNote(ILogger logger, long documentId, string? note);

        [LoggerMessage(Level = LogLevel.Warning, Message = "文档元数据抽取失败：documentId={DocumentId}")]
        public static partial void MetadataFailed(ILogger logger, long documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "索引 digest 命中，复用上一代分段：documentId={DocumentId}，chunks={ChunkCount}")]
        public static partial void ChunksReused(ILogger logger, long documentId, int chunkCount);
    }
}
