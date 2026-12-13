using System.Security.Cryptography;
using System.Text.Json;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Mediator;

using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

using MudAdmin.Modules.AiKnowledge.Application.Commands;
namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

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
    IAiMetadataExtractor? metadataExtractor = null,
    IMessageService? messages = null,
    IAiKnowledgeVisionTranscriber? visionTranscriber = null,
    IDocumentPageRenderer? pageRenderer = null)
{
    /// <summary>
    /// 基础档的整页渲染 DPI：与 <see cref="AiAttachmentOptions.PdfRenderDpi"/> 默认值一致
    /// （索引端不持有附件配置，只能取同一默认，避免同一篇文档在附件路径与索引路径渲染出不同分辨率）。
    /// </summary>
    private const int BasicRenderDpi = 150;

    /// <summary>增强档的整页渲染 DPI。</summary>
    private const int EnhancedRenderDpi = 300;

    /// <summary>视觉转录的整页渲染 DPI（与 OCR 口径一致，兼顾识别质量与图像 token 成本）。</summary>
    private const int VisionRenderDpi = 150;

    /// <summary>增强档的 OCR 页数上限（仍需不超过 <see cref="AiRagOptions.MaxPdfPages"/>）。</summary>
    private const int EnhancedMaxOcrPages = 300;

    /// <summary>增强档的 OCR 时长预算（秒）。</summary>
    private const int EnhancedOcrBudgetSeconds = 300;

    /// <summary>
    /// 分块内核版本：分块算法或参数口径变更时递增，让旧 digest 失效并强制重算分段。
    /// </summary>
    private const int ChunkKernelVersion = 3;

    /// <summary>父子隐藏父行模型版本：父行结构 / ParentKey 口径变更时递增（PRD D11）。</summary>
    private const int HiddenParentModelVersion = 1;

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
            // 抢占失败有两种可能：别的执行端正持有租约（正常，不告警），
            // 或重试次数已耗尽被 Claim 兜底置为失败（必须告警，否则文档静默停在 Failed）。
            var exhausted = await repository.GetDocumentAsync(documentId, ct);
            if (exhausted is { Status: AiKnowledgeDocumentStatus.Failed })
            {
                await NotifyIndexFailureAsync(exhausted, knowledge,
                    exhausted.LastError ?? "索引已达到最大重试次数", ct);
            }

            return false;
        }
        // 失败分类由抽取结果给出；成功路径下为 None（成功索引不清空旧值，改由完成命令的诊断写入）。
        var ocrFailureKind = DocumentOcrFailureKind.None;
        try
        {
            // 阶段边界权重来自配置（代码默认 15/25/55/5），索引器与仓储共用同一折算，保证百分比一致。
            var plan = AiKnowledgeIndexProgress.CreatePlan(
                ragOptions.Value.IndexProgressParseWeight, ragOptions.Value.IndexProgressChunkWeight,
                ragOptions.Value.IndexProgressEmbedWeight, ragOptions.Value.IndexProgressSyncWeight);
            await ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageParsing, 0, ct);
            await CheckCancelAsync(lease, ct);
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
                    return await ReuseChunksAsync(lease, document, knowledge, model, reusable, digest, batchSize,
                        plan, ct);
                }
            }
            var extracted = await textExtractor.ExtractAsync(stored.Content, lease.FileName,
                BuildExtractionLimits(limits, document.OcrMode), ct);
            // 判据只保留“无可用文本”与“被字符上限截断”：部分页不可读不再伪失败——
            // 有可读页就照常索引（否则扫描件中夹一张转曲页会让整篇白跑），不可读页仅记告警
            if (!extracted.Success)
            {
                ocrFailureKind = extracted.OcrFailureKind;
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
            // 抽取诊断（docs/需求说明-06-AI知识库.md §5.10）：一条 Info 摘要，不新增数据库列。
            // 诊断是“为什么这篇文档结构差”的唯一现场，缺了就只能靠猜。
            if (extracted.Diagnostics is { } pipeline)
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    var degradedReasons = string.Join(',', pipeline.DegradedReasons);
                    Log.ExtractionDiagnostics(logger, lease.DocumentId, pipeline.PipelineVersion,
                        pipeline.OcrModel, pipeline.OcrProfileDigest, pipeline.StructurePages, pipeline.TableCount,
                        pipeline.FigureCount, pipeline.SealCount, pipeline.OrientationPages,
                        pipeline.UnwarpPages, pipeline.OcrAverageConfidence, pipeline.LowConfidenceLines,
                        degradedReasons);
                }
            }
            // Vision 档：不可读页在分段前补齐转录文本；任何失败都降级为保留不可读诊断。
            extracted = await ApplyVisionTranscriptionAsync(lease, document, knowledge, stored.Content, extracted,
                limits, ct);
            if (extracted.UnreadablePages.Count > 0)
            {
                Log.PagesUnreadable(logger, lease.DocumentId, extracted.UnreadablePages.Count, extracted.Note);
            }
            await ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageChunking, plan.ParseEnd, ct);
            await CheckCancelAsync(lease, ct);
            // 知识库级数值覆盖；未配置时两个字段均为 null，等价于全用全局值。
            var sizing = new ChunkSizingOverride(knowledge.ChunkTargetChars, knowledge.ChunkOverlapChars);
            IReadOnlyList<SentenceVector>? sentenceVectors = null;
            if (chunker.RequiresSentenceEmbeddings)
            {
                // 语义分块：先对句子取向量（用于断点判定），再交给策略分组；
                // 代价是句子与块各 embedding 一次，仅在该策略显式开启时发生。
                var sentences = chunker.SplitSentences(extracted.Text, sizing);
                var sentenceEmbeddings = await EmbedTextsAsync(model, knowledge.EmbeddingModelKey,
                    sentences.Select(sentence => sentence.Text).ToArray(), batchSize,
                    // 句子向量阶段只做批边界取消检查：进度条停留在「分段中」，避免百分比反复回退。
                    (_, _, token) => CheckCancelAsync(lease, token), ct);
                sentenceVectors = sentences
                    .Select((sentence, index) => new SentenceVector(sentence, sentenceEmbeddings[index]))
                    .ToArray();
            }

            // 分块阶段的文档级注记（presentation 单页密度、qa 无效行）由分块器收集，不阻断索引。
            var chunkNotes = new List<string>();
            var qaPreset = string.Equals(knowledge.ChunkingPreset, AiKnowledgeChunkingPresets.Qa,
                StringComparison.OrdinalIgnoreCase);
            // 父子分块生效值：库级覆盖优先，null 时取全局开关；隐藏父行随分段一起物化。
            var parentChild = knowledge.ParentChild ?? ragOptions.Value.ParentChildEnabled;
            var textChunks = chunker.ChunkForIndex(extracted.Sections, extracted.Text, sentenceVectors, sizing,
                knowledge.ChunkingPreset, knowledge.ChunkOverlapPercent, chunkNotes, lease.FileName,
                parentChild, knowledge.Id, lease.DocumentId, knowledge.TableRowsPerChunk);
            // 隐藏父行不参与 embedding、增强与候选：只保留可见子块参与向量化与关键词通道。
            var visibleChunks = textChunks.Where(chunk => chunk.IsVisible).ToArray();
            // 空正文占位块（BUG-01）的增强输入回退到关键词/描述：直接对空串调 LLM 增强没有意义。
            var enhanceInput = visibleChunks
                .Select(chunk => AiChunkVectorText.Resolve(chunk.Text, chunk.Keywords))
                .ToArray();
            // 容量护栏必须在任何模型调用之前生效：超限后才失败等于让用户白付解析与 embedding 的成本。
            EnsureBuiltInCapacity(textChunks.Count);
            await ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageChunking, plan.ChunkEnd, ct);
            await CheckCancelAsync(lease, ct);
            var oversizeNote = BuildOversizeNote(lease.DocumentId, enhanceInput);
            // 文档元数据抽取：仅当库级 schema 已声明时执行；失败只留空并注记，不阻断索引。
            var metadata = await ExtractMetadataAsync(lease.DocumentId, document.OwnerId,
                knowledge.MetadataSchemaJson, extracted.Text, ct);
            // 关键词/问题/摘要增强在 embedding 之前完成：关键词只进关键词通道，摘要还会前置进向量拼接（PRD-25 §4.2.3）。
            // qa 预设的真实问题已在 questions 列，再生成假设问题只会稀释关键词通道，故强制关闭。
            var enhancement = await EnhanceChunksAsync(lease.DocumentId, document.OwnerId, enhanceInput, limits,
                qaPreset ? false : knowledge.AutoQuestions, limits.AutoSummary, ct);
            // 送排文本 = 摘要 + 换行 + 正文（正文为空时仍为「摘要 + 关键词」回退）。摘要必须在增强之后才能确定，
            // 所以向量文本不能提前算好，否则「摘要进向量」会退化成只对正文生效。
            var visibleTexts = new string[visibleChunks.Length];
            for (var index = 0; index < visibleChunks.Length; index++)
            {
                var summary = enhancement?.Items is { } items && index < items.Count
                    ? items[index].Summary
                    : null;
                visibleTexts[index] = AiChunkVectorText.Resolve(visibleChunks[index].Text,
                    visibleChunks[index].Keywords, summary);
            }

            var vectors = await ApplyFileNameWeightAsync(model, knowledge.EmbeddingModelKey, lease.FileName,
                await EmbedTextsAsync(model, knowledge.EmbeddingModelKey, visibleTexts, batchSize,
                    (done, total, token) => ReportEmbeddingProgressAsync(lease, plan, done, total, token), ct),
                batchSize, ct);
            var chunks = new AiKnowledgeIndexChunk[textChunks.Count];
            var visibleIndex = 0;
            for (var index = 0; index < textChunks.Count; index++)
            {
                var chunk = textChunks[index];
                var enriched = default(AiKnowledgeChunkEnhancement);
                var vector = ReadOnlyMemory<float>.Empty;
                var tokenCount = 0;
                if (chunk.IsVisible)
                {
                    enriched = enhancement?.Items is { } items && visibleIndex < items.Count
                        ? items[visibleIndex]
                        : null;
                    vector = vectors[visibleIndex];
                    tokenCount = TokenCounter.Count(limits.ChunkTokenizerModel, chunk.Text);
                    visibleIndex++;
                }
                chunks[index] = new AiKnowledgeIndexChunk(index + 1, chunk.Text, tokenCount, vector,
                    chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page, chunk.Top, chunk.Left,
                    chunk.ParentKey, chunk.IsVisible, chunk.PrefixText,
                    // 摘要同样进关键词通道（PRD-25 §4.2.3）：整句保留，与区域描述同口径。
                    MergeKeywords(MergeKeywords(chunk.Keywords, enriched?.Summary), enriched?.Keywords),
                    chunk.Questions ?? enriched?.Questions, SemanticSourceOf(chunk), chunk.SemanticDescription,
                    enriched?.Summary);
            }
            var enhanceNote = CombineNotes(extracted.Note,
                CombineNotes(oversizeNote, CombineNotes(
                    chunkNotes.Count == 0 ? null : string.Join("；", chunkNotes),
                    CombineNotes(enhancement?.Note, metadata?.Note))));
            var diagnostics = AiKnowledgeExtractionDiagnostics.FromPages(extracted.OcrPages,
                extracted.UnreadablePages, extracted.OcrFailureKind, extracted.Diagnostics);
            // 发布前最后一次取消检查：嵌入可能耗时数分钟，期间到达的取消不应再落一版结果。
            await CheckCancelAsync(lease, ct);
            var collection = $"{vectorOptions.Value.CollectionPrefix.TrimEnd('_')}_knowledge_{knowledge.Id}";
            var target = new AiVectorTargetSnapshot(idGenerator.NextId(), knowledge.Id, lease.DocumentId,
                lease.Generation, lease.Attempts, vectorOptions.Value.Provider, collection,
                model.Dimension.Value, knowledge.EmbeddingModelKey);
            if (string.Equals(target.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase))
            {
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
        catch (IndexCanceledException)
        {
            // 用户主动取消：收口为 Cancelled（释放租约），不发失败通知，也不保留 Processing 等重试。
            await FinalizeCancelAsync(lease, ct);
            return false;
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
            await mediator.Send(new FailAiKnowledgeDocumentCommand(lease, message, ocrFailureKind), ct);
            Log.IndexFailed(logger, lease.DocumentId, lease.Generation, ex);
            await NotifyIndexFailureAsync(document, knowledge, message, ct);
            return false;
        }
    }

    /// <summary>
    /// 索引终态失败时给知识库负责人发站内信（落消息盒子 + 跨节点推送）。
    /// <para>
    /// 只在"文档已确定失败"时发送：瞬态基础设施故障保留 Processing 由下一轮重试，不能打扰用户。
    /// 通知自身失败不得影响索引结果，故整体吞异常并记日志。
    /// </para>
    /// </summary>
    private async Task NotifyIndexFailureAsync(AiKnowledgeDocument document, AiKnowledgeRow knowledge, string reason,
        CancellationToken ct)
    {
        if (messages is null || knowledge.OwnerId <= 0)
        {
            return;
        }

        var payload = PushPayload.Of(PushType.Message, PushSource.Llm,
            $"知识库「{knowledge.Name}」中的文档「{document.FileName}」索引失败：{reason}", null,
            $"/ai-knowledge/workspace?knowledgeId={knowledge.Id}");
        try
        {
            await messages.PublishMessageAsync([knowledge.OwnerId], payload, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.NotifyFailed(logger, ex, document.Id, knowledge.OwnerId);
        }
    }

    /// <summary>
    /// digest 命中：复用上一代分段（正文/关键词/问题/父块/坐标），只重算 embedding 并发布新目标。
    /// </summary>
    private async Task<bool> ReuseChunksAsync(AiKnowledgeIndexLease lease, AiKnowledgeDocument document,
        AiKnowledgeRow knowledge, AiModelCatalogItem model, IReadOnlyList<AiKnowledgeReusableChunk> reusable,
        string digest, int batchSize, AiKnowledgeIndexProgress.Plan plan, CancellationToken ct)
    {
        // IndexAsync 已校验维度有效；此处显式落地非空局部量，供后续复用而不重复解包可空值。
        var dimension = model.Dimension ?? throw new ServiceException("Embedding 模型维度无效");
        EnsureBuiltInCapacity(reusable.Count);
        // 复用跳过解析与分段，直接进入向量化阶段（进度从分块结束点起算）。
        await ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageEmbedding, plan.ChunkEnd, ct);
        await CheckCancelAsync(lease, ct);
        var vectors = await ApplyFileNameWeightAsync(model, knowledge.EmbeddingModelKey, lease.FileName,
            await EmbedTextsAsync(model, knowledge.EmbeddingModelKey,
                reusable.Where(chunk => chunk.IsVisible)
                    .Select(chunk => AiChunkVectorText.Resolve(chunk.Content, chunk.Keywords, chunk.Summary))
                    .ToArray(), batchSize,
                (done, total, token) => ReportEmbeddingProgressAsync(lease, plan, done, total, token), ct),
            batchSize, ct);
        var chunks = new AiKnowledgeIndexChunk[reusable.Count];
        var visibleIndex = 0;
        for (var index = 0; index < reusable.Count; index++)
        {
            var chunk = reusable[index];
            // 隐藏父行复用时不重新 embedding，保留空向量与 ParentKey 提升关系。
            var vector = chunk.IsVisible ? vectors[visibleIndex++] : ReadOnlyMemory<float>.Empty;
            chunks[index] = new AiKnowledgeIndexChunk(chunk.ChunkNo, chunk.Content, chunk.TokenCount, vector,
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page, chunk.Top, chunk.Left,
                chunk.ParentKey, chunk.IsVisible, chunk.PrefixText, chunk.Keywords, chunk.Questions,
                chunk.SemanticSource, chunk.SemanticDescription, chunk.Summary);
        }
        await CheckCancelAsync(lease, ct);
        var collection = $"{vectorOptions.Value.CollectionPrefix.TrimEnd('_')}_knowledge_{knowledge.Id}";
        var target = new AiVectorTargetSnapshot(idGenerator.NextId(), knowledge.Id, lease.DocumentId,
            lease.Generation, lease.Attempts, vectorOptions.Value.Provider, collection,
            dimension, knowledge.EmbeddingModelKey);
        Log.ChunksReused(logger, lease.DocumentId, chunks.Length);
        if (string.Equals(target.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase))
        {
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
    /// BuiltIn（进程内余弦兜底）的分段数硬护栏。
    /// <para>
    /// 必须在解析之后的<b>首个模型调用之前</b>生效：超限是分块数决定的可预知事实，
    /// 等 embedding 跑完才失败等于让用户白付全部模型成本。
    /// </para>
    /// </summary>
    private void EnsureBuiltInCapacity(int chunkCount)
    {
        if (!string.Equals(vectorOptions.Value.Provider, AiVectorStoreOptions.BuiltIn,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        var maxChunks = vectorOptions.Value.BuiltInMaxChunks;
        if (maxChunks > 0 && chunkCount > maxChunks)
        {
            // 文案必须点出实际 provider：运维只看到报错时才能立刻判断是切外部向量库还是拆库，
            // 只写“内置”会让人误以为 Provider 配错了（BUG-02）。
            throw new ServiceException(
                $"当前向量存储「{vectorOptions.Value.Provider}」仅支持不超过 {maxChunks} 分段的知识库" +
                $"（本库将产出 {chunkCount} 段），请切换 PgVector/Qdrant 或拆分知识库");
        }
    }

    /// <summary>
    /// 超大块软护栏：<c>one</c> 预设与“全文不超过目标块”短路会静默产出整篇单块，
    /// 问题要到 embedding 截断或上下文溢出才暴露。这里只告警 + 写文档注记，不阻断索引。
    /// </summary>
    private string? BuildOversizeNote(long documentId, string[] texts)
    {
        var softLimit = ragOptions.Value.OneChunkSoftLimit;
        if (softLimit <= 0 || texts.Length == 0)
        {
            return null;
        }
        var longest = texts.Max(text => text.Length);
        if (longest <= softLimit)
        {
            return null;
        }
        Log.OversizedChunk(logger, documentId, longest, softLimit);
        return $"存在超大分段（最长 {longest} 字符，超过软上限 {softLimit}），" +
               "建议改用非 one 预设或调小分块目标字符数";
    }

    /// <summary>
    /// 合并分块自带关键词（区域语义描述）与增强器产出的关键词：两者来源不同、互补，
    /// 任一为空都不该把另一路丢掉（列宽截断在 <see cref="AiKnowledgeChunk.Create"/> 内统一处理）。
    /// </summary>
    private static string? MergeKeywords(string? chunkKeywords, string? enhancedKeywords)
    {
        if (string.IsNullOrWhiteSpace(chunkKeywords))
        {
            return string.IsNullOrWhiteSpace(enhancedKeywords) ? null : enhancedKeywords;
        }
        if (string.IsNullOrWhiteSpace(enhancedKeywords))
        {
            return chunkKeywords;
        }
        return $"{chunkKeywords},{enhancedKeywords}";
    }

    /// <summary>
    /// 只有“正文为空、靠区域视觉描述才成立”的占位块才标记语义来源；
    /// 有正文的块即使带描述也照常按原文处理，避免把机器描述混进可引用口径。
    /// </summary>
    private static string? SemanticSourceOf(TextChunk chunk)
        => string.IsNullOrWhiteSpace(chunk.Text) && !string.IsNullOrWhiteSpace(chunk.SemanticDescription)
            ? AiKnowledgeChunk.SemanticSourceRegionDescription
            : null;

    /// <summary>
    /// 按文档解析档位解析抽取预算：<see cref="AiKnowledgeOcrMode.Basic"/> 跟随全局 OCR 页数/时长；
    /// <see cref="AiKnowledgeOcrMode.Enhanced"/> 与 <see cref="AiKnowledgeOcrMode.Vision"/> 用更高 DPI、
    /// 更多页数与更长时长（Vision 先按增强档完成本地识别，再对剩余不可读页做视觉转录），
    /// 页数不超过 PDF 解析页数上限（没有第 N 页的识别是无意义成本）。
    /// <para>
    /// 体积/页数/DPI 是“档位策略”，留在本类；<b>版面/方向/展平/印章开关与 OCR 模型规格</b>
    /// 一律经 <see cref="DocumentExtractionLimitsFactory"/> 附加，与附件路径同一份口径 ——
    /// 否则改开关不会改变 digest，重索引会静默复用旧分段。
    /// </para>
    /// </summary>
    private static DocumentExtractionLimits BuildExtractionLimits(AiRagOptions limits, string? ocrMode)
    {
        if (!string.Equals(ocrMode, AiKnowledgeOcrMode.Enhanced, StringComparison.OrdinalIgnoreCase)
            && !AiKnowledgeOcrMode.IsVision(ocrMode))
        {
            return DocumentExtractionLimitsFactory.ForIndex(limits, limits.PdfOcrMaxPages,
                limits.PdfOcrBudgetSeconds, BasicRenderDpi);
        }
        return DocumentExtractionLimitsFactory.ForIndex(limits, Math.Min(limits.MaxPdfPages, EnhancedMaxOcrPages),
            EnhancedOcrBudgetSeconds, EnhancedRenderDpi);
    }

    /// <summary>
    /// Vision 档的视觉转录补录（PRD-20 §4.3.1）：渲染不可读页 → 视觉模型转录 → 追加进正文与结构化片段。
    /// <para>
    /// 任何前置条件不满足（总开关/端口/文件类型）或中途失败（超时/渲染/模型）都只追加注记并保留不可读页，
    /// 不阻断索引；已覆盖的页从 <see cref="DocumentTextResult.UnreadablePages"/> 移除，诊断不再误报。
    /// </para>
    /// </summary>
    private async Task<DocumentTextResult> ApplyVisionTranscriptionAsync(AiKnowledgeIndexLease lease,
        AiKnowledgeDocument document, AiKnowledgeRow knowledge, ReadOnlyMemory<byte> content,
        DocumentTextResult extracted, AiRagOptions limits, CancellationToken ct)
    {
        if (!AiKnowledgeOcrMode.IsVision(document.OcrMode) || extracted.UnreadablePages.Count == 0)
        {
            return extracted;
        }
        if (!limits.VisionTranscriptionEnabled)
        {
            return AddVisionNote(extracted, "视觉转录总开关已关闭，不可读页按增强档保留");
        }
        if (visionTranscriber is null || pageRenderer is null)
        {
            Log.VisionUnavailable(logger, lease.DocumentId, pageRenderer is null ? "页面渲染" : "视觉转录");
            return AddVisionNote(extracted, "执行端未装配视觉转录，已保留不可读页");
        }
        if (!lease.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return AddVisionNote(extracted, "仅 PDF 支持视觉转录，已保留不可读页");
        }
        var pageBudget = Math.Max(limits.VisionMaxPages, 0);
        if (pageBudget == 0)
        {
            return AddVisionNote(extracted, "视觉转录页数上限为 0，已保留不可读页");
        }

        var pages = extracted.UnreadablePages.Take(pageBudget).ToArray();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (limits.VisionBudgetSeconds > 0)
        {
            budget.CancelAfter(TimeSpan.FromSeconds(limits.VisionBudgetSeconds));
        }

        IReadOnlyList<DocumentPageImage> images;
        try
        {
            images = await pageRenderer.RenderAsync(content, pages, VisionRenderDpi, budget.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.VisionTimeout(logger, lease.DocumentId, "页面渲染");
            return AddVisionNote(extracted, "视觉转录页面渲染超出时长预算，已保留不可读页");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.VisionRenderFailed(logger, lease.DocumentId, ex);
            return AddVisionNote(extracted, "视觉转录页面渲染失败，已保留不可读页");
        }
        if (images.Count == 0)
        {
            Log.VisionRenderEmpty(logger, lease.DocumentId);
            return AddVisionNote(extracted, "视觉转录未渲染出可用页面，已保留不可读页");
        }

        AiVisionTranscriptionResult result;
        try
        {
            result = await visionTranscriber.TranscribeAsync(document.OwnerId, knowledge.VisualModelKey,
                lease.FileName, images, budget.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.VisionTimeout(logger, lease.DocumentId, "模型调用");
            return AddVisionNote(extracted, "视觉转录超出时长预算，已按可用内容建索引");
        }
        if (!result.Succeeded)
        {
            Log.VisionFailed(logger, lease.DocumentId, result.FailureReason);
            return AddVisionNote(extracted, result.FailureReason ?? "视觉转录未产出文本，已保留不可读页");
        }

        var transcript = result.Text!.Trim();
        // 必须与抽取器的拼接口径一致（单个换行）：坐标契约要求 Text == string.Join("\n", sections)，
        // 用空行拼接会让视觉页的分段偏移整体错位（BUG-01 下游影响面）。
        var mergedText = string.IsNullOrEmpty(extracted.Text)
            ? transcript
            : $"{extracted.Text}\n{transcript}";
        if (mergedText.Length > limits.MaxDocumentChars)
        {
            Log.VisionOverflow(logger, lease.DocumentId, mergedText.Length, limits.MaxDocumentChars);
            return AddVisionNote(extracted, "视觉转录结果超出索引字符上限，已跳过");
        }

        var coveredPages = images.Select(image => image.Page).ToHashSet();
        var remaining = extracted.UnreadablePages.Where(page => !coveredPages.Contains(page)).ToArray();
        var pageText = string.Join("、", images.Select(image => image.Page));
        var note = remaining.Length == 0
            ? $"第 {pageText} 页由视觉模型转录"
            : $"第 {pageText} 页由视觉模型转录，第 {string.Join("、", remaining)} 页仍不可读";
        Log.VisionTranscribed(logger, lease.DocumentId, images.Count);
        return extracted with
        {
            Text = mergedText,
            // 视觉转录是独立来源：单独成段并标注页码，标题感知分块不会把它混入相邻章节。
            Sections = [.. extracted.Sections, new DocumentSection(transcript, "视觉转录", 1, images[0].Page)],
            UnreadablePages = remaining,
            Note = CombineNotes(extracted.Note, note)
        };
    }

    private static DocumentTextResult AddVisionNote(DocumentTextResult extracted, string note)
        => extracted with { Note = CombineNotes(extracted.Note, note) };

    /// <summary>
    /// 知识库侧的可操作指引：增强档只对“识别了但没出字/预算不够”有效，
    /// 引擎不可用时直接提示检查执行端模型加载，避免用户白点重跑。
    /// </summary>
    private static string AppendOcrGuidance(string message, DocumentOcrFailureKind failureKind) => failureKind switch
    {
        DocumentOcrFailureKind.NoTextFound or DocumentOcrFailureKind.BudgetExhausted
            => $"{message}；可在文档列表把解析档位改为「增强」后重跑",
        DocumentOcrFailureKind.EngineUnavailable
            => $"{message}；请确认执行端已加载 OCR 模型后再重跑",
        _ => message
    };

    /// <summary>
    /// 计算索引 digest：文件内容 + 分块配置 + 策略/预设 + 增强开关 + 元数据 schema + OCR 模式。
    /// 任一配置变化都会改变 digest，从而不复用旧分段（换 Embedding 模型或升级增强识别也视为变化）。
    /// </summary>
    internal static string ComputeIndexDigest(ReadOnlySpan<byte> content, AiKnowledgeRow knowledge, string ocrMode,
        AiRagOptions rag)
    {
        var (targetChars, overlapChars) = AiKnowledgeChunkSizing.Resolve(knowledge.ChunkTargetChars,
            knowledge.ChunkOverlapChars, rag.ChunkTargetChars, rag.ChunkOverlapChars);
        var config = JsonSerializer.Serialize(new
        {
            // 分块内核版本：分块算法或参数口径变更时递增，让旧 digest 失效并强制重算分段。
            // 不加这一维时，改算法不会改变 digest，重索引会静默复用旧分段。
            ChunkKernelVersion,
            HiddenParentModelVersion,
            // 抽取流水线版本：流水线语义变更（坐标口径、区域拆段、单据类型）时递增，旧分段必须重算。
            PipelineVersion = DocumentExtractionPipeline.Version,
            knowledge.EmbeddingModelKey,
            TargetChars = targetChars,
            OverlapChars = overlapChars,
            knowledge.ChunkingPreset,
            knowledge.ChunkOverlapPercent,
            rag.ChunkingStrategy,
            // 库级父子开关优先于全局值；摘要按生效值记录，改开关必须触发重建。
            ParentChildEnabled = knowledge.ParentChild ?? rag.ParentChildEnabled,
            rag.ParentChunkTargetChars,
            // 以下三项同样决定分段边界，必须进摘要：TokenAware 与 Semantic 策略按它们切块。
            rag.ChunkTargetTokens,
            rag.ChunkOverlapTokens,
            rag.SemanticBreakpointPercentile,
            rag.SemanticCrossSectionBreak,
            rag.AutoKeywords,
            // 表格行粒度（PRD-25 §4.2）：决定 table 预设的分段边界，改值必须触发重建。
            knowledge.TableRowsPerChunk,
            // qa 预设强制关闭假设问题生成（真实问题已落 questions 列），摘要按生效值记录。
            AutoQuestions = string.Equals(knowledge.ChunkingPreset, AiKnowledgeChunkingPresets.Qa,
                StringComparison.OrdinalIgnoreCase)
                ? false
                : (knowledge.AutoQuestions ?? rag.AutoQuestions),
            // 摘要进向量拼接与关键词通道，改开关会改变召回行为，必须触发重建（PRD-25 §4.2.3）。
            rag.AutoSummary,
            rag.ChunkTokenizerModel,
            knowledge.MetadataSchemaJson,
            OcrMode = AiKnowledgeOcrMode.Normalize(ocrMode),
            // 文件名加权是索引期向量口径，改 w 必须重建，否则旧向量与新配置不一致。
            FileNameEmbdWeight = rag.FileNameEmbdWeight,
            // Vision 档的转录结果取决于视觉模型与部署开关；非 Vision 档不受二者影响。
            // 抽取生效值：流水线版本 + 模型规格 + 版面/方向/展平/印章开关 + 页数/DPI/时长。
            // 少这一维时，改开关或换模型不会改变 digest，重索引会静默复用旧分段（R11）。
            Extraction = BuildExtractionLimits(rag, ocrMode),
            VisualModelKey = AiKnowledgeOcrMode.IsVision(ocrMode) ? knowledge.VisualModelKey : null,
            VisionTranscriptionEnabled = AiKnowledgeOcrMode.IsVision(ocrMode)
                ? rag.VisionTranscriptionEnabled
                : (bool?)null,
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
        string[] texts, AiRagOptions options, bool? autoQuestionsOverride, bool autoSummary, CancellationToken ct)
    {
        var autoQuestions = autoQuestionsOverride ?? options.AutoQuestions;
        if (chunkEnhancer is null || texts.Length == 0
            || (!options.AutoKeywords && !autoQuestions && !autoSummary))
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
                new AiKnowledgeChunkEnhanceRequest(texts, ownerId, budget, autoQuestions, autoSummary), ct);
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
    /// 写阶段/进度：上报失败不击穿索引（进度只是展示信息），但取消令牌触发时照常上抛。
    /// </summary>
    private async Task ReportProgressAsync(AiKnowledgeIndexLease lease, int stage, int progress,
        CancellationToken ct)
    {
        try
        {
            await repository.ReportIndexProgressAsync(lease.DocumentId, lease.Generation, lease.LeaseUntil, stage,
                progress, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.ProgressReportFailed(logger, lease.DocumentId, ex);
        }
    }

    /// <summary>嵌入阶段按已完成批次折算百分比（起点为分块结束点），并顺带做批边界取消检查。</summary>
    private async Task ReportEmbeddingProgressAsync(AiKnowledgeIndexLease lease, AiKnowledgeIndexProgress.Plan plan,
        int done, int total, CancellationToken ct)
    {
        var span = plan.EmbedEnd - plan.ChunkEnd;
        var progress = total <= 0
            ? plan.EmbedEnd
            : plan.ChunkEnd + (int)Math.Round(span * (double)done / total, MidpointRounding.AwayFromZero);
        await ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageEmbedding, progress, ct);
        await CheckCancelAsync(lease, ct);
    }

    /// <summary>批次边界检查取消标志；读库失败按基础设施故障上抛，由外层按瞬态/失败收口。</summary>
    private async Task CheckCancelAsync(AiKnowledgeIndexLease lease, CancellationToken ct)
    {
        if (await repository.IsCancelRequestedAsync(lease.DocumentId, lease.Generation, ct))
        {
            throw new IndexCanceledException();
        }
    }

    /// <summary>
    /// 取消收口：CAS 失败说明代次/租约已变化（已被其他路径收口），无需再处理；
    /// 写库失败只告警——文档保持 Processing + 取消标志，租约到期后由下一轮在首个检查点收口。
    /// </summary>
    private async Task FinalizeCancelAsync(AiKnowledgeIndexLease lease, CancellationToken ct)
    {
        try
        {
            await mediator.Send(new CancelAiKnowledgeIndexCommand(lease), ct);
            Log.IndexCancelled(logger, lease.DocumentId, lease.Generation);
        }
        catch (ConcurrencyConflictException)
        {
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.CancelFailed(logger, lease.DocumentId, ex);
        }
    }

    /// <summary>取消控制流异常：仅用于跳出索引流程，绝不写文档失败。</summary>
    private sealed class IndexCanceledException : Exception
    {
    }

    /// <summary>
    /// 文件名加权嵌入（PRD F2.4）：<c>merged = w·embed(文件名) + (1-w)·embed(正文)</c>。
    /// <para>
    /// w=0 直接返回原向量（零模型调用）；文件名向量按「模型 + 文件名」走 <see cref="IEmbeddingCache"/>，
    /// 同一文档的所有块共享一次调用。维度不一致或嵌入失败时退回纯内容向量，不阻断索引。
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<ReadOnlyMemory<float>>> ApplyFileNameWeightAsync(AiModelCatalogItem model,
        string modelKey, string fileName, IReadOnlyList<ReadOnlyMemory<float>> contentVectors, int batchSize,
        CancellationToken ct)
    {
        var weight = Math.Clamp(ragOptions.Value.FileNameEmbdWeight, 0d, 0.5d);
        if (weight <= 0d || contentVectors.Count == 0)
        {
            return contentVectors;
        }

        var dimension = model.Dimension!.Value;
        var titleVector = await EmbedFileNameVectorAsync(model, modelKey, fileName, batchSize, ct);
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

    /// <summary>取文件名向量：缓存键使用专用前缀，避免与正文缓存碰撞；写入失败只影响命中率。</summary>
    private async Task<ReadOnlyMemory<float>> EmbedFileNameVectorAsync(AiModelCatalogItem model, string modelKey,
        string fileName, int batchSize, CancellationToken ct)
    {
        var cacheKey = $"__mud_filename__:{fileName}";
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

        var vectors = await EmbedTextsAsync(model, modelKey, [cacheKey], batchSize, null, ct);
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

    /// <summary>
    /// 按批次把文本向量化并校验数量/维度。
    /// <para>
    /// 先查 <see cref="IEmbeddingCache"/>，命中且维度一致的直接复用，只把未命中的送去 embedding，
    /// 成功后回填缓存。缓存读取异常按未命中处理、写入异常只告警，都不影响索引结果；
    /// embedding 本身的返回校验保持原有语义（不一致即 <see cref="ServiceException"/>）。
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedTextsAsync(AiModelCatalogItem model,
        string modelKey, string[] texts, int batchSize, Func<int, int, CancellationToken, Task>? onBatch,
        CancellationToken ct)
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
        var totalBatches = (pending.Count + batchSize - 1) / batchSize;
        var completedBatches = 0;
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

            completedBatches++;
            // 批边界回调：上报进度并检查取消标志；由调用方保证低频（每批一次）。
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "知识文档索引失败：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexFailed(ILogger logger, long documentId, int generation, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档索引失败通知发送失败（不影响索引结果）：documentId={DocumentId} ownerId={OwnerId}")]
        public static partial void NotifyFailed(ILogger logger, Exception exception, long documentId, long ownerId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档索引遇到瞬态基础设施故障，保留租约等待自动重试：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexTransientFailure(ILogger logger, long documentId, int generation,
            Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 读取失败，已按未命中处理")]
        public static partial void EmbeddingCacheReadFailed(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存 {ModelKey} 写入失败，不影响本次索引")]
        public static partial void EmbeddingCacheWriteFailed(ILogger logger, string? modelKey, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档有 {Count} 页未能识别文字（documentId={DocumentId}，{Note}），已按可用内容建索引")]
        public static partial void PagesUnreadable(ILogger logger, long documentId, int count, string? note);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "执行端未装配{Port}端口，Vision 档降级为增强档：documentId={DocumentId}")]
        public static partial void VisionUnavailable(ILogger logger, long documentId, string port);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "视觉转录{Phase}超出时长预算，已回退本地识别结果：documentId={DocumentId}")]
        public static partial void VisionTimeout(ILogger logger, long documentId, string phase);

        [LoggerMessage(Level = LogLevel.Warning, Message = "视觉转录页面渲染失败，已回退本地识别结果：documentId={DocumentId}")]
        public static partial void VisionRenderFailed(ILogger logger, long documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "视觉转录未渲染出可用页面，已保留不可读页：documentId={DocumentId}")]
        public static partial void VisionRenderEmpty(ILogger logger, long documentId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "视觉转录未产出文本，已保留不可读页：documentId={DocumentId}，{Reason}")]
        public static partial void VisionFailed(ILogger logger, long documentId, string? reason);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "视觉转录结果超出索引字符上限，已跳过：documentId={DocumentId}，{Length}/{MaxChars}")]
        public static partial void VisionOverflow(ILogger logger, long documentId, int length, int maxChars);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "抽取诊断：documentId={DocumentId} pipeline=v{PipelineVersion} model={OcrModel} " +
                      "ocrProfileDigest={OcrProfileDigest} structurePages={StructurePages} tables={TableCount} " +
                      "figures={FigureCount} seals={SealCount} orientedPages={OrientationPages} " +
                      "unwarpedPages={UnwarpPages} averageConfidence={AverageConfidence} " +
                      "lowConfidenceLines={LowConfidenceLines} degraded={Degraded}")]
        public static partial void ExtractionDiagnostics(ILogger logger, long documentId, int pipelineVersion,
            string ocrModel, string ocrProfileDigest, int structurePages, int tableCount, int figureCount,
            int sealCount, int orientationPages, int unwarpPages, double? averageConfidence,
            int lowConfidenceLines, string degraded);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "视觉转录完成：documentId={DocumentId}，{PageCount} 页已并入正文")]
        public static partial void VisionTranscribed(ILogger logger, long documentId, int pageCount);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档存在超大分段：documentId={DocumentId}，最长 {LongestChars} 字符，超过软上限 {SoftLimit}")]
        public static partial void OversizedChunk(ILogger logger, long documentId, int longestChars, int softLimit);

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

        [LoggerMessage(Level = LogLevel.Debug, Message = "索引进度上报失败（不影响索引结果）：documentId={DocumentId}")]
        public static partial void ProgressReportFailed(ILogger logger, long documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识文档索引已按用户请求取消：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexCancelled(ILogger logger, long documentId, int generation);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档取消收口失败，将保留取消标志等待租约到期重试：documentId={DocumentId}")]
        public static partial void CancelFailed(ILogger logger, long documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "文件名加权向量不可用（fileName={FileName}），本次按纯内容向量索引：期望维度 {ExpectedDimension}，实际 {ActualDimension}")]
        public static partial void FileNameEmbeddingUnavailable(ILogger logger, string? fileName,
            int expectedDimension, int actualDimension);
    }
}
