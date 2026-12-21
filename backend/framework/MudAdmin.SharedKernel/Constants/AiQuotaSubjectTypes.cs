namespace MudAdmin.SharedKernel.Constants;

/// <summary>AI 额度主体类型（sys_ai_quota_assignment.subject_type 持久化取值；
/// 与 MudAdmin.Api.Contracts.Ai.AiQuotaSubjectType 枚举成员同名同义）。</summary>
public static class AiQuotaSubjectTypes
{
    /// <summary>用户级（直配，永远优先）</summary>
    public const string User = "User";

    /// <summary>部门级（沿部门链就近命中）</summary>
    public const string Dept = "Dept";

    /// <summary>角色级（多角色按维度取严）</summary>
    public const string Role = "Role";

    /// <summary>全局默认主体</summary>
    public const string Global = "Global";
}
