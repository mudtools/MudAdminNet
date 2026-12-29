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
