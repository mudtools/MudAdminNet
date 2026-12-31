using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using System.Diagnostics;


namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

public sealed partial class AiKnowledgeIndexingPipeline(
    IndexLeaseCoordinator leaseCoordinator,
    IndexDocumentPreparer documentPreparer,
    IndexChunkBuilder chunkBuilder,
    IndexEnrichmentPipeline enrichmentPipeline,
    IndexVectorComputationService vectorComputationService,
    IndexVectorPublisher vectorPublisher,
    IndexProgressReporter progressReporter,
    ILogger<AiKnowledgeIndexingPipeline> logger)
{
    public async Task<bool> IndexAsync(AiKnowledgeIndexRunContext context)
    {
        var ct = context.CancellationToken;
        var claim = await leaseCoordinator.LoadAndClaimAsync(context.DocumentId, ct);
        if (!claim.Claimed)
        {
            if (claim.FailureNotice is { } notice)
            {
                AiKnowledgeMetrics.OnIndexingFailed("attempts_exhausted");
                await progressReporter.NotifyFailureAsync(notice.Document, notice.Knowledge, notice.Reason, ct);
            }
            return false;
        }
        context.Document = claim.Document!;
        context.Knowledge = claim.Knowledge!;
        context.Lease = claim.Lease!;
        context.ActivePipeline = claim.ActivePipeline;
        var lease = context.Lease;
        var document = context.Document;
        var knowledge = context.Knowledge;

        if (lease.Attempts > 1)
        {
            AiKnowledgeMetrics.OnIndexingRetry();
        }

        var startedAt = Stopwatch.GetTimestamp();
        var outcome = "failed";
        var stage = "parsing";
        try
        {
            context.Plan = progressReporter.CreatePlan();
            await progressReporter.ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageParsing, 0, ct);
            await progressReporter.CheckCancelAsync(lease, ct);
            var model = await vectorComputationService.ResolveModelAsync(knowledge.EmbeddingModelKey, ct);
            // 词表资产标识随运行上下文传给准备阶段：digest v6 与逐块 token 计数都按模型卡口径取值。
            context.TokenizerAssetId = model.TokenizerAssetId;
            var prepared = await documentPreparer.PrepareAsync(context, ct);
            stage = "chunking";
            var limits = prepared.Rag;
            var batchSize = IndexEmbeddingService.ResolveBatchSize(model, limits.EmbeddingBatchSize);
            var embeddingBudget = new EmbeddingBudget(
                Math.Clamp(limits.EmbedBudgetBlocksPerDocument, 0, int.MaxValue),
                TimeSpan.FromSeconds(Math.Max(0, limits.EmbedBudgetTotalSeconds)));
            var embeddingNotes = new List<string>();
            void CollectEmbeddingNote(string note)
            {
                if (!string.IsNullOrWhiteSpace(note))
                {
                    embeddingNotes.Add(note);
                }
            }
            if (prepared.ReusableChunks is { } reusable)
            {
                var reused = await ReuseChunksAsync(context, model, reusable, batchSize, embeddingBudget,
                    embeddingNotes, CollectEmbeddingNote, ct);
                outcome = reused ? "reused" : "failed";
                if (!reused)
                {
                    AiKnowledgeMetrics.OnIndexingFailed("unknown");
                }

                return reused;
            }
            var extracted = prepared.Extracted!;
            // 基线快照随完成命令同事务落库；无行级快照（非 PDF/文字层/截断）时为 null，不影响索引成功
            context.Baseline = prepared.Baseline;
            await progressReporter.ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageChunking,
                context.Plan.ParseEnd, ct);
            await progressReporter.CheckCancelAsync(lease, ct);
            // 单事实源：库绑定管线后策略完全由管线快照决定（含是否需要句向量），库级预设不再参与。
            var chunkSpec = prepared.ChunkSpec
                ?? EffectiveChunkingSpec.Resolve(knowledge, limits, prepared.Pipeline,
                    IndexDigest.ComputeManualBoundariesHash(document.ManualBoundariesJson),
                    context.TokenizerAssetId);
            var policy = chunkSpec.ToChunkPolicy(document, prepared.Pipeline);
            IReadOnlyList<SentenceVector>? sentenceVectors = null;
            stage = "embedding";
            if (IndexChunkBuilder.RequiresSentenceEmbeddings(chunkSpec))
            {
                var sentences = chunkBuilder.SplitSentences(extracted.Text, policy);
                var sentenceOutcomes = await vectorComputationService.EmbedRawAsync(model,
                    knowledge.EmbeddingModelKey, sentences.Select(sentence => sentence.Text).ToArray(), batchSize,
                    (_, _, token) => progressReporter.CheckCancelAsync(lease, token), ct,
                    new AiUsageContext(document.OwnerId, AiUsageScenes.Index),
                    onNote: CollectEmbeddingNote);
                sentenceVectors = IndexChunkBuilder.BuildSentenceVectors(sentences,
                    sentenceOutcomes.Select(outcome => outcome.Vector).ToArray());
            }
            var chunkNotes = new List<string>();
            var tokenFallbackNotes = new List<string>();
            var textChunks = chunkBuilder.ChunkForIndex(knowledge, document, prepared.Pipeline, chunkSpec,
                lease.FileName, extracted, sentenceVectors, chunkNotes);
            // 多模态引用：锚点坐标与分段同口径，绑定在可见分块上（隐藏父行不携带）
            textChunks = AiKnowledgeMediaRefBinder.Apply(prepared.MediaRefs, textChunks);
            var visibleChunks = IndexChunkBuilder.VisibleChunks(textChunks);
            var enhanceInput = IndexChunkBuilder.EnhanceInputs(visibleChunks);
            // 容量口径与复用/校对路径一致：只统计参与向量化的可见分段，隐藏父行不做 embedding、不计入。
            chunkBuilder.EnsureBuiltInCapacity(visibleChunks.Length);
            await progressReporter.ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageChunking,
                context.Plan.ChunkEnd, ct);
            await progressReporter.CheckCancelAsync(lease, ct);
            stage = "enrichment";
            var oversizeNote = chunkBuilder.BuildOversizeNote(lease.DocumentId, enhanceInput);
            var metadata = await enrichmentPipeline.ExtractMetadataAsync(lease.DocumentId, document.OwnerId,
                knowledge.MetadataSchemaJson, extracted.Text, ct);
            var enhancement = await enrichmentPipeline.EnhanceChunksAsync(lease.DocumentId, document.OwnerId,
                enhanceInput, limits, chunkSpec.AutoQuestions, limits.AutoSummary, ct);
            stage = "embedding";
            var visibleTexts = IndexChunkBuilder.ResolveVectorTexts(visibleChunks, enhancement);
            var vectorResult = await vectorComputationService.ComputeAsync(model, knowledge.EmbeddingModelKey,
                lease.FileName, batchSize, embeddingBudget,
                new AiUsageContext(document.OwnerId, AiUsageScenes.Index),
                visibleTexts.Select(text => new IndexVectorInput(text, IsVisible: true)).ToArray(), ct,
                (done, total, token) => progressReporter.ReportEmbeddingProgressAsync(lease, context.Plan, done,
                    total, token), CollectEmbeddingNote);
            var chunks = chunkBuilder.BuildIndexChunks(textChunks, enhancement, vectorResult.Items,
                new AiKnowledgeEmbeddingInputContext(lease.FileName,
                    Math.Clamp(prepared.Rag.FileNameEmbdWeight, 0d, 0.5d), model.TokenizerAssetId,
                    knowledge.EmbeddingModelKey, model.Dimension!.Value), tokenFallbackNotes);
            var enhanceNote = IndexingText.CombineNotes(extracted.Note,
                IndexingText.CombineNotes(oversizeNote, IndexingText.CombineNotes(
                    chunkNotes.Count == 0 ? null : string.Join("；", chunkNotes),
                    IndexingText.CombineNotes(enhancement?.Note,
                        IndexingText.CombineNotes(metadata?.Note,
                            IndexingText.CombineNotes(
                                embeddingNotes.Count == 0 ? null : string.Join("；", embeddingNotes),
                                vectorResult.DegradedSummaryText))))));
            var diagnostics = AiKnowledgeExtractionDiagnostics.FromPages(extracted.OcrPages,
                extracted.UnreadablePages, extracted.OcrFailureKind, extracted.Diagnostics);
            // 切块降级注记（语义预设缺句向量、QA 形态未识别）并入文档诊断，保证「实际生效来源」在治理端可见。
            var chunkingFallbacks = chunkNotes
                .Where(note => note.StartsWith("chunking_fallback=", StringComparison.Ordinal)
                    || note.StartsWith(ChunkingNoteCodes.QaShapeFallback, StringComparison.Ordinal))
                .ToArray();
            if (chunkingFallbacks.Length > 0)
            {
                diagnostics = diagnostics with
                {
                    DegradedReasons = IndexingText.CombineNotes(diagnostics.DegradedReasons,
                        string.Join("；", chunkingFallbacks))
                };
            }
            // tokenizer fallback 同属索引输入降级：并入文档诊断，保证治理端可见且可触发排查。
            var tokenizerFallbacks = tokenFallbackNotes
                .Where(note => note.StartsWith("tokenizer_fallback=", StringComparison.Ordinal))
                .ToArray();
            if (tokenizerFallbacks.Length > 0)
            {
                diagnostics = diagnostics with
                {
                    DegradedReasons = IndexingText.CombineNotes(diagnostics.DegradedReasons,
                        string.Join("；", tokenizerFallbacks))
                };
            }

            // 逐块向量状态聚合出的降级原因同属索引输入降级：并入文档诊断，保证治理端可见且可触发排查。
            if (!string.IsNullOrWhiteSpace(vectorResult.DegradedSummaryText))
            {
                diagnostics = diagnostics with
                {
                    DegradedReasons = IndexingText.CombineNotes(diagnostics.DegradedReasons,
                        vectorResult.DegradedSummaryText)
                };
            }
            await progressReporter.CheckCancelAsync(lease, ct);
            stage = "vector";
            var published = await vectorPublisher.PublishAsync(context, chunks, model.Dimension!.Value, enhanceNote,
                metadata?.FieldsJson, prepared.MediaMetaJson, prepared.Digest, diagnostics, reused: false,
                context.Baseline, ct);
            outcome = published ? "success" : "failed";
            if (!published)
            {
                AiKnowledgeMetrics.OnIndexingFailed("unknown");
            }

            return published;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            outcome = "canceled";
            throw;
        }
        catch (IndexCanceledException)
        {
            outcome = "canceled";
            await leaseCoordinator.CancelAsync(lease, ct);
            return false;
        }
        catch (ConcurrencyConflictException)
        {
            outcome = "skipped";
            return false;
        }
        catch (Exception ex)
        {
            var reason = ClassifyFailure(ex, stage, context.OcrFailureKind);
            AiKnowledgeMetrics.OnIndexingFailed(reason);
            outcome = reason == "transient" ? "transient" : "failed";
            if (reason == "transient")
            {
                Log.IndexTransientFailure(logger, lease.DocumentId, lease.Generation, ex);
                return false;
            }

            var message = ex is ServiceException or DomainException
                ? ex.Message
                : "知识文档索引失败，请检查文件、模型或向量存储";
            await leaseCoordinator.FailAsync(lease, message, context.OcrFailureKind, ct);
            Log.IndexFailed(logger, lease.DocumentId, lease.Generation, ex);
            await progressReporter.NotifyFailureAsync(document, knowledge, message, ct);
            return false;
        }
        finally
        {
            AiKnowledgeMetrics.OnIndexingDuration(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, outcome);
        }
    }

    /// <summary>
    /// 把索引异常归一到闭合失败原因：瞬态优先，OCR 档位次之，再按最后执行阶段归类。
    /// 只使用异常类型链与阶段常量，禁止异常消息参与标签。
    /// </summary>
    private static string ClassifyFailure(Exception exception, string stage, DocumentOcrFailureKind ocrFailureKind)
    {
        if (IndexFailureClassifier.IsTransientInfrastructureFailure(exception))
        {
            return "transient";
        }

        if (ocrFailureKind is not DocumentOcrFailureKind.None)
        {
            return "ocr";
        }

        return stage switch
        {
            "parsing" => "parse",
            "embedding" => "embedding",
            "enrichment" => "enrichment",
            "vector" => "vector",
            _ => "unknown"
        };
    }

    private async Task<bool> ReuseChunksAsync(AiKnowledgeIndexRunContext context, AiModelCatalogItem model,
        IReadOnlyList<AiKnowledgeReusableChunk> reusable, int batchSize, EmbeddingBudget embeddingBudget,
        List<string> embeddingNotes, Action<string> onNote, CancellationToken ct)
    {
        var lease = context.Lease;
        var document = context.Document;
        var knowledge = context.Knowledge;
        var dimension = model.Dimension ?? throw new ServiceException("Embedding 模型维度无效");
        var visibleCount = reusable.Count(chunk => chunk.IsVisible);
        chunkBuilder.EnsureBuiltInCapacity(visibleCount);
        await progressReporter.ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageEmbedding,
            context.Plan.ChunkEnd, ct);
        await progressReporter.CheckCancelAsync(lease, ct);
        // 上一代有效向量按「维度 + 状态」双重校验后直接复用；仅对缺向量或维度失效的可见块重新嵌入。
        // 补齐仍走统一向量计算入口：同样应用文件名加权、同样逐块留痕状态与降级原因，
        // 不允许复用路径绕开预算、超窗与缓存语义。
        var visibleOutcomes = new ChunkVectorOutcome[visibleCount];
        var missingIndexes = new List<int>();
        var missingTexts = new List<string>();
        var visibleIndex = 0;
        for (var index = 0; index < reusable.Count; index++)
        {
            var chunk = reusable[index];
            if (!chunk.IsVisible)
            {
                continue;
            }
            if (HasUsableVector(chunk, dimension))
            {
                visibleOutcomes[visibleIndex] = new ChunkVectorOutcome(visibleIndex,
                    ToVector(chunk.Vector!, chunk.VectorDimension), chunk.VectorStatus!, chunk.VectorReasonCode, null,
                    string.Equals(chunk.VectorStatus, AiKnowledgeChunkVectorStatus.TruncatedEmbedded,
                        StringComparison.Ordinal));
            }
            else
            {
                missingIndexes.Add(visibleIndex);
                missingTexts.Add(AiChunkVectorText.Resolve(chunk.Content, chunk.Keywords, chunk.Summary,
                    chunk.ContentKind ?? ChunkContentKind.Text));
            }

            visibleIndex++;
        }

        string? degradedSummary = null;
        if (missingIndexes.Count > 0)
        {
            var vectorResult = await vectorComputationService.ComputeAsync(model, knowledge.EmbeddingModelKey,
                lease.FileName, batchSize, embeddingBudget,
                new AiUsageContext(document.OwnerId, AiUsageScenes.Index),
                missingTexts.Select(text => new IndexVectorInput(text, IsVisible: true)).ToArray(), ct,
                (done, total, token) => progressReporter.ReportEmbeddingProgressAsync(lease, context.Plan, done,
                    total, token), onNote);
            for (var k = 0; k < missingIndexes.Count; k++)
            {
                visibleOutcomes[missingIndexes[k]] = vectorResult.Items[k] with { ChunkIndex = missingIndexes[k] };
            }

            degradedSummary = vectorResult.DegradedSummaryText;
        }

        var chunks = new AiKnowledgeIndexChunk[reusable.Count];
        visibleIndex = 0;
        for (var index = 0; index < reusable.Count; index++)
        {
            var chunk = reusable[index];
            if (!chunk.IsVisible)
            {
                chunks[index] = new AiKnowledgeIndexChunk(chunk.ChunkNo, chunk.Content, chunk.TokenCount,
                    ReadOnlyMemory<float>.Empty, chunk.StartPosition, chunk.EndPosition, chunk.Heading,
                    chunk.HeadingLevel, chunk.Page, chunk.Top, chunk.Left, chunk.ParentKey, false,
                    chunk.PrefixText, chunk.Keywords, chunk.Questions, chunk.SemanticSource,
                    chunk.SemanticDescription, chunk.Summary, chunk.SourceKind, chunk.PipelineVersionId,
                    chunk.MediaRefsJson, chunk.EmbeddingInputJson, AiKnowledgeChunkVectorStatus.NotApplicableHidden,
                    null, 0, chunk.ContentKind ?? ChunkContentKind.Text);
                continue;
            }

            var outcome = visibleOutcomes[visibleIndex++];
            var vector = outcome.HasVector ? outcome.Vector : ReadOnlyMemory<float>.Empty;
            chunks[index] = new AiKnowledgeIndexChunk(chunk.ChunkNo, chunk.Content, chunk.TokenCount, vector,
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.HeadingLevel, chunk.Page,
                chunk.Top, chunk.Left, chunk.ParentKey, true, chunk.PrefixText, chunk.Keywords, chunk.Questions,
                chunk.SemanticSource, chunk.SemanticDescription, chunk.Summary, chunk.SourceKind,
                chunk.PipelineVersionId, chunk.MediaRefsJson, chunk.EmbeddingInputJson, outcome.Status,
                outcome.ReasonCode, outcome.HasVector ? vector.Length / sizeof(float) : 0,
                chunk.ContentKind ?? ChunkContentKind.Text);
        }

        await progressReporter.CheckCancelAsync(lease, ct);
        var degradedNote = IndexingText.CombineNotes(degradedSummary,
            embeddingNotes.Count == 0 ? null : string.Join("；", embeddingNotes));
        var diagnostics = AiKnowledgeExtractionDiagnostics.FromDocument(document);
        if (!string.IsNullOrWhiteSpace(degradedNote))
        {
            diagnostics = diagnostics with
            {
                DegradedReasons = IndexingText.CombineNotes(diagnostics.DegradedReasons, degradedNote)
            };
        }

        // digest 命中复用上一代分段：源文件未变、上一代基线快照仍在，无需重复写快照
        return await vectorPublisher.PublishAsync(context, chunks, dimension,
            IndexingText.CombineNotes(document.EnhanceNote, degradedNote),
            document.MetaFieldsJson, document.MediaMetaJson, context.Digest,
            diagnostics, reused: true, baseline: null, ct);
    }

    /// <summary>
    /// 上一代向量能否直接复用：必须是有效向量状态、记录维度与当前模型一致、字节数恰为维度长度，
    /// 三者缺一都按「缺向量」补齐，绝不拿错位字节当向量用。
    /// </summary>
    private static bool HasUsableVector(AiKnowledgeReusableChunk chunk, int dimension)
        => AiKnowledgeChunkVectorStatus.IsValid(chunk.VectorStatus)
           && chunk.VectorDimension == dimension
           && chunk.Vector is { Length: > 0 } bytes
           && bytes.Length == dimension * sizeof(float);

    /// <summary>把上一代持久化的向量字节还原为只读浮点内存；字节序与写入时一致（小端原生数组）。</summary>
    private static ReadOnlyMemory<float> ToVector(byte[] bytes, int dimension)
    {
        var vector = new float[dimension];
        Buffer.BlockCopy(bytes, 0, vector, 0, dimension * sizeof(float));
        return vector;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "知识文档索引失败：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexFailed(ILogger logger, long documentId, int generation, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档索引遇到瞬态基础设施故障，保留租约等待自动重试：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexTransientFailure(ILogger logger, long documentId, int generation,
            Exception exception);
    }
}
