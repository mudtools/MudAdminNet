using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>向量墓碑：记录待清理的向量 ID 及其清理/重试状态。</summary>
public sealed class AiKnowledgeVectorDelete : AuditableEntity
{
    /// <summary>错误信息最大长度。</summary>
    public const int MaxErrorLength = 2_000;

    /// <summary>清理失败次数上限；达到后转入死信，不再参与自动重试。</summary>
    public const int MaxDeleteFailures = 10;

    /// <summary>墓碑主键。</summary>
    public long Id { get; set; }

    /// <summary>去重键。</summary>
    public string DedupeKey { get; set; } = "";

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>索引代次。</summary>
    public int IndexGeneration { get; set; }

    /// <summary>索引代次的重试次数快照（与文档 <c>Attempts</c> 对齐，不是清理失败计数）。</summary>
    public int Attempts { get; set; }

    /// <summary>外部向量清理的连续失败次数；成功清理后清零。</summary>
    public int FailureCount { get; set; }

    /// <summary>向量库提供者标识。</summary>
    public string Provider { get; set; } = "";

    /// <summary>向量集合名。</summary>
    public string CollectionName { get; set; } = "";

    /// <summary>向量维度。</summary>
    public int Dimension { get; set; }

    /// <summary>Embedding 模型标识。</summary>
    public string EmbeddingModelKey { get; set; } = "";

    /// <summary>待清理向量 ID 列表（JSON 数组）。</summary>
    public string VectorIdsJson { get; set; } = "[]";

    /// <summary>清理状态（见 <see cref="AiKnowledgeVectorDeleteStatus"/>）。</summary>
    public string Status { get; set; } = AiKnowledgeVectorDeleteStatus.Pending;

    /// <summary>当前持有清理租约的执行者标识。</summary>
    public string? OwnerId { get; set; }

    /// <summary>清理租约到期时间（UTC）。</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>墓碑保留到期时间（UTC）。</summary>
    public DateTime RetainUntil { get; set; }

    /// <summary>最近一次清理时间（UTC）。</summary>
    public DateTime? LastCleanupAt { get; set; }

    /// <summary>下一次重试时间（UTC）。</summary>
    public DateTime? NextAttemptAt { get; set; }

    /// <summary>最近一次清理错误信息。</summary>
    public string? LastError { get; set; }

    /// <summary>转入死信的时间（UTC）。</summary>
    public DateTime? DeadLetteredAt { get; set; }

    /// <summary>并发版本号。</summary>
    public int? Version { get; set; } = 1;

    /// <summary>抢占墓碑，置为 Deleting 并颁发清理租约。</summary>
    public void Claim(string ownerId, DateTime leaseUntilUtc)
    {
        Status = AiKnowledgeVectorDeleteStatus.Deleting;
        OwnerId = ownerId;
        LeaseUntil = leaseUntilUtc;
        LastError = null;
    }

    /// <summary>本轮清理后仍需保留：回到 Pending 并记录下次重试时间。</summary>
    public void Retain(DateTime cleanedAtUtc, DateTime nextAttemptAtUtc)
    {
        if (Status != AiKnowledgeVectorDeleteStatus.Deleting)
        {
            throw new DomainException("只有正在清理的向量墓碑可以进入保留期");
        }
        Status = AiKnowledgeVectorDeleteStatus.Pending;
        OwnerId = null;
        LeaseUntil = null;
        LastCleanupAt = cleanedAtUtc;
        NextAttemptAt = nextAttemptAtUtc;
        LastError = null;
        FailureCount = 0;
    }

    /// <summary>清理完成：置为 Succeeded 并释放租约。</summary>
    public void Succeed()
    {
        if (Status != AiKnowledgeVectorDeleteStatus.Deleting)
        {
            throw new DomainException("只有正在清理的向量墓碑可以完成");
        }
        Status = AiKnowledgeVectorDeleteStatus.Succeeded;
        OwnerId = null;
        LeaseUntil = null;
        NextAttemptAt = null;
        LastError = null;
        FailureCount = 0;
    }

    /// <summary>
    /// 清理失败：累加失败次数，达到 <paramref name="maxFailures"/> 即转入死信并停止自动重试
    /// （死信只能由人工重置）。返回是否转入死信，供调用方发告警。
    /// </summary>
    public bool Fail(string errorMessage, DateTime nextAttemptAtUtc, DateTime nowUtc, int maxFailures)
    {
        if (Status != AiKnowledgeVectorDeleteStatus.Deleting)
        {
            throw new DomainException("只有正在清理的向量墓碑可以标记失败");
        }
        FailureCount++;
        LastError = errorMessage.Length > MaxErrorLength
            ? errorMessage[..MaxErrorLength]
            : errorMessage;
        OwnerId = null;
        LeaseUntil = null;
        if (FailureCount >= Math.Max(1, maxFailures))
        {
            Status = AiKnowledgeVectorDeleteStatus.DeadLetter;
            NextAttemptAt = null;
            DeadLetteredAt = nowUtc;
            return true;
        }

        Status = AiKnowledgeVectorDeleteStatus.Pending;
        NextAttemptAt = nextAttemptAtUtc;
        return false;
    }

    /// <summary>人工重置死信：回到待清理并清零失败计数，下一轮扫描会重新尝试。</summary>
    public void ResetDeadLetter()
    {
        if (Status != AiKnowledgeVectorDeleteStatus.DeadLetter)
        {
            throw new DomainException("只有死信状态的向量墓碑可以重置");
        }
        Status = AiKnowledgeVectorDeleteStatus.Pending;
        FailureCount = 0;
        DeadLetteredAt = null;
        NextAttemptAt = null;
        LastError = null;
    }
}

/// <summary>向量墓碑清理状态。</summary>
public static class AiKnowledgeVectorDeleteStatus
{
    /// <summary>待清理。</summary>
    public const string Pending = "Pending";

    /// <summary>清理中。</summary>
    public const string Deleting = "Deleting";

    /// <summary>清理成功。</summary>
    public const string Succeeded = "Succeeded";

    /// <summary>死信：清理连续失败已达上限，停止自动重试，等待人工重置。</summary>
    public const string DeadLetter = "DeadLetter";
}
