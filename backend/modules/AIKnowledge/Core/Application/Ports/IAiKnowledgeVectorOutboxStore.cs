using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>向量同步 outbox 端口：分段 upsert 发布与外部向量墓碑清理的任务状态机。</summary>
public interface IAiKnowledgeVectorOutboxStore
{
    Task<AiVectorOutboxWork?> ClaimVectorOutboxAsync(string ownerId, DateTime nowUtc,
        TimeSpan leaseDuration, CancellationToken ct = default);

    Task MarkVectorUpsertedAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        CancellationToken ct = default);

    Task PublishVectorOutboxAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        DateTime nowUtc, TimeSpan deleteRetention, CancellationToken ct = default);

    Task FailVectorOutboxAsync(long outboxId, int version, string ownerId, DateTime leaseUntil,
        string errorMessage, DateTime nextAttemptAtUtc, CancellationToken ct = default);

    Task<AiVectorDeleteWork?> ClaimVectorDeleteAsync(string ownerId, DateTime nowUtc,
        TimeSpan leaseDuration, CancellationToken ct = default);

    Task MarkVectorDeleteCleanedAsync(long deleteId, int version, string ownerId, DateTime leaseUntil,
        DateTime nowUtc, TimeSpan deleteRetention, CancellationToken ct = default);

    /// <summary>清理失败；返回是否已转入死信（达到失败上限，停止自动重试）。</summary>
    Task<bool> FailVectorDeleteAsync(long deleteId, int version, string ownerId, DateTime leaseUntil,
        string errorMessage, DateTime nextAttemptAtUtc, DateTime nowUtc, int maxFailures,
        CancellationToken ct = default);

    /// <summary>人工重置死信，回到待清理。</summary>
    Task ResetVectorDeleteDeadLetterAsync(long knowledgeId, long deleteId, CancellationToken ct = default);
}

public sealed record AiVectorOutboxWork(
    long OutboxId,
    int Version,
    string OwnerId,
    DateTime LeaseUntil,
    AiVectorTargetSnapshot Target,
    IReadOnlyList<AiVectorRecord> Records,
    bool RequiresUpsert);

public sealed record AiVectorDeleteWork(
    long DeleteId,
    int Version,
    string OwnerId,
    DateTime LeaseUntil,
    AiVectorTargetSnapshot Target,
    IReadOnlyList<string> VectorIds);
