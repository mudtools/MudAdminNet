namespace MudAdmin.Modules.AiKnowledge.Domain;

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
