using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledgeVectorOutbox : AuditableEntity
{
    public const int MaxErrorLength = 2_000;

    public long Id { get; set; }
    public long TargetId { get; set; }
    public long KnowledgeId { get; set; }
    public long DocumentId { get; set; }
    public int IndexGeneration { get; set; }
    public int Attempts { get; set; }
    public string Status { get; set; } = AiKnowledgeVectorOutboxStatus.Pending;
    public string? OwnerId { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public int? Version { get; set; } = 1;

    public void Claim(string ownerId, DateTime leaseUntilUtc)
    {
        OwnerId = ownerId;
        LeaseUntil = leaseUntilUtc;
        Status = AiKnowledgeVectorOutboxStatus.Upserting;
        LastError = null;
    }

    public void MarkUpserted()
    {
        if (Status != AiKnowledgeVectorOutboxStatus.Upserting)
        {
            throw new DomainException("只有正在同步的向量任务可以确认写入");
        }
        Status = AiKnowledgeVectorOutboxStatus.Upserted;
        OwnerId = null;
        LeaseUntil = null;
        NextAttemptAt = null;
        LastError = null;
    }

    public void Succeed()
    {
        if (Status != AiKnowledgeVectorOutboxStatus.Upserted)
        {
            throw new DomainException("只有已确认写入的向量任务可以完成本地发布");
        }
        Status = AiKnowledgeVectorOutboxStatus.Succeeded;
        OwnerId = null;
        LeaseUntil = null;
        NextAttemptAt = null;
        LastError = null;
    }

    public void Fail(string errorMessage, DateTime nextAttemptAtUtc)
    {
        Status = AiKnowledgeVectorOutboxStatus.Failed;
        OwnerId = null;
        LeaseUntil = null;
        NextAttemptAt = nextAttemptAtUtc;
        LastError = errorMessage.Length > MaxErrorLength
            ? errorMessage[..MaxErrorLength]
            : errorMessage;
    }

    public void Supersede()
    {
        Status = AiKnowledgeVectorOutboxStatus.Superseded;
        OwnerId = null;
        LeaseUntil = null;
        NextAttemptAt = null;
    }
}

public static class AiKnowledgeVectorOutboxStatus
{
    public const string Pending = "Pending";
    public const string Upserting = "Upserting";
    public const string Upserted = "Upserted";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
    public const string Superseded = "Superseded";
}
