using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>流程发起范围：目标定义/分类与授权主体分开存储，物理删除。</summary>
public class FlowStartScope : AuditableEntity
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>目标类型（1=定义，5=分类）</summary>
    public int TargetType { get; set; }

    /// <summary>目标 ID</summary>
    public long TargetId { get; set; }

    /// <summary>主体类型（1=全员，2=角色，3=部门，4=用户）</summary>
    public int SubjectType { get; set; }

    /// <summary>主体 ID；全员固定为 0</summary>
    public long SubjectId { get; set; }
}

/// <summary>发起范围写入互斥行：同一目标的全量替换与删除在事务内串行执行。</summary>
public sealed class FlowStartScopeLock
{
    public int TargetType { get; set; }

    public long TargetId { get; set; }
}

/// <summary>发起范围目标类型</summary>
public static class FlowStartScopeTarget
{
    public const int Definition = 1;
    public const int Category = 5;
}

/// <summary>发起范围授权主体类型</summary>
public static class FlowStartScopeSubject
{
    public const int Everyone = 1;
    public const int Role = 2;
    public const int Dept = 3;
    public const int User = 4;
}

/// <summary>发起范围形状规则</summary>
public static class FlowStartScopeRules
{
    public static void EnsureValid(FlowStartScope entity)
    {
        if (entity.TargetType is not (FlowStartScopeTarget.Definition or FlowStartScopeTarget.Category)
            || entity.TargetId <= 0)
        {
            throw new DomainException("发起范围目标无效");
        }
        if (entity.SubjectType is not (FlowStartScopeSubject.Everyone or FlowStartScopeSubject.Role
            or FlowStartScopeSubject.Dept or FlowStartScopeSubject.User))
        {
            throw new DomainException("发起范围主体类型无效");
        }
        if (entity.SubjectType == FlowStartScopeSubject.Everyone)
        {
            entity.SubjectId = 0;
        }
        else if (entity.SubjectId <= 0)
        {
            throw new DomainException("发起范围主体 ID 无效");
        }
    }
}
