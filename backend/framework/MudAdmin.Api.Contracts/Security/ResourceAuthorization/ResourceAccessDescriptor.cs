namespace MudAdmin.Api.Contracts.Security.ResourceAuthorization;

/// <summary>资源授权主体类型（跨模块统一编码，写入 sys_resource_grant.subject_type）。</summary>
public static class ResourceGrantSubjects
{
    /// <summary>全员（subject_id 固定 0）</summary>
    public const int Everyone = 1;

    /// <summary>用户</summary>
    public const int User = 2;

    /// <summary>部门</summary>
    public const int Dept = 3;

    /// <summary>角色</summary>
    public const int Role = 4;

    public static bool IsValid(int subjectType)
        => subjectType is Everyone or User or Dept or Role;
}

/// <summary>授权模式：Additive=授权只做加法；Restrictive=一旦配置，只允许被授权主体。</summary>
public enum ResourceGrantMode
{
    Additive = 0,
    Restrictive = 1
}

/// <summary>部门主体的匹配方式。</summary>
public enum ResourceDeptMatch
{
    /// <summary>仅本部门</summary>
    Exact = 0,

    /// <summary>本部门及其上级链</summary>
    SelfAndAncestors = 1
}

/// <summary>单个动作未命中授权行时的兜底策略（由模块壳解析）。</summary>
public enum ResourceActionFallback
{
    None = 0,
    DataScope = 1,
    Everyone = 2,
    ModulePolicy = 3
}

/// <summary>单个动作声明：动作位、动作码、展示名与兜底策略。</summary>
public sealed record ResourceActionDescriptor(
    long Bit,
    string Code,
    string Name,
    ResourceActionFallback Fallback);

/// <summary>
/// 资源访问描述符：模块声明资源类型、动作位、可选主体、授权模式、部门匹配、所有者放行与继承能力。
/// 内核只按描述符求值，不写死任何模块规则。多实例注册，只能按集合消费。
/// </summary>
public sealed record ResourceAccessDescriptor(
    string ResourceType,
    string DisplayName,
    IReadOnlyList<ResourceActionDescriptor> Actions,
    IReadOnlyList<int> AllowedSubjects,
    ResourceGrantMode GrantMode,
    ResourceDeptMatch DeptMatch,
    bool OwnerBypass,
    bool SupportsInheritance,
    string ManagePermissionCode)
{
    /// <summary>全部动作位掩码。</summary>
    public long AllActionBits
    {
        get
        {
            var mask = 0L;
            foreach (var action in Actions)
            {
                mask |= action.Bit;
            }
            return mask;
        }
    }
}

/// <summary>单条授权项（主体 + 动作位并集）。</summary>
public sealed record ResourceGrantItem(int SubjectType, long SubjectId, long Actions);

/// <summary>继承解析目标（资源类型 + 资源主键），可跨资源类型。</summary>
public sealed record ResourceGrantTarget(string ResourceType, long ResourceId);

/// <summary>求值上下文：仅由后端根据当前登录用户实时构建，前端传入的主体不参与鉴权。</summary>
public sealed record ResourceAccessContext(
    long? UserId,
    bool IsSuperAdmin,
    IReadOnlyCollection<long> RoleIds,
    long? DeptId,
    IReadOnlyCollection<long> DeptChainIds,
    long? OwnerId);

/// <summary>批量求值结果：Configured=目标集合内存在任何授权行；Granted=命中且动作位包含请求动作。</summary>
public sealed record ResourceGrantDecision(
    bool Configured,
    bool Granted,
    long GrantedActions);
