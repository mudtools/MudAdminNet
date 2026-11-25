namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 委托代理（flow_delegate）：有效期内委托人收到的待办自动转给代理人。
/// 与单任务「委派」不同，本表按时间段与流程范围批量生效，任务创建时替换办理人并保留委托关系可追溯。
/// 表由 FreeSql CodeFirst 按显式映射自动同步创建。
/// </summary>
public class FlowDelegation : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>委托人（用户 id）</summary>
    public long DelegatorId { get; set; }

    /// <summary>代理人（用户 id）</summary>
    public long DelegateId { get; set; }

    /// <summary>委托范围类型（ALL/CATEGORY/DEFINITION，见 <see cref="WorkflowDelegateScope"/>）</summary>
    public string ScopeType { get; set; } = WorkflowDelegateScope.All;

    /// <summary>范围 id（ALL 为空；CATEGORY 为分类 id；DEFINITION 为定义 id）</summary>
    public long? ScopeId { get; set; }

    /// <summary>生效开始（UTC）</summary>
    public DateTime StartAt { get; set; }

    /// <summary>生效结束（UTC，开区间）</summary>
    public DateTime EndAt { get; set; }

    /// <summary>是否启用（0停用 1启用）</summary>
    public int Enabled { get; set; } = 1;

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>委托范围类型</summary>
public static class WorkflowDelegateScope
{
    /// <summary>全部流程</summary>
    public const string All = "ALL";

    /// <summary>指定分类</summary>
    public const string Category = "CATEGORY";

    /// <summary>指定流程定义</summary>
    public const string Definition = "DEFINITION";

    /// <summary>全部范围（前端下拉与校验共用）</summary>
    public static readonly string[] Types = [All, Category, Definition];

    /// <summary>规范化为大写；空值回落 ALL</summary>
    public static string Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? All : value.Trim().ToUpperInvariant();
}

/// <summary>
/// 委托人写入互斥行（flow_delegate_lock）：同一委托人的委托新增/启用/改期在事务内串行，
/// 用于消除时间窗“先查后插”竞态，同时保留同一委托人允许配置多个不重叠时间窗的语义。
/// </summary>
public sealed class FlowDelegateLock
{
    /// <summary>委托人用户 id</summary>
    public long DelegatorId { get; set; }
}

/// <summary>委托代理规则：委托人/代理人、范围与时间窗的形状校验</summary>
public static class FlowDelegateRules
{
    /// <summary>备注长度上限</summary>
    public const int MaxRemarkLength = 200;

    /// <summary>校验实体，失败抛业务异常（中文文案）</summary>
    public static void EnsureValid(FlowDelegation entity)
    {
        if (entity.DelegatorId <= 0)
        {
            throw new DomainException("委托人不能为空");
        }
        if (entity.DelegateId <= 0)
        {
            throw new DomainException("代理人不能为空");
        }
        if (entity.DelegatorId == entity.DelegateId)
        {
            throw new DomainException("委托人不能委托给自己");
        }

        var scope = WorkflowDelegateScope.Normalize(entity.ScopeType);
        if (!WorkflowDelegateScope.Types.Contains(scope))
        {
            throw new DomainException($"委托范围类型[{entity.ScopeType}]不支持");
        }
        if (scope == WorkflowDelegateScope.All)
        {
            entity.ScopeId = null;
        }
        else if (entity.ScopeId is not > 0)
        {
            throw new DomainException(scope == WorkflowDelegateScope.Category ? "请选择委托的流程分类" : "请选择委托的流程定义");
        }
        entity.ScopeType = scope;

        if (entity.StartAt >= entity.EndAt)
        {
            throw new DomainException("委托开始时间必须早于结束时间");
        }

        entity.Remark = string.IsNullOrWhiteSpace(entity.Remark) ? null : entity.Remark.Trim();
        if (entity.Remark is { Length: > MaxRemarkLength })
        {
            throw new DomainException($"备注不能超过 {MaxRemarkLength} 个字符");
        }

        entity.Enabled = entity.Enabled == 0 ? 0 : 1;
    }
}
