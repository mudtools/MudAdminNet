namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>校对增量发布的向量同步进度，独立于主文档向量同步状态。</summary>
public static class AiKnowledgeProofreadSyncStatus
{
    /// <summary>空闲，无待发布的校对任务。</summary>
    public const string Idle = "idle";

    /// <summary>任务已入队，等待执行端拾取。</summary>
    public const string Pending = "pending";

    /// <summary>执行端正在重分块与向量化。</summary>
    public const string Processing = "processing";

    /// <summary>外部向量已写入发件箱，等待切换生效目标。</summary>
    public const string Syncing = "syncing";

    /// <summary>校对发布失败，等待人工重试。</summary>
    public const string Failed = "failed";

    /// <summary>判断是否为已知同步状态。</summary>
    public static bool IsValid(string? value)
        => value is Idle or Pending or Processing or Syncing or Failed;
}
