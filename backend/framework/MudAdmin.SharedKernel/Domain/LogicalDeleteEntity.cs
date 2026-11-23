namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 逻辑删除实体基类（del_flag：0 存在 / 1 删除；FreeSql 全局过滤器统一挂载）
/// </summary>
public abstract class LogicalDeleteEntity : AuditableEntity
{
    /// <summary>删除标志（0代表存在 1代表删除）</summary>
    public string? DelFlag { get; set; } = "0";
}
