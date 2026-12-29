namespace MudAdmin.Modules.AiKnowledge.Domain;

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
