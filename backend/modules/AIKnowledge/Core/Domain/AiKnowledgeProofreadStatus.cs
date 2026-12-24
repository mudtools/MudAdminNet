namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>人工校对生效状态：无校对 / 草稿或存在未发布修改 / 已生效。</summary>
public static class AiKnowledgeProofreadStatus
{
    /// <summary>未开启人工校对。</summary>
    public const string None = "none";

    /// <summary>存在草稿或已发布基础上又有未发布修改。</summary>
    public const string Draft = "draft";

    /// <summary>已发布的人工校对正在索引中生效。</summary>
    public const string Active = "active";

    /// <summary>判断是否为已知校对状态。</summary>
    public static bool IsValid(string? value)
        => value is None or Draft or Active;
}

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

/// <summary>校对发布任务状态机取值。</summary>
public static class AiKnowledgeOcrPublishTaskStatus
{
    /// <summary>待执行。</summary>
    public const string Pending = "pending";

    /// <summary>执行端处理中并持有租约。</summary>
    public const string Processing = "processing";

    /// <summary>外部向量已写发件箱，等待向量同步任务切换目标。</summary>
    public const string VectorSyncing = "vector_syncing";

    /// <summary>已切换生效（终态）。</summary>
    public const string Succeeded = "succeeded";

    /// <summary>执行失败（终态，可重新发起任务）。</summary>
    public const string Failed = "failed";

    /// <summary>被更新的校对任务或普通重跑取代（终态）。</summary>
    public const string Superseded = "superseded";

    /// <summary>判断是否为已知任务状态。</summary>
    public static bool IsValid(string? value)
        => value is Pending or Processing or VectorSyncing or Succeeded or Failed or Superseded;
}

/// <summary>校对发布任务模式。</summary>
public static class AiKnowledgeOcrPublishMode
{
    /// <summary>应用人工校对载荷。</summary>
    public const string Correction = "correction";

    /// <summary>恢复为机器原文。</summary>
    public const string Restore = "restore";

    /// <summary>判断是否为已知发布模式。</summary>
    public static bool IsValid(string? value) => value is Correction or Restore;
}
