namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 助手回答反馈评级（稳定小写码，前后端共享同一口径）。
/// 一条助手轮次至多一条当前反馈；未反馈为 null。
/// </summary>
public static class AiFeedbackRatings
{
    /// <summary>好评</summary>
    public const string Good = "good";

    /// <summary>差评（可带原因标签与备注）</summary>
    public const string Bad = "bad";

    /// <summary>全部合法取值</summary>
    public static IReadOnlyList<string> All { get; } = [Good, Bad];

    /// <summary>是否合法取值</summary>
    public static bool IsValid(string? value) => value is Good or Bad;
}

/// <summary>
/// 点踩原因标签（稳定码 + 展示文案口径；最多选 3 个）。
/// 标签为枚举常量而非自由录入：未知码一律拒绝，前端文案必须与本处一致。
/// </summary>
public static class AiFeedbackReasons
{
    /// <summary>内容错误</summary>
    public const string Incorrect = "incorrect";

    /// <summary>答非所问</summary>
    public const string Irrelevant = "irrelevant";

    /// <summary>回答不完整</summary>
    public const string Incomplete = "incomplete";

    /// <summary>信息过时</summary>
    public const string Outdated = "outdated";

    /// <summary>引用不匹配</summary>
    public const string CitationMismatch = "citation_mismatch";

    /// <summary>其他</summary>
    public const string Other = "other";

    /// <summary>单条反馈最多选择的原因数量</summary>
    public const int MaxTagsPerFeedback = 3;

    /// <summary>备注最大长度（字符）</summary>
    public const int MaxCommentLength = 200;

    /// <summary>全部合法取值（顺序即默认展示顺序）</summary>
    public static IReadOnlyList<string> All { get; } =
        [Incorrect, Irrelevant, Incomplete, Outdated, CitationMismatch, Other];

    /// <summary>是否合法取值</summary>
    public static bool IsValid(string? value)
        => value is Incorrect or Irrelevant or Incomplete or Outdated or CitationMismatch or Other;
}
