using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledgeVectorDelete : AuditableEntity
{
    public const int MaxErrorLength = 2_000;

    /// <summary>清理失败次数上限；达到后转入死信，不再参与自动重试。</summary>
    public const int MaxDeleteFailures = 10;

    public long Id { get; set; }
    public string DedupeKey { get; set; } = "";
    public long KnowledgeId { get; set; }
    public long DocumentId { get; set; }
    public int IndexGeneration { get; set; }

    /// <summary>索引代次的重试次数快照（与文档 <c>Attempts</c> 对齐，不是清理失败计数）。</summary>
    public int Attempts { get; set; }

    /// <summary>外部向量清理的连续失败次数；成功清理后清零。</summary>
    public int FailureCount { get; set; }

    public string Provider { get; set; } = "";
    public string CollectionName { get; set; } = "";
    public int Dimension { get; set; }
    public string EmbeddingModelKey { get; set; } = "";
    public string VectorIdsJson { get; set; } = "[]";
    public string Status { get; set; } = AiKnowledgeVectorDeleteStatus.Pending;
    public string? OwnerId { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime RetainUntil { get; set; }
    public DateTime? LastCleanupAt { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public DateTime? DeadLetteredAt { get; set; }
    public int? Version { get; set; } = 1;

    public void Claim(string ownerId, DateTime leaseUntilUtc)
    {
        Status = AiKnowledgeVectorDeleteStatus.Deleting;
        OwnerId = ownerId;
        LeaseUntil = leaseUntilUtc;
        LastError = null;
    }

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

public static class AiKnowledgeVectorDeleteStatus
{
    public const string Pending = "Pending";
    public const string Deleting = "Deleting";
    public const string Succeeded = "Succeeded";

    /// <summary>死信：清理连续失败已达上限，停止自动重试，等待人工重置。</summary>
    public const string DeadLetter = "DeadLetter";
}
