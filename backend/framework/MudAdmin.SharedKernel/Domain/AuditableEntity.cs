namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 审计基类（对应源 BaseEntity 的 create_dept/create_by/create_time/update_by/update_time）。
/// 自动填充由 FreeSql Aop.CurdBefore 统一注入（Persistence/AuditAop），不在此处赋值。
/// </summary>
public abstract class AuditableEntity : EntityBase
{
    /// <summary>创建部门</summary>
    public long? CreateDept { get; set; }

    /// <summary>创建者</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新者</summary>
    public long? UpdateBy { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }
}
