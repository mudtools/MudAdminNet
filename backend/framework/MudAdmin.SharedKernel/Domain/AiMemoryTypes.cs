namespace MudAdmin.SharedKernel.Domain;


/// <summary>
/// 智能体长期记忆类型（稳定小写码，前端无需做数字/字符串转换）。
/// 类型创建后不可修改；新增取值必须同步服务端校验与前端展示。
/// </summary>
public static class AiMemoryTypes
{
    /// <summary>偏好（回答风格、语言、格式等）</summary>
    public const string Preference = "preference";

    /// <summary>稳定事实（用户身份、组织、习惯等）</summary>
    public const string Fact = "fact";

    /// <summary>任务/约束（本轮任务的目标与限制）</summary>
    public const string Task = "task";

    /// <summary>其他</summary>
    public const string Other = "other";

    /// <summary>短期记忆（一次性事实；写入必须带过期时间，1 小时–7 天）</summary>
    public const string ShortTerm = "short_term";

    /// <summary>用户指正（可被 delete_memory 优先清理）</summary>
    public const string Feedback = "feedback";

    /// <summary>全部合法取值</summary>
    public static IReadOnlyList<string> All { get; } =
        [Preference, Fact, Task, Other, ShortTerm, Feedback];

    /// <summary>是否合法取值</summary>
    public static bool IsValid(string? value)
        => value is Preference or Fact or Task or Other or ShortTerm or Feedback;
}