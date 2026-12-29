namespace MudAdmin.Modules.AiKnowledge.Domain;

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
