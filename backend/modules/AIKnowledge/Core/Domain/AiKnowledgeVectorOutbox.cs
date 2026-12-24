using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>向量同步发件箱：记录一次向量代次的写入与本地发布进度。</summary>
public sealed class AiKnowledgeVectorOutbox : AuditableEntity
{
    /// <summary>错误信息最大长度。</summary>
    public const int MaxErrorLength = 2_000;

    /// <summary>发件箱主键。</summary>
    public long Id { get; set; }

    /// <summary>目标向量库主键。</summary>
    public long TargetId { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>索引代次。</summary>
    public int IndexGeneration { get; set; }

    /// <summary>同步尝试次数。</summary>
    public int Attempts { get; set; }

    /// <summary>同步状态（见 <see cref="AiKnowledgeVectorOutboxStatus"/>）。</summary>
    public string Status { get; set; } = AiKnowledgeVectorOutboxStatus.Pending;

    /// <summary>当前持有同步租约的执行者标识。</summary>
    public string? OwnerId { get; set; }

    /// <summary>同步租约到期时间（UTC）。</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>下一次重试时间（UTC）。</summary>
    public DateTime? NextAttemptAt { get; set; }

    /// <summary>最近一次同步错误信息。</summary>
    public string? LastError { get; set; }

    /// <summary>发布模式（见 <see cref="AiKnowledgeVectorPublishMode"/>）。</summary>
    public string PublishMode { get; set; } = AiKnowledgeVectorPublishMode.Index;

    /// <summary>校对发布模式关联的任务主键；普通索引模式为 <c>null</c>。</summary>
    public long? ProofreadTaskId { get; set; }

    /// <summary>并发版本号。</summary>
    public int? Version { get; set; } = 1;

    /// <summary>抢占同步任务，置为 Upserting 并颁发租约。</summary>
    public void Claim(string ownerId, DateTime leaseUntilUtc)
    {
        OwnerId = ownerId;
        LeaseUntil = leaseUntilUtc;
        Status = AiKnowledgeVectorOutboxStatus.Upserting;
        LastError = null;
    }

    /// <summary>确认向量已写入外部库，置为 Upserted 并释放租约。</summary>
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

    /// <summary>完成本地发布，置为 Succeeded 并释放租约。</summary>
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

    /// <summary>同步失败：置为 Failed 并记录错误与下次重试时间。</summary>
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

    /// <summary>任务被更新代次取代，置为 Superseded 并释放租约。</summary>
    public void Supersede()
    {
        Status = AiKnowledgeVectorOutboxStatus.Superseded;
        OwnerId = null;
        LeaseUntil = null;
        NextAttemptAt = null;
    }
}

/// <summary>向量同步发件箱发布模式：普通索引或人工校对增量。</summary>
public static class AiKnowledgeVectorPublishMode
{
    /// <summary>普通索引代次。</summary>
    public const string Index = "index";

    /// <summary>人工校对增量代次，走独立的任务校验与非阻断切换分支。</summary>
    public const string Proofread = "proofread";
}

/// <summary>向量同步发件箱状态。</summary>
public static class AiKnowledgeVectorOutboxStatus
{
    /// <summary>待同步。</summary>
    public const string Pending = "Pending";

    /// <summary>正在写入外部向量库。</summary>
    public const string Upserting = "Upserting";

    /// <summary>外部库写入已确认，待本地发布。</summary>
    public const string Upserted = "Upserted";

    /// <summary>同步完成。</summary>
    public const string Succeeded = "Succeeded";

    /// <summary>同步失败，等待重试。</summary>
    public const string Failed = "Failed";

    /// <summary>已被新代次取代。</summary>
    public const string Superseded = "Superseded";
}
