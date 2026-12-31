using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// 编译任务持久化：入队合并、事务内产物替换与健康视图读取。
/// 租约协调与产物写入拆分为独立协作者，保证单类职责与行数预算。
/// </summary>
public sealed partial class AiKnowledgeCompileStore(
    IFreeSql fsql,
    TimeProvider timeProvider,
    ILogger<AiKnowledgeCompileStore> logger,
    AiKnowledgeCompileLeaseStore leaseStore,
    AiKnowledgeCompileArtifactWriter artifactWriter,
    AiKnowledgeCompileHealthReader healthReader)
    : IAiKnowledgeCompileStore, IAiKnowledgeCompileQueueStore
{
    private const int RequestUpdateBatchSize = 200;

    public async Task<IReadOnlyList<AiKnowledgeCompileChunkView>> LoadChunksAsync(long documentId, int indexGeneration,
        CancellationToken ct = default)
    {
        if (documentId <= 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.DocumentId == documentId && a.IndexGeneration == indexGeneration && a.IsVisible)
            .OrderBy(a => a.ChunkNo)
            .ToListAsync(a => new AiKnowledgeCompileChunkView(a.Id, a.ChunkNo, a.Content, a.Heading,
                a.HeadingLevel, a.Page, a.StartPosition, a.EndPosition, a.IsVisible), ct);
    }

    public async Task<IReadOnlyList<long>> ListReadyDocumentIdsAsync(long knowledgeId, CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.KnowledgeId == knowledgeId && a.Status == AiKnowledgeDocumentStatus.Ready && a.DelFlag == "0")
            .OrderBy(a => a.Id)
            .ToListAsync(a => a.Id, ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeCompileDocumentTarget>> ListReadyTargetsAsync(long knowledgeId,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.KnowledgeId == knowledgeId && a.Status == AiKnowledgeDocumentStatus.Ready && a.DelFlag == "0")
            .OrderBy(a => a.Id)
            .ToListAsync(a => new AiKnowledgeCompileDocumentTarget(a.KnowledgeId, a.Id, a.IndexGeneration), ct);
    }

    public async Task<IReadOnlyList<AiKnowledgeCompileDocumentTarget>> ListReconcileTargetsAsync(int maxCount,
        bool globalCompileEnabled, CancellationToken ct = default)
    {
        if (maxCount <= 0)
        {
            return [];
        }
        // 补偿判定下推到 SQL：只取「当前索引代次没有被有效编译行覆盖」的就绪文档。
        // 若像旧实现那样先按 Id 截断再内存过滤，队尾被前 maxCount 篇就绪文档挡住的文档会永远得不到补投。
        // 等价条件（无需补偿）：存在状态行 target=doc.gen 且（status 非 failed/skipped，或 artifact=doc.gen）。
        var targets = await fsql.Select<AiKnowledgeDocument, AiKnowledgeBase>()
            .LeftJoin((document, knowledge) => document.KnowledgeId == knowledge.Id && knowledge.DelFlag == "0")
            .Where((document, knowledge) => document.DelFlag == "0"
                                           && document.Status == AiKnowledgeDocumentStatus.Ready
                                           && (knowledge.CompileEnabled == true
                                               || (knowledge.CompileEnabled == null && globalCompileEnabled)))
            .Where((document, knowledge) => !fsql.Select<AiKnowledgeCompileState>()
                .Where(state => state.DelFlag == "0"
                                && state.DocumentId == document.Id
                                && state.TargetIndexGeneration == document.IndexGeneration
                                && (state.Status != AiKnowledgeCompileStatus.Failed
                                    && state.Status != AiKnowledgeCompileStatus.Skipped
                                    || state.ArtifactIndexGeneration == document.IndexGeneration))
                .Any())
            .OrderBy((document, knowledge) => document.Id)
            .Limit(maxCount)
            .ToListAsync((document, knowledge) => new AiKnowledgeCompileDocumentTarget(document.KnowledgeId,
                document.Id, document.IndexGeneration), ct);
        return targets;
    }

    public async Task<AiKnowledgeCompileState?> LoadStateAsync(long knowledgeId, long documentId,
        CancellationToken ct = default)
    {
        if (knowledgeId <= 0 || documentId <= 0)
        {
            return null;
        }
        return await fsql.Select<AiKnowledgeCompileState>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId && a.DelFlag == "0")
            .FirstAsync(ct);
    }

    public async Task<AiKnowledgeCompileEnqueueOutcome> RequestAsync(CompileEnqueueIntent intent,
        CancellationToken ct = default)
    {
        var existing = await LoadStateAsync(intent.KnowledgeId, intent.DocumentId, ct);
        if (existing is null)
        {
            var created = AiKnowledgeCompileState.Create(intent.KnowledgeId, intent.DocumentId);
            created.RequestNext(intent.TargetIndexGeneration, intent.Force, intent.Priority,
                timeProvider.GetUtcNow().UtcDateTime, keepActiveLease: false);
            try
            {
                await fsql.Insert(created).ExecuteAffrowsAsync(ct);
                AiKnowledgeCompileStoreLog.RequestCreated(logger, intent.KnowledgeId, intent.DocumentId,
                    intent.Source);
                return new AiKnowledgeCompileEnqueueOutcome(1, 0);
            }
            catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
            {
                AiKnowledgeCompileStoreLog.RequestConcurrentCreate(logger, intent.KnowledgeId,
                    intent.DocumentId);
            }
        }

        var merged = await AiKnowledgeCompileRequestMerger.MergeAsync(fsql, timeProvider, LoadStateAsync,
            intent, ct);
        return AiKnowledgeCompileRequestMerger.ToOutcome(merged);
    }

    public async Task<AiKnowledgeCompileEnqueueOutcome> RequestManyAsync(IReadOnlyList<CompileEnqueueIntent> intents,
        CancellationToken ct = default)
    {
        var accepted = 0;
        var coalesced = 0;
        foreach (var group in intents.GroupBy(intent => intent.KnowledgeId))
        {
            foreach (var batch in group.Chunk(RequestUpdateBatchSize))
            {
                var documentIds = batch.Select(item => item.DocumentId).Distinct().ToArray();
                var existing = (await fsql.Select<AiKnowledgeCompileState>()
                    .Where(a => a.KnowledgeId == group.Key && documentIds.Contains(a.DocumentId) && a.DelFlag == "0")
                    .ToListAsync(a => a.DocumentId, ct)).ToHashSet();
                var newRows = batch.Where(item => !existing.Contains(item.DocumentId)).Select(item =>
                {
                    var created = AiKnowledgeCompileState.Create(group.Key, item.DocumentId);
                    created.RequestNext(item.TargetIndexGeneration, item.Force, item.Priority,
                        timeProvider.GetUtcNow().UtcDateTime, keepActiveLease: false);
                    return created;
                }).ToList();
                if (newRows.Count > 0)
                {
                    await fsql.Insert<AiKnowledgeCompileState>(newRows).ExecuteAffrowsAsync(ct);
                    accepted += newRows.Count;
                }

                foreach (var item in batch.Where(item => existing.Contains(item.DocumentId)))
                {
                    var merged = await AiKnowledgeCompileRequestMerger.MergeAsync(fsql, timeProvider,
                        LoadStateAsync, item, ct);
                    if (merged.Coalesced)
                    {
                        coalesced++;
                    }
                    else if (merged.Updated)
                    {
                        accepted++;
                    }
                }
            }
        }

        return new AiKnowledgeCompileEnqueueOutcome(accepted, coalesced);
    }

    public Task<AiKnowledgeCompileClaim?> ClaimNextAsync(string leaseOwner, TimeSpan leaseDuration, int maxAttempts,
        DateTime nowUtc, CancellationToken ct = default)
        => leaseStore.ClaimNextAsync(leaseOwner, leaseDuration, maxAttempts, nowUtc, ct);

    public Task<bool> RenewLeaseAsync(long knowledgeId, long documentId, string runToken, string leaseOwner,
        DateTime newLeaseUntil, DateTime nowUtc, CancellationToken ct = default)
        => leaseStore.RenewLeaseAsync(knowledgeId, documentId, runToken, leaseOwner, newLeaseUntil, nowUtc, ct);

    public Task ReleaseLeaseAsync(long knowledgeId, long documentId, string runToken, DateTime nowUtc,
        CancellationToken ct = default)
        => leaseStore.ReleaseLeaseAsync(knowledgeId, documentId, runToken, nowUtc, ct);

    public async Task CompleteArtifactsAsync(long knowledgeId, long documentId, string runToken, long startedRunSeq,
        string? digest, int artifactIndexGeneration, AiKnowledgeCompileArtifactCounts counts,
        IReadOnlyList<AiKnowledgeStructureNode> nodes, IReadOnlyList<AiKnowledgePageIndex> pages,
        IReadOnlyList<AiKnowledgeWiki> wiki, AiKnowledgeGraphArtifacts? graph, DateTime finishedAtUtc,
        IReadOnlyList<AiKnowledgeClaim>? claims = null, CancellationToken ct = default)
    {
        await EnsureLeaseAsync(knowledgeId, documentId, runToken, ct);
        var matched = await CompleteStateCasAsync(knowledgeId, documentId, runToken, startedRunSeq, digest,
            artifactIndexGeneration, counts, finishedAtUtc, ready: true, ct);
        if (matched == 0)
        {
            matched = await CompleteStateCasAsync(knowledgeId, documentId, runToken, startedRunSeq, digest,
                artifactIndexGeneration, counts, finishedAtUtc, ready: false, ct);
        }
        if (matched == 0)
        {
            AiKnowledgeCompileStoreLog.CompleteFencingRejected(logger, knowledgeId, documentId);
            throw new ConcurrencyConflictException();
        }

        await artifactWriter.DeleteArtifactsAsync(knowledgeId, documentId, ct);
        await artifactWriter.InsertArtifactsAsync(nodes, pages, wiki, graph, knowledgeId, documentId, ct);
        await artifactWriter.InsertClaimsAsync(claims, ct);
    }

    public async Task CompleteReuseAsync(long knowledgeId, long documentId, string runToken, long startedRunSeq,
        string? digest, int artifactIndexGeneration, AiKnowledgeCompileArtifactCounts counts,
        DateTime finishedAtUtc, CancellationToken ct = default)
    {
        await EnsureLeaseAsync(knowledgeId, documentId, runToken, ct);
        var matched = await CompleteStateCasAsync(knowledgeId, documentId, runToken, startedRunSeq, digest,
            artifactIndexGeneration, counts, finishedAtUtc, ready: true, ct);
        if (matched == 0)
        {
            matched = await CompleteStateCasAsync(knowledgeId, documentId, runToken, startedRunSeq, digest,
                artifactIndexGeneration, counts, finishedAtUtc, ready: false, ct);
        }
        if (matched == 0)
        {
            AiKnowledgeCompileStoreLog.CompleteFencingRejected(logger, knowledgeId, documentId);
            throw new ConcurrencyConflictException();
        }
    }

    public async Task DeferPendingAsync(long knowledgeId, long documentId, string runToken,
        DateTime nextRetryAtUtc, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Status, AiKnowledgeCompileStatus.Pending)
            .Set(a => a.NextRetryAtUtc, nextRetryAtUtc)
            .Set(a => a.RunToken, (string?)null)
            .Set(a => a.LeaseOwner, (string?)null)
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .Set(a => a.HeartbeatAtUtc, (DateTime?)null)
            .Set(a => a.Stage, (string?)null)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId
                        && a.RunToken == runToken && a.Status == AiKnowledgeCompileStatus.Compiling && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            AiKnowledgeCompileStoreLog.DeferFencingRejected(logger, knowledgeId, documentId);
        }
    }

    public async Task FailAsync(long knowledgeId, long documentId, string runToken, string errorCode, string? message,
        bool retryable, int maxAttempts, TimeSpan retryDelay, DateTime finishedAtUtc, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is null || state.RunToken != runToken || state.Status != AiKnowledgeCompileStatus.Compiling)
        {
            AiKnowledgeCompileStoreLog.FailFencingRejected(logger, knowledgeId, documentId);
            return;
        }

        // 达到单文档尝试上限的终态失败统一归类为 retry_exhausted，避免健康面板把"重试耗尽"统计成具体故障。
        var canRetry = retryable && state.AttemptCount < maxAttempts;
        var effectiveErrorCode = state.AttemptCount >= maxAttempts
            ? AiKnowledgeCompileErrorCodes.RetryExhausted
            : errorCode;
        var affected = await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Status, canRetry ? AiKnowledgeCompileStatus.Pending : AiKnowledgeCompileStatus.Failed)
            .Set(a => a.ErrorCode, effectiveErrorCode)
            .Set(a => a.ErrorMessage, Truncate(message, AiKnowledgeCompileState.MaxErrorMessageLength))
            .Set(a => a.NextRetryAtUtc, canRetry ? finishedAtUtc.Add(retryDelay) : (DateTime?)null)
            .Set(a => a.FinishedAtUtc, canRetry ? (DateTime?)null : finishedAtUtc)
            .Set(a => a.RunToken, (string?)null)
            .Set(a => a.LeaseOwner, (string?)null)
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .Set(a => a.HeartbeatAtUtc, (DateTime?)null)
            .Set(a => a.Stage, (string?)null)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId
                        && a.RunToken == runToken && a.Status == AiKnowledgeCompileStatus.Compiling && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            AiKnowledgeCompileStoreLog.FailFencingRejected(logger, knowledgeId, documentId);
        }
    }

    public async Task<bool> UpdateStageAsync(long knowledgeId, long documentId, string runToken, string stage,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Stage, stage)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId
                        && a.RunToken == runToken && a.Status == AiKnowledgeCompileStatus.Compiling && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            AiKnowledgeCompileStoreLog.StageFencingRejected(logger, knowledgeId, documentId, stage);
        }
        return affected == 1;
    }

    public async Task SkipAsync(long knowledgeId, long documentId, string runToken, string errorCode, string? reason,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is null)
        {
            var created = AiKnowledgeCompileState.Create(knowledgeId, documentId);
            created.MarkSkipped(errorCode, reason, now);
            await fsql.Insert(created).ExecuteAffrowsAsync(ct);
            return;
        }
        if (state.RunToken != runToken || state.Status != AiKnowledgeCompileStatus.Compiling)
        {
            AiKnowledgeCompileStoreLog.SkipFencingRejected(logger, knowledgeId, documentId);
            return;
        }

        var affected = await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Status, AiKnowledgeCompileStatus.Skipped)
            .Set(a => a.ErrorCode, errorCode)
            .Set(a => a.ErrorMessage, Truncate(reason, AiKnowledgeCompileState.MaxErrorMessageLength))
            .Set(a => a.RunToken, (string?)null)
            .Set(a => a.LeaseOwner, (string?)null)
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .Set(a => a.HeartbeatAtUtc, (DateTime?)null)
            .Set(a => a.NextRetryAtUtc, (DateTime?)null)
            .Set(a => a.FinishedAtUtc, now)
            .Set(a => a.Stage, (string?)null)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == state.Id && a.RunToken == runToken
                        && a.Status == AiKnowledgeCompileStatus.Compiling && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            AiKnowledgeCompileStoreLog.SkipFencingRejected(logger, knowledgeId, documentId);
        }
    }

    public async Task<int> SkipPendingAsync(long knowledgeId, string errorCode, string? reason,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Status, AiKnowledgeCompileStatus.Skipped)
            .Set(a => a.ErrorCode, errorCode)
            .Set(a => a.ErrorMessage, Truncate(reason, AiKnowledgeCompileState.MaxErrorMessageLength))
            .Set(a => a.NextRetryAtUtc, (DateTime?)null)
            .Set(a => a.RunToken, (string?)null)
            .Set(a => a.LeaseOwner, (string?)null)
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .Set(a => a.HeartbeatAtUtc, (DateTime?)null)
            .Set(a => a.Stage, (string?)null)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.KnowledgeId == knowledgeId && a.Status == AiKnowledgeCompileStatus.Pending
                        && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
    }

    public async Task SupersedeTargetAsync(long knowledgeId, long documentId, string runToken,
        int targetIndexGeneration, DateTime nowUtc, CancellationToken ct = default)
    {
        var affected = await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.TargetIndexGeneration, targetIndexGeneration)
            .Set(a => a.Status, AiKnowledgeCompileStatus.Pending)
            .Set(a => a.NextRetryAtUtc, nowUtc)
            .Set(a => a.ErrorCode, (string?)null)
            .Set(a => a.ErrorMessage, (string?)null)
            .Set(a => a.RunToken, (string?)null)
            .Set(a => a.LeaseOwner, (string?)null)
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .Set(a => a.HeartbeatAtUtc, (DateTime?)null)
            .Set(a => a.Stage, (string?)null)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, nowUtc)
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId
                        && a.RunToken == runToken && a.Status == AiKnowledgeCompileStatus.Compiling && a.DelFlag == "0")
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            AiKnowledgeCompileStoreLog.SupersedeFencingRejected(logger, knowledgeId, documentId);
        }
    }

    public Task<AiKnowledgeCompileHealthVo> LoadHealthAsync(long knowledgeId, long? documentId,
        bool compileEnabled, bool globalCompileEnabled, bool compileOverridden, CancellationToken ct = default)
        => healthReader.LoadHealthAsync(knowledgeId, documentId, compileEnabled, globalCompileEnabled,
            compileOverridden, ct);

    public async Task PurgeAsync(long knowledgeId, long documentId, CancellationToken ct = default)
    {
        await artifactWriter.DeleteArtifactsAsync(knowledgeId, documentId, ct);
        await fsql.Delete<AiKnowledgeCompileState>()
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId).ExecuteAffrowsAsync(ct);
    }

    private async Task<int> CompleteStateCasAsync(long knowledgeId, long documentId, string runToken,
        long startedRunSeq, string? digest, int artifactIndexGeneration, AiKnowledgeCompileArtifactCounts counts,
        DateTime finishedAtUtc, bool ready, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return await fsql.Update<AiKnowledgeCompileState>()
            .Set(a => a.Status, ready ? AiKnowledgeCompileStatus.Ready : AiKnowledgeCompileStatus.Pending)
            .Set(a => a.NextRetryAtUtc, ready ? (DateTime?)null : now)
            .Set(a => a.ArtifactDigest, digest)
            .Set(a => a.ArtifactIndexGeneration, artifactIndexGeneration)
            .Set(a => a.CompletedSeq, startedRunSeq)
            .Set(a => a.ArtifactCountsJson, JsonSerializer.Serialize(counts, JsonDefaults.Storage))
            .Set(a => a.FinishedAtUtc, finishedAtUtc)
            .Set(a => a.ErrorCode, (string?)null)
            .Set(a => a.ErrorMessage, (string?)null)
            .Set(a => a.RunToken, (string?)null)
            .Set(a => a.LeaseOwner, (string?)null)
            .Set(a => a.LeaseUntil, (DateTime?)null)
            .Set(a => a.HeartbeatAtUtc, (DateTime?)null)
            .Set(a => a.Stage, (string?)null)
            .Set(a => a.Version + 1)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.KnowledgeId == knowledgeId && a.DocumentId == documentId
                        && a.RunToken == runToken && a.Status == AiKnowledgeCompileStatus.Compiling
                        && a.LeaseUntil != null && a.LeaseUntil > now
                        && (ready ? a.RequestedSeq == startedRunSeq : a.RequestedSeq != startedRunSeq))
            .ExecuteAffrowsAsync(ct);
    }

    private async Task EnsureLeaseAsync(long knowledgeId, long documentId, string runToken, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var state = await LoadStateAsync(knowledgeId, documentId, ct);
        if (state is null || state.RunToken != runToken || state.Status != AiKnowledgeCompileStatus.Compiling
            || state.LeaseUntil is null || state.LeaseUntil <= now)
        {
            AiKnowledgeCompileStoreLog.CompleteFencingRejected(logger, knowledgeId, documentId);
            throw new ConcurrencyConflictException();
        }
    }

    private static string? Truncate(string? value, int maxLength)
        => string.IsNullOrWhiteSpace(value) ? null : value.Length <= maxLength ? value : value[..maxLength];
}
