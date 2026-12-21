using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

public sealed partial class IndexProgressReporter(
    IAiKnowledgeIndexLeaseStore leaseStore,
    IEnumerable<IMessageService> messageServices,
    IOptions<AiRagOptions> ragOptions,
    ILogger<IndexProgressReporter> logger)
{
    public AiKnowledgeIndexProgress.Plan CreatePlan()
        => AiKnowledgeIndexProgress.CreatePlan(
            ragOptions.Value.IndexProgressParseWeight, ragOptions.Value.IndexProgressChunkWeight,
            ragOptions.Value.IndexProgressEmbedWeight, ragOptions.Value.IndexProgressSyncWeight);

    public async Task ReportProgressAsync(AiKnowledgeIndexLease lease, int stage, int progress,
        CancellationToken ct)
    {
        try
        {
            await leaseStore.ReportIndexProgressAsync(lease.DocumentId, lease.Generation, lease.LeaseUntil,
                lease.RunId, stage, progress, ct);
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

    public async Task ReportEmbeddingProgressAsync(AiKnowledgeIndexLease lease, AiKnowledgeIndexProgress.Plan plan,
        int done, int total, CancellationToken ct)
    {
        var span = plan.EmbedEnd - plan.ChunkEnd;
        var progress = total <= 0
            ? plan.EmbedEnd
            : plan.ChunkEnd + (int)Math.Round(span * (double)done / total, MidpointRounding.AwayFromZero);
        await ReportProgressAsync(lease, AiKnowledgeIndexProgress.StageEmbedding, progress, ct);
        await CheckCancelAsync(lease, ct);
    }

    public async Task CheckCancelAsync(AiKnowledgeIndexLease lease, CancellationToken ct)
    {
        if (await leaseStore.IsCancelRequestedAsync(lease.DocumentId, lease.Generation, lease.RunId, ct))
        {
            throw new IndexCanceledException();
        }
    }

    public async Task NotifyFailureAsync(AiKnowledgeDocument document, AiKnowledgeRow knowledge, string reason,
        CancellationToken ct)
    {
        var messages = messageServices.FirstOrDefault();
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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识文档索引失败通知发送失败（不影响索引结果）：documentId={DocumentId} ownerId={OwnerId}")]
        public static partial void NotifyFailed(ILogger logger, Exception exception, long documentId, long ownerId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "索引进度上报失败（不影响索引结果）：documentId={DocumentId}")]
        public static partial void ProgressReportFailed(ILogger logger, long documentId, Exception exception);
    }
}
