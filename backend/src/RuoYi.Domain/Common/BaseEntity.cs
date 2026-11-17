namespace RuoYi.Domain.Common;

/// <summary>
/// 审计基类（对应源 BaseEntity 的 create_dept/create_by/create_time/update_by/update_time）。
/// 自动填充由 FreeSql Aop.CurdBefore 统一注入（Persistence/AuditAop），不在此处赋值。
/// </summary>
public abstract class AuditableEntity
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

/// <summary>
/// 逻辑删除实体基类（del_flag：0 存在 / 1 删除；FreeSql 全局过滤器统一挂载）
/// </summary>
public abstract class LogicalDeleteEntity : AuditableEntity
{
    /// <summary>删除标志（0代表存在 1代表删除）</summary>
    public string? DelFlag { get; set; } = "0";
}

/// <summary>主键类型统一约定：系统中的业务主键均为雪花 long</summary>
public interface IKeyedEntity<out TKey>
{
    TKey Id { get; }
}