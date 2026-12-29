namespace MudAdmin.Modules.AiKnowledge.Domain;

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
