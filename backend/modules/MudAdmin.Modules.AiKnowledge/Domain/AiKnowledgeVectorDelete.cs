using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledgeVectorDelete : AuditableEntity
{
    public const int MaxErrorLength = 2_000;

    public long Id { get; set; }
    public string DedupeKey { get; set; } = "";
    public long KnowledgeId { get; set; }
    public long DocumentId { get; set; }
    public int IndexGeneration { get; set; }
    public int Attempts { get; set; }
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
    }

    public void Fail(string errorMessage, DateTime nextAttemptAtUtc)
    {
        Status = AiKnowledgeVectorDeleteStatus.Pending;
        OwnerId = null;
        LeaseUntil = null;
        NextAttemptAt = nextAttemptAtUtc;
        LastError = errorMessage.Length > MaxErrorLength
            ? errorMessage[..MaxErrorLength]
            : errorMessage;
    }
}

public static class AiKnowledgeVectorDeleteStatus
{
    public const string Pending = "Pending";
    public const string Deleting = "Deleting";
    public const string Succeeded = "Succeeded";
}
