using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Modules.AiKnowledge.Application.Commands;
namespace MudAdmin.Modules.AiKnowledge.Application.VectorSync;

public sealed partial class AiKnowledgeVectorSynchronizer(
    IMediator mediator,
    IAiVectorStoreResolver resolver,
    IAiKnowledgeStore store,
    IMessageService? messages,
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
                    // 只对远端调用重试（幂等）；本地 CAS 记账命令不重试。
                    await ExecuteRemoteWithRetryAsync(work.OutboxId, async token =>
                    {
                        var store = await resolver.ResolveAsync(work.Target, token);
                        await store.EnsureCollectionAsync(new AiVectorCollectionSpec(work.Target.Collection,
                            work.Target.Dimension), token);
                        await store.UpsertAsync(work.Target.Collection, work.Records, token);
                    }, ct);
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
                // 删除同样是幂等远端调用，可安全重放。
                await ExecuteRemoteWithRetryAsync(work.DeleteId, async token =>
                {
                    var store = await resolver.ResolveAsync(work.Target, token);
                    if (work.VectorIds.Count > 0)
                    {
                        await store.DeleteAsync(work.Target.Collection, work.VectorIds, token);
                    }
                    await store.DeleteByFilterAsync(work.Target.Collection,
                        new AiVectorFilter([work.Target.KnowledgeId], [work.Target.DocumentId],
                            new Dictionary<long, int> { [work.Target.DocumentId] = work.Target.Generation }), token);
                }, ct);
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
                    var deadLettered = await mediator.Send(new FailVectorDeleteCommand(work.DeleteId, work.Version,
                        work.OwnerId, work.LeaseUntil, "外部向量删除失败，请检查向量服务配置与连通性"), ct);
                    if (deadLettered)
                    {
                        await NotifyDeadLetterAsync(work, ct);
                    }
                }
                catch (ConcurrencyConflictException)
                {
                }
            }
        }
        return (succeeded, failed);
    }

    /// <summary>
    /// 墓碑转入死信时告警知识库负责人：远端向量已停止自动清理，残留向量会长期占用配额且无法自愈。
    /// 通知失败不影响清理批次。
    /// </summary>
    private async Task NotifyDeadLetterAsync(AiVectorDeleteWork work, CancellationToken ct)
    {
        Log.DeleteDeadLettered(logger, work.DeleteId, work.Target.KnowledgeId, work.Target.DocumentId);
        if (messages is null)
        {
            return;
        }

        try
        {
            var knowledge = await store.GetAsync(work.Target.KnowledgeId, ct);
            if (knowledge is null || knowledge.OwnerId <= 0)
            {
                return;
            }

            var payload = PushPayload.Of(PushType.Message, PushSource.Llm,
                $"知识库「{knowledge.Name}」的外部向量清理（任务 {work.DeleteId}）连续失败已达上限，已停止自动重试，" +
                "请检查向量服务后手动重置墓碑。", null, $"/ai-knowledge/workspace?knowledgeId={knowledge.Id}");
            await messages.PublishMessageAsync([knowledge.OwnerId], payload, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.DeadLetterNotifyFailed(logger, ex, work.DeleteId);
        }
    }

    /// <summary>
    /// 远端向量调用包一层"瞬时错误重试 + 退避"。非瞬时错误（维度不符、集合名非法、连接串缺失）
    /// 立即失败，不消耗重试；调用方自身取消随主流程终止。重试次数只进日志，<b>不</b>累加 outbox 的 <c>Attempts</c>。
    /// </summary>
    private async Task ExecuteRemoteWithRetryAsync(long workId, Func<CancellationToken, Task> operation,
        CancellationToken ct)
    {
        var rag = options.Value;
        var maxAttempts = VectorSyncRetryPolicy.ResolveMaxAttempts(rag);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await operation(ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < maxAttempts
                                       && VectorSyncRetryPolicy.IsTransient(ex))
            {
                Log.VectorSyncRetried(logger, ex, workId, attempt);
                await Task.Delay(VectorSyncRetryPolicy.GetDelay(attempt, rag.VectorSyncRetryBaseMs), ct);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "外部向量同步失败：outboxId={OutboxId}")]
        public static partial void SyncFailed(ILogger logger, Exception exception, long outboxId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "外部向量墓碑清理失败：deleteId={DeleteId}")]
        public static partial void DeleteFailed(ILogger logger, Exception exception, long deleteId);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "外部向量墓碑已转入死信，停止自动重试：deleteId={DeleteId} knowledgeId={KnowledgeId} documentId={DocumentId}")]
        public static partial void DeleteDeadLettered(ILogger logger, long deleteId, long knowledgeId, long documentId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "外部向量墓碑死信通知发送失败：deleteId={DeleteId}")]
        public static partial void DeadLetterNotifyFailed(ILogger logger, Exception exception, long deleteId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "外部向量调用瞬时失败，第 {Attempt} 次重试：workId={WorkId}")]
        public static partial void VectorSyncRetried(ILogger logger, Exception exception, long workId, int attempt);
    }
}
