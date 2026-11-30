using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application;

public sealed partial class AiKnowledgeVectorSynchronizer(
    IMediator mediator,
    IAiVectorStoreResolver resolver,
    IOptions<AiRagOptions> options,
    ILogger<AiKnowledgeVectorSynchronizer> logger)
{
    public async Task<(int Succeeded, int Failed)> SynchronizeBatchAsync(CancellationToken ct = default)
    {
        var batchSize = Math.Clamp(options.Value.VectorSyncBatchSize, 1, 100);
        var succeeded = 0;
        var failed = 0;
        for (var i = 0; i < batchSize; i++)
        {
            ct.ThrowIfCancellationRequested();
            var ownerId = Guid.NewGuid().ToString("N");
            var work = await mediator.Send(new ClaimVectorOutboxCommand(ownerId), ct);
            if (work is null)
            {
                break;
            }
            try
            {
                if (work.RequiresUpsert)
                {
                    var store = await resolver.ResolveAsync(work.Target, ct);
                    await store.EnsureCollectionAsync(new AiVectorCollectionSpec(work.Target.Collection,
                        work.Target.Dimension), ct);
                    await store.UpsertAsync(work.Target.Collection, work.Records, ct);
                    await mediator.Send(new MarkVectorUpsertedCommand(work.OutboxId, work.Version,
                        work.OwnerId, work.LeaseUntil), ct);
                }
                await mediator.Send(new PublishVectorOutboxCommand(work.OutboxId, work.Version,
                    work.OwnerId, work.LeaseUntil), ct);
                succeeded++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (ConcurrencyConflictException)
            {
                failed++;
            }
            catch (Exception ex)
            {
                failed++;
                Log.SyncFailed(logger, ex, work.OutboxId);
                try
                {
                    await mediator.Send(new FailVectorOutboxCommand(work.OutboxId, work.Version,
                        work.OwnerId, work.LeaseUntil, "外部向量同步失败，请检查向量服务配置与连通性"), ct);
                }
                catch (ConcurrencyConflictException)
                {
                }
            }
        }
        return (succeeded, failed);
    }

    public async Task<(int Succeeded, int Failed)> CleanupBatchAsync(CancellationToken ct = default)
    {
        var batchSize = Math.Clamp(options.Value.VectorSyncBatchSize, 1, 100);
        var succeeded = 0;
        var failed = 0;
        for (var i = 0; i < batchSize; i++)
        {
            ct.ThrowIfCancellationRequested();
            var ownerId = Guid.NewGuid().ToString("N");
            var work = await mediator.Send(new ClaimVectorDeleteCommand(ownerId), ct);
            if (work is null)
            {
                break;
            }
            try
            {
                var store = await resolver.ResolveAsync(work.Target, ct);
                if (work.VectorIds.Count > 0)
                {
                    await store.DeleteAsync(work.Target.Collection, work.VectorIds, ct);
                }
                await store.DeleteByFilterAsync(work.Target.Collection, new AiVectorFilter([work.Target.KnowledgeId],
                    [work.Target.DocumentId], new Dictionary<long, int> { [work.Target.DocumentId] = work.Target.Generation }), ct);
                await mediator.Send(new MarkVectorDeleteCleanedCommand(work.DeleteId, work.Version,
                    work.OwnerId, work.LeaseUntil), ct);
                succeeded++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (ConcurrencyConflictException)
            {
                failed++;
            }
            catch (Exception ex)
            {
                failed++;
                Log.DeleteFailed(logger, ex, work.DeleteId);
                try
                {
                    await mediator.Send(new FailVectorDeleteCommand(work.DeleteId, work.Version,
                        work.OwnerId, work.LeaseUntil, "外部向量删除失败，请检查向量服务配置与连通性"), ct);
                }
                catch (ConcurrencyConflictException)
                {
                }
            }
        }
        return (succeeded, failed);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "外部向量同步失败：outboxId={OutboxId}")]
        public static partial void SyncFailed(ILogger logger, Exception exception, long outboxId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "外部向量墓碑清理失败：deleteId={DeleteId}")]
        public static partial void DeleteFailed(ILogger logger, Exception exception, long deleteId);
    }
}
