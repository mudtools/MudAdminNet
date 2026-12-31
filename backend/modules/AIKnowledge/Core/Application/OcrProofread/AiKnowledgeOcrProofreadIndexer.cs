using Mediator;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 校对增量重分块编排器：跳过 OCR，从基线快照与人工载荷重建文本后复用主流水线的
/// 分块、增强、Embedding 与媒体绑定组件，最后经非阻断发布端口切换目标代次。
/// </summary>
public sealed partial class AiKnowledgeOcrProofreadIndexer(
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeStore knowledgeStore,
    IAiKnowledgeOcrSnapshotStore snapshotStore,
    IAiKnowledgeOcrCorrectionStore correctionStore,
    IAiKnowledgeOcrPublishTaskStore publishTaskStore,
    IAiKnowledgeChunkPipelineStore pipelineStore,
    IndexChunkBuilder chunkBuilder,
    IndexEnrichmentPipeline enrichmentPipeline,
    IndexEmbeddingService embeddingService,
    IndexVectorComputationService vectorComputationService,
    IIdGenerator idGenerator,
    IMediator mediator,
    IOptions<AiRagOptions> ragOptions,
    IOptions<AiVectorStoreOptions> vectorOptions,
    TimeProvider timeProvider,
    ILogger<AiKnowledgeOcrProofreadIndexer> logger)
{
    /// <summary>执行一次校对发布任务；返回是否已被本运行收口（抢占失败返回 false）。</summary>
    public async Task<bool> IndexAsync(long taskId, CancellationToken ct)
    {
        var task = await publishTaskStore.GetTaskAsync(taskId, ct);
        if (task is null || task.Status is not (AiKnowledgeOcrPublishTaskStatus.Pending
                or AiKnowledgeOcrPublishTaskStatus.Processing))
        {
            return false;
        }
        if (task.Attempts >= task.MaxAttempts)
        {
            await FailTaskAsync(task, "校对发布尝试次数已达上限", ct);
            return false;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var runId = Guid.NewGuid().ToString("N");
        try
        {
            task.Claim(task.Attempts + 1, runId, now, now.AddMinutes(ragOptions.Value.IndexLeaseMinutes));
            await publishTaskStore.SaveTaskAsync(task, task.Version, ct);
        }
        catch (ConcurrencyConflictException)
        {
            return false;
        }
        catch (DomainException)
        {
            return false;
        }

        try
        {
            return await RunAsync(task, runId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ConcurrencyConflictException ex)
        {
            // 并发冲突表示已有更新任务或重跑接管：保留任务现状交给取代逻辑收口，不写失败红标。
            Log.ProofreadSuperseded(logger, task.DocumentId, ex);
            return false;
        }
        catch (Exception ex)
        {
            Log.ProofreadFailed(logger, task.DocumentId, ex);
            await FailTaskAsync(task, ex is ServiceException or DomainException
                ? ex.Message
                : "校对发布失败，请稍后重试", ct);
            return false;
        }
    }

    private async Task<bool> RunAsync(AiKnowledgeOcrPublishTask task, string runId, CancellationToken ct)
    {
        var document = await documentStore.GetDocumentAsync(task.DocumentId, ct)
            ?? throw new ConcurrencyConflictException("知识文档不存在");
        var latest = await publishTaskStore.GetLatestActiveTaskAsync(document.Id, ct);
        if (document.Status != AiKnowledgeDocumentStatus.Ready
            || latest is null || latest.Id != task.Id || latest.LastRunId != runId)
        {
            throw new ConcurrencyConflictException("校对任务已被更新的重跑或校对任务取代");
        }
        var knowledge = await knowledgeStore.GetAsync(document.KnowledgeId, ct)
            ?? throw new ServiceException("知识库不存在");
        var snapshot = await snapshotStore.GetSnapshotAsync(document.Id, ct)
            ?? throw new ServiceException("机器基线快照缺失，请重新索引文档后再发布校对");
        if (snapshot.SourceOssId != document.OssId
            || !string.Equals(snapshot.SourceSha256, task.SourceSha256, StringComparison.Ordinal))
        {
            throw new ServiceException("源文件已变化，请重新索引后再发布校对");
        }
        var correction = await correctionStore.GetCorrectionAsync(document.Id, ct)
            ?? throw new ServiceException("校对稿不存在，请刷新后重试");
        if (correction.SnapshotId != snapshot.Id)
        {
            throw new ServiceException("校对稿基于的机器基线已更新，请刷新后重试");
        }

        var limits = ragOptions.Value;
        var assembled = BuildText(task.Mode, snapshot, correction, document, limits.MaxDocumentChars);
        var effectiveHash = string.Equals(task.Mode, AiKnowledgeOcrPublishMode.Restore, StringComparison.Ordinal)
            ? IndexDigest.NoProofreadHash
            : correction.PublishedHash ?? ProofreadJson.ComputePayloadHash(
                ProofreadJson.DecodePayload(correction.PublishedJson));
        var model = await embeddingService.ResolveModelAsync(knowledge.EmbeddingModelKey, ct);
        var batchSize = IndexEmbeddingService.ResolveBatchSize(model, limits.EmbeddingBatchSize);
        var embeddingBudget = new EmbeddingBudget(
            Math.Clamp(limits.EmbedBudgetBlocksPerDocument, 0, int.MaxValue),
            TimeSpan.FromSeconds(Math.Max(0, limits.EmbedBudgetTotalSeconds)));
        // 单事实源：与主索引链路同一口径加载库级 active 管线，摘要/分块身份保持一致。
        var pipeline = AiKnowledgeChunkPipelineExecution.FromEntity(
            await pipelineStore.GetActiveAsync(knowledge.Id, ct));
        // 与主索引同一份生效策略快照：句向量门控、增强开关与摘要取值完全一致。
        var chunkSpec = EffectiveChunkingSpec.Resolve(knowledge, limits, pipeline,
            IndexDigest.ComputeManualBoundariesHash(document.ManualBoundariesJson), model.TokenizerAssetId);
        var policy = chunkSpec.ToChunkPolicy(document, pipeline);
        IReadOnlyList<SentenceVector>? sentenceVectors = null;
        var embeddingNotes = new List<string>();
        if (IndexChunkBuilder.RequiresSentenceEmbeddings(chunkSpec))
        {
            var sentences = chunkBuilder.SplitSentences(assembled.Result.Text, policy);
            var sentenceOutcomes = await embeddingService.EmbedTextsWithOutcomeAsync(model,
                knowledge.EmbeddingModelKey, sentences.Select(sentence => sentence.Text).ToArray(), batchSize,
                null, ct, new AiUsageContext(document.OwnerId, AiUsageScenes.Index),
                budget: null, onDegraded: note =>
                {
                    if (!string.IsNullOrWhiteSpace(note))
                    {
                        embeddingNotes.Add(note);
                    }
                });
            sentenceVectors = IndexChunkBuilder.BuildSentenceVectors(sentences,
                sentenceOutcomes.Select(outcome => outcome.Vector).ToArray());
        }

        var chunkNotes = new List<string>();
        var tokenFallbackNotes = new List<string>();
        var textChunks = chunkBuilder.ChunkForIndex(knowledge, document, pipeline, chunkSpec,
            document.FileName, assembled.Result, sentenceVectors, chunkNotes);
        textChunks = AiKnowledgeMediaRefBinder.Apply(assembled.MediaRefs, textChunks);
        var visibleChunks = IndexChunkBuilder.VisibleChunks(textChunks);
        var enhanceInput = IndexChunkBuilder.EnhanceInputs(visibleChunks);
        // 与主索引同口径：隐藏父行不参与向量化，不计入内置向量容量。
        chunkBuilder.EnsureBuiltInCapacity(visibleChunks.Length);
        var enhancement = await enrichmentPipeline.EnhanceChunksAsync(document.Id, document.OwnerId,
            enhanceInput, limits, chunkSpec.AutoQuestions, limits.AutoSummary, ct);
        var visibleTexts = IndexChunkBuilder.ResolveVectorTexts(visibleChunks, enhancement);
        // 与主索引共用同一向量计算入口：预算、超窗阶梯、文件名加权与逐块状态口径完全一致。
        var vectorResult = await vectorComputationService.ComputeAsync(model, knowledge.EmbeddingModelKey,
            document.FileName, batchSize, embeddingBudget, new AiUsageContext(document.OwnerId, AiUsageScenes.Index),
            visibleTexts.Select(text => new IndexVectorInput(text, IsVisible: true)).ToArray(), ct,
            onNote: note =>
            {
                if (!string.IsNullOrWhiteSpace(note))
                {
                    embeddingNotes.Add(note);
                }
            });
        var chunks = chunkBuilder.BuildIndexChunks(textChunks, enhancement, vectorResult.Items,
            new AiKnowledgeEmbeddingInputContext(document.FileName,
                Math.Clamp(limits.FileNameEmbdWeight, 0d, 0.5d), model.TokenizerAssetId,
                knowledge.EmbeddingModelKey, model.Dimension!.Value), tokenFallbackNotes);
        // 与主索引同一口径：切块/tokenizer 降级注记并入文档诊断，保证校对结果在治理端同样可见。
        var chunkingFallbacks = chunkNotes
            .Where(note => note.StartsWith("chunking_fallback=", StringComparison.Ordinal)
                || note.StartsWith(ChunkingNoteCodes.QaShapeFallback, StringComparison.Ordinal))
            .ToArray();
        var tokenizerFallbacks = tokenFallbackNotes
            .Where(note => note.StartsWith("tokenizer_fallback=", StringComparison.Ordinal))
            .ToArray();
        var degradedReasons = AiKnowledgeExtractionDiagnostics.FromDocument(document);
        // 逐块向量降级（预算/超窗）与嵌入注记同属索引输入降级：与主索引同一口径并入文档诊断。
        var extraReasons = IndexingText.CombineNotes(
            embeddingNotes.Count == 0 ? null : string.Join("；", embeddingNotes),
            vectorResult.DegradedSummaryText);
        if (chunkingFallbacks.Length > 0 || tokenizerFallbacks.Length > 0 || !string.IsNullOrWhiteSpace(extraReasons))
        {
            degradedReasons = degradedReasons with
            {
                DegradedReasons = IndexingText.CombineNotes(
                    IndexingText.CombineNotes(
                        IndexingText.CombineNotes(degradedReasons.DegradedReasons,
                            chunkingFallbacks.Length == 0 ? null : string.Join("；", chunkingFallbacks)),
                        tokenizerFallbacks.Length == 0 ? null : string.Join("；", tokenizerFallbacks)),
                    extraReasons)
            };
        }

        var publishDigest = IndexDigest.ComputeIndexDigestFromSha256(snapshot.SourceSha256, knowledge,
            document.OcrMode, limits,
            new IndexDigest.DocumentParseInputs(snapshot.ParseProfile, document.AttachIndexEnabled),
            new IndexDigest.DocumentChunkInputs(pipeline?.PipelineVersionId, pipeline?.Hash,
                IndexDigest.ComputeManualBoundariesHash(document.ManualBoundariesJson)),
            effectiveHash, tokenizerAssetId: model.TokenizerAssetId, chunkSpec: chunkSpec);
        var targetGeneration = Math.Max(task.TargetGeneration, document.IndexGeneration + 1);
        task.PublishDigest = publishDigest;
        task.BaseTargetId = document.PublishedTargetId;
        task.TargetGeneration = targetGeneration;
        await publishTaskStore.SaveTaskAsync(task, task.Version, ct);

        var collection = $"{vectorOptions.Value.CollectionPrefix.TrimEnd('_')}_knowledge_{knowledge.Id}";
        var target = new AiVectorTargetSnapshot(idGenerator.NextId(), knowledge.Id, document.Id,
            targetGeneration, document.Attempts, vectorOptions.Value.Provider, collection,
            model.Dimension!.Value, knowledge.EmbeddingModelKey);
        var context = new AiKnowledgeProofreadPublishContext(document.Id, knowledge.Id, task.Id, runId,
            document.PublishedTargetId, targetGeneration, snapshot.SourceSha256);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (string.Equals(vectorOptions.Value.Provider, AiVectorStoreOptions.BuiltIn,
                StringComparison.OrdinalIgnoreCase))
        {
            await mediator.Send(new CompleteAiKnowledgeProofreadCommand(context, chunks, target, runId, now,
                publishDigest, degradedReasons.DegradedReasons), ct);
            return true;
        }
        await mediator.Send(new PrepareExternalAiKnowledgeProofreadCommand(context, chunks, target, now,
            publishDigest, degradedReasons.DegradedReasons), ct);
        return true;
    }

    /// <summary>按任务模式重建生效文本：correction 应用已发布载荷，restore 回退到机器基线。</summary>
    private static ProofreadAssembledDocument BuildText(string mode, AiKnowledgeOcrSnapshot snapshot,
        AiKnowledgeOcrCorrection correction, AiKnowledgeDocument document, int maxDocumentChars)
    {
        var pages = ProofreadJson.DecodePages(snapshot.PagesJson);
        var groups = ProofreadJson.DecodeGroups(snapshot.GroupsJson);
        var sectionProps = ProofreadJson.DecodeSectionProps(snapshot.SectionPropsJson);
        var mediaRefs = ProofreadJson.DecodeMediaRefs(snapshot.MediaRefsJson);
        var ocrPages = AiKnowledgeOcrProofreadWorkspace.ParsePages(document.OcrPages);
        var unreadablePages = AiKnowledgeOcrProofreadWorkspace.ParsePages(document.UnreadablePages);
        var payload = string.Equals(mode, AiKnowledgeOcrPublishMode.Restore, StringComparison.Ordinal)
            ? []
            : ProofreadJson.DecodePayload(correction.PublishedJson);
        return ProofreadTextAssembler.Build(pages, sectionProps, groups, payload, mediaRefs, ocrPages,
            unreadablePages, maxDocumentChars);
    }

    private async Task FailTaskAsync(AiKnowledgeOcrPublishTask task, string message, CancellationToken ct)
    {
        try
        {
            var fresh = await publishTaskStore.GetTaskAsync(task.Id, ct) ?? task;
            if (fresh.Status is AiKnowledgeOcrPublishTaskStatus.Failed
                or AiKnowledgeOcrPublishTaskStatus.Succeeded
                or AiKnowledgeOcrPublishTaskStatus.Superseded)
            {
                return;
            }
            fresh.Fail(message.Length > AiKnowledgeDocument.MaxErrorLength
                ? message[..AiKnowledgeDocument.MaxErrorLength]
                : message);
            await publishTaskStore.SaveTaskAsync(fresh, fresh.Version, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.ProofreadFailureWriteFailed(logger, task.Id, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "校对发布被更新的重跑或任务取代：documentId={DocumentId}")]
        public static partial void ProofreadSuperseded(ILogger logger, long documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "校对发布失败：documentId={DocumentId}")]
        public static partial void ProofreadFailed(ILogger logger, long documentId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "校对发布失败状态写入失败：taskId={TaskId}")]
        public static partial void ProofreadFailureWriteFailed(ILogger logger, long taskId, Exception exception);
    }
}
