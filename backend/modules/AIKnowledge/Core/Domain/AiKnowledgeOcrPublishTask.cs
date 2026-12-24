using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 非阻断校对发布任务：独立于主索引状态机的重分块与向量切换单元。
/// </summary>
public sealed class AiKnowledgeOcrPublishTask : AuditableEntity
{
    /// <summary>默认最大尝试次数，对齐文档索引重试语义。</summary>
    public const int DefaultMaxAttempts = 3;

    /// <summary>运行标识列宽（无连字符 GUID）。</summary>
    public const int MaxRunIdLength = 64;

    /// <summary>模式列宽。</summary>
    public const int MaxModeLength = 16;

    /// <summary>状态列宽。</summary>
    public const int MaxStatusLength = 24;

    /// <summary>任务主键；雪花 ID 单调递增，可直接判断新旧任务。</summary>
    public long Id { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>来源校对稿主键。</summary>
    public long CorrectionId { get; set; }

    /// <summary>触发发布时的校对稿版本号。</summary>
    public int CorrectionVersion { get; set; }

    /// <summary>任务模式（见 <see cref="AiKnowledgeOcrPublishMode"/>）。</summary>
    public string Mode { get; set; } = AiKnowledgeOcrPublishMode.Correction;

    /// <summary>任务状态（见 <see cref="AiKnowledgeOcrPublishTaskStatus"/>）。</summary>
    public string Status { get; set; } = AiKnowledgeOcrPublishTaskStatus.Pending;

    /// <summary>本次投入分块的人工载荷哈希；恢复机器原文为 <c>"none"</c>。</summary>
    public string PayloadHash { get; set; } = "";

    /// <summary>准备发布阶段算好的最终索引摘要；内置向量切换时直接落库。</summary>
    public string? PublishDigest { get; set; }

    /// <summary>任务开始执行时读到的已发布目标主键，作为非阻断切换的 CAS 基准。</summary>
    public long? BaseTargetId { get; set; }

    /// <summary>本次计划产出的新代次。</summary>
    public int TargetGeneration { get; set; }

    /// <summary>任务执行时依据的源文件 SHA256。</summary>
    public string SourceSha256 { get; set; } = "";

    /// <summary>执行尝试次数；每次抢占递增。</summary>
    public int Attempts { get; set; }

    /// <summary>最大尝试次数。</summary>
    public int MaxAttempts { get; set; } = DefaultMaxAttempts;

    /// <summary>租约到期时间（UTC）。</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>本次运行标识。</summary>
    public string? LastRunId { get; set; }

    /// <summary>最近一次失败原因。</summary>
    public string? LastError { get; set; }

    /// <summary>并发版本号。</summary>
    public int? Version { get; set; } = 1;

    /// <summary>新建校对发布任务并校验标识、模式与载荷哈希。</summary>
    public static AiKnowledgeOcrPublishTask Create(long documentId, long knowledgeId, long correctionId,
        int correctionVersion, string mode, string payloadHash, int targetGeneration, string sourceSha256,
        long? baseTargetId = null, int maxAttempts = DefaultMaxAttempts)
    {
        if (documentId <= 0 || knowledgeId <= 0 || correctionId <= 0 || correctionVersion < 1)
        {
            throw new DomainException("校对发布任务标识无效");
        }
        if (!AiKnowledgeOcrPublishMode.IsValid(mode))
        {
            throw new DomainException($"未知的校对发布模式：{mode}");
        }
        if (targetGeneration < 1)
        {
            throw new DomainException("校对发布目标代次无效");
        }
        if (string.IsNullOrWhiteSpace(sourceSha256) || sourceSha256.Length > AiKnowledgeOcrSnapshot.MaxHashLength)
        {
            throw new DomainException("校对发布任务源文件哈希不能为空且不能超过 64 个字符");
        }
        if (maxAttempts < 1)
        {
            throw new DomainException("校对发布任务最大尝试次数无效");
        }
        return new AiKnowledgeOcrPublishTask
        {
            DocumentId = documentId,
            KnowledgeId = knowledgeId,
            CorrectionId = correctionId,
            CorrectionVersion = correctionVersion,
            Mode = mode,
            PayloadHash = NormalizeHash(payloadHash, AiKnowledgeOcrSnapshot.MaxHashLength),
            BaseTargetId = baseTargetId,
            TargetGeneration = targetGeneration,
            SourceSha256 = sourceSha256.Trim(),
            MaxAttempts = maxAttempts,
            Version = 1
        };
    }

    /// <summary>抢占任务：置处理中并颁发租约；处理中任务仅在租约已过期时可被重新抢占。</summary>
    public void Claim(int attempts, string runId, DateTime nowUtc, DateTime leaseUntilUtc)
    {
        var reclaimable = Status == AiKnowledgeOcrPublishTaskStatus.Pending
            || (Status == AiKnowledgeOcrPublishTaskStatus.Processing && LeaseUntil <= nowUtc);
        if (!reclaimable)
        {
            throw new DomainException("校对任务已被抢占或已终结");
        }
        Status = AiKnowledgeOcrPublishTaskStatus.Processing;
        Attempts = attempts;
        LastRunId = runId;
        LeaseUntil = leaseUntilUtc;
        LastError = null;
    }

    /// <summary>外部向量已写入发件箱：转入待切换并释放任务租约，避免兜底任务重复执行。</summary>
    public void MarkVectorSyncing()
    {
        if (Status != AiKnowledgeOcrPublishTaskStatus.Processing)
        {
            throw new DomainException("只有处理中的校对任务可以转入向量同步");
        }
        Status = AiKnowledgeOcrPublishTaskStatus.VectorSyncing;
        LeaseUntil = null;
    }

    /// <summary>校对结果已切换生效，收口为成功终态。</summary>
    public void Succeed()
    {
        if (Status is not (AiKnowledgeOcrPublishTaskStatus.Processing
            or AiKnowledgeOcrPublishTaskStatus.VectorSyncing))
        {
            throw new DomainException("只有处理中或待同步的校对任务可以收口成功");
        }
        Status = AiKnowledgeOcrPublishTaskStatus.Succeeded;
        LeaseUntil = null;
        LastError = null;
    }

    /// <summary>任务失败：收口为失败终态并按列宽记录原因。</summary>
    public void Fail(string errorMessage)
    {
        Status = AiKnowledgeOcrPublishTaskStatus.Failed;
        LeaseUntil = null;
        LastError = errorMessage.Length > AiKnowledgeDocument.MaxErrorLength
            ? errorMessage[..AiKnowledgeDocument.MaxErrorLength]
            : errorMessage;
    }

    /// <summary>任务被更新的校对任务或普通重跑取代，收口为被取代终态。</summary>
    public void Supersede()
    {
        Status = AiKnowledgeOcrPublishTaskStatus.Superseded;
        LeaseUntil = null;
        LastError = null;
    }

    /// <summary>规范化载荷哈希；空白输入按未应用校对处理为空串。</summary>
    private static string NormalizeHash(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
