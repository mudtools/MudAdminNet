using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.AI;

/// <summary>
/// AI 额度绑定（sys_ai_quota_assignment）：「主体 × 模型 → 策略」的对应关系。
/// <para>
/// 主体为用户 / 部门 / 角色 / 全局默认，执行与计数主体始终是人；
/// 角色与部门只决定「这个人拿到的上限值」。<c>Global</c> 主体 ID 固定 0；
/// <c>ModelKey</c> 为空串表示该主体的全部模型通配（不用 null，规避 NULL 唯一索引歧义）。
/// </para>
/// </summary>
public class SysAiQuotaAssignment : AuditableEntity, IAggregateRoot
{
    /// <summary>用户主体（取值统一走 SharedKernel AiQuotaSubjectTypes）</summary>
    public const string UserSubjectType = AiQuotaSubjectTypes.User;

    /// <summary>部门主体</summary>
    public const string DeptSubjectType = AiQuotaSubjectTypes.Dept;

    /// <summary>角色主体</summary>
    public const string RoleSubjectType = AiQuotaSubjectTypes.Role;

    /// <summary>全局默认主体</summary>
    public const string GlobalSubjectType = AiQuotaSubjectTypes.Global;

    /// <summary>主体类型最大长度</summary>
    public const int MaxSubjectTypeLength = 16;

    /// <summary>模型标识最大长度（与 <see cref="SysAiModel.MaxModelKeyLength"/> 对齐）</summary>
    public const int MaxModelKeyLength = SysAiModel.MaxModelKeyLength;

    /// <summary>全局默认主体的固定 ID</summary>
    public const long GlobalSubjectId = 0;

    /// <summary>通配模型的存储值（空串）</summary>
    public const string WildcardModelKey = "";

    /// <summary>全部主体类型</summary>
    public static readonly string[] SubjectTypes =
        [UserSubjectType, DeptSubjectType, RoleSubjectType, GlobalSubjectType];

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>指向的额度策略</summary>
    public long PolicyId { get; set; }

    /// <summary>主体类型（User / Dept / Role / Global）</summary>
    public string SubjectType { get; set; } = UserSubjectType;

    /// <summary>主体 ID（Global 固定 0；其余为用户/部门/角色 ID）</summary>
    public long SubjectId { get; set; }

    /// <summary>模型标识；空串 = 全部模型通配</summary>
    public string ModelKey { get; set; } = WildcardModelKey;

    /// <summary>是否全局默认主体</summary>
    public bool IsGlobal => string.Equals(SubjectType, GlobalSubjectType, StringComparison.Ordinal);

    /// <summary>是否全部模型通配</summary>
    public bool IsWildcard => string.IsNullOrEmpty(ModelKey);

    /// <summary>新增绑定（主体存在性与唯一性由用例层校验）</summary>
    public static SysAiQuotaAssignment Create(long policyId, string? subjectType, long subjectId, string? modelKey)
    {
        var assignment = new SysAiQuotaAssignment();
        assignment.Update(policyId, subjectType, subjectId, modelKey);
        return assignment;
    }

    /// <summary>修改绑定：主体与模型参与唯一索引，创建后不允许改动，只允许换策略</summary>
    public void ChangePolicy(long policyId)
    {
        if (policyId <= 0)
        {
            throw new DomainException("额度策略 ID 必须大于 0");
        }

        PolicyId = policyId;
    }

    /// <summary>主体类型归一：仅支持 User / Dept / Role / Global</summary>
    public static string NormalizeSubjectType(string? subjectType)
    {
        var value = subjectType?.Trim();
        if (value is UserSubjectType or DeptSubjectType or RoleSubjectType or GlobalSubjectType)
        {
            return value;
        }

        throw new DomainException("额度主体类型仅支持 User / Dept / Role / Global");
    }

    /// <summary>模型标识归一：null/空白 → 通配空串；超长拒绝（与模型标识同一口径）</summary>
    public static string NormalizeModelKey(string? modelKey)
    {
        var trimmed = modelKey?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return WildcardModelKey;
        }

        if (trimmed.Length > MaxModelKeyLength)
        {
            throw new DomainException($"模型标识不能超过 {MaxModelKeyLength} 个字符");
        }

        return trimmed;
    }

    private void Update(long policyId, string? subjectType, long subjectId, string? modelKey)
    {
        if (policyId <= 0)
        {
            throw new DomainException("额度策略 ID 必须大于 0");
        }

        var type = NormalizeSubjectType(subjectType);
        if (string.Equals(type, GlobalSubjectType, StringComparison.Ordinal))
        {
            if (subjectId != GlobalSubjectId)
            {
                throw new DomainException("全局默认主体的 ID 必须为 0");
            }
        }
        else if (subjectId <= 0)
        {
            throw new DomainException("额度主体 ID 必须大于 0");
        }

        PolicyId = policyId;
        SubjectType = type;
        SubjectId = subjectId;
        ModelKey = NormalizeModelKey(modelKey);
    }
}
