using Mediator;
using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;


namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

public sealed partial class IndexLeaseCoordinator(
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeStore store,
    IAiKnowledgeChunkPipelineStore pipelineStore,
    IMediator mediator,
    ILogger<IndexLeaseCoordinator> logger)
{
    public async Task<IndexClaimOutcome> LoadAndClaimAsync(long documentId, CancellationToken ct)
    {
        var document = await documentStore.GetDocumentAsync(documentId, ct);
        if (document is null)
        {
            return new IndexClaimOutcome(null, null, null, null);
        }
        var knowledge = await store.GetAsync(document.KnowledgeId, ct);
        if (knowledge is null || knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            return new IndexClaimOutcome(document, knowledge, null, null);
        }
        var lease = await mediator.Send(new ClaimAiKnowledgeDocumentCommand(documentId), ct);
        if (lease is null)
        {
            var exhausted = await documentStore.GetDocumentAsync(documentId, ct);
            var notice = exhausted is { Status: AiKnowledgeDocumentStatus.Failed }
                ? new IndexFailureNotice(exhausted, knowledge,
                    exhausted.LastError ?? "索引已达到最大重试次数")
                : null;
            return new IndexClaimOutcome(document, knowledge, null, notice);
        }
        // 库级 active 管线随抢占一并解析：绑定后快照是唯一切块事实源，由运行上下文携带给准备与摘要阶段。
        var activePipeline = AiKnowledgeChunkPipelineExecution.FromEntity(
            await pipelineStore.GetActiveAsync(knowledge.Id, ct));
        return new IndexClaimOutcome(document, knowledge, lease, null, activePipeline);
    }

    public async Task<bool> CompleteAsync(AiKnowledgeIndexLease lease, IReadOnlyList<AiKnowledgeIndexChunk> chunks,
        AiVectorTargetSnapshot target, string? enhanceNote, string? metaFieldsJson, string? mediaMetaJson,
        string digest, AiKnowledgeExtractionDiagnostics diagnostics, AiKnowledgeOcrSnapshot? baseline = null,
        string? effectiveProofreadJson = null, string? effectiveProofreadHash = null,
        CancellationToken ct = default)
    {
        if (string.Equals(target.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase))
        {
            return await mediator.Send(
                new CompleteAiKnowledgeDocumentCommand(lease, chunks, target, enhanceNote,
                    metaFieldsJson, mediaMetaJson, digest, diagnostics, baseline, effectiveProofreadJson,
                    effectiveProofreadHash), ct);
        }
        await mediator.Send(
            new PrepareExternalAiKnowledgeDocumentCommand(lease, chunks, target, enhanceNote,
                metaFieldsJson, mediaMetaJson, digest, diagnostics, baseline, effectiveProofreadJson,
                effectiveProofreadHash), ct);
        return true;
    }

    public async Task FailAsync(AiKnowledgeIndexLease lease, string message,
        DocumentOcrFailureKind ocrFailureKind, CancellationToken ct)
    {
        await mediator.Send(new FailAiKnowledgeDocumentCommand(lease, message, ocrFailureKind), ct);
    }

    public async Task CancelAsync(AiKnowledgeIndexLease lease, CancellationToken ct)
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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识文档索引已按用户请求取消：documentId={DocumentId} generation={Generation}")]
        public static partial void IndexCancelled(ILogger logger, long documentId, int generation);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档取消收口失败，将保留取消标志等待租约到期重试：documentId={DocumentId}")]
        public static partial void CancelFailed(ILogger logger, long documentId, Exception exception);
    }
}
