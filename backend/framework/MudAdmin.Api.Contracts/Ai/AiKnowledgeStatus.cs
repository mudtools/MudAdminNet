namespace MudAdmin.Api.Contracts.Ai;

public static class AiKnowledgeStatus
{
    public const string Enabled = "0";
    public const string Disabled = "1";
}

public static class AiKnowledgeDocumentStatus
{
    public const string Pending = "Pending";
    public const string Processing = "Processing";
    public const string Ready = "Ready";
    public const string Failed = "Failed";

    /// <summary>用户主动取消索引（终态）；可重新索引。取消中的过渡态由 <c>Processing + CancelRequested</c> 派生。</summary>
    public const string Cancelled = "Cancelled";
}

public static class AiKnowledgeVectorSyncStatus
{
    public const string Pending = "Pending";
    public const string Syncing = "Syncing";
    public const string Synced = "Synced";
    public const string Failed = "Failed";
}
