using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;

/// <summary>
/// 统一资源授权行（sys_resource_grant）：资源类型 + 资源主键 + 主体 + 动作位并集。
/// 物理删除、全量替换；不存拒绝行、优先级与版本。
/// </summary>
public sealed class ResourceGrant : AuditableEntity
{
    public long Id { get; set; }

    /// <summary>资源类型（如 document、workflow:definition）</summary>
    public string ResourceType { get; set; } = "";

    /// <summary>资源主键</summary>
    public long ResourceId { get; set; }

    /// <summary>主体类型（1=全员，2=用户，3=部门，4=角色）</summary>
    public int SubjectType { get; set; }

    /// <summary>主体 ID；全员固定为 0</summary>
    public long SubjectId { get; set; }

    /// <summary>动作位掩码（按资源类型独立定义）</summary>
    public long Actions { get; set; }
}
