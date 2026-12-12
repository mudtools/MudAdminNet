namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>委托代理视图对象</summary>
public class FlowDelegateVo
{
    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>委托人（用户 id）</summary>
    public long DelegatorId { get; set; }

    /// <summary>委托人昵称</summary>
    public string? DelegatorName { get; set; }

    /// <summary>代理人（用户 id）</summary>
    public long DelegateId { get; set; }

    /// <summary>代理人昵称</summary>
    public string? DelegateName { get; set; }

    /// <summary>委托范围类型（ALL/CATEGORY/DEFINITION）</summary>
    public string ScopeType { get; set; } = string.Empty;

    /// <summary>范围 id（ALL 为空）</summary>
    public long? ScopeId { get; set; }

    /// <summary>范围名称（分类名或流程定义名）</summary>
    public string? ScopeName { get; set; }

    /// <summary>生效开始（UTC）</summary>
    public DateTime StartAt { get; set; }

    /// <summary>生效结束（UTC，开区间）</summary>
    public DateTime EndAt { get; set; }

    /// <summary>是否启用（0停用 1启用）</summary>
    public int Enabled { get; set; }

    /// <summary>当前是否处于生效窗口且已启用</summary>
    public bool Active { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }
}

/// <summary>委托代理业务对象（新增/修改）</summary>
public class FlowDelegateBo
{
    /// <summary>主键id（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>委托人（用户 id）</summary>
    public long? DelegatorId { get; set; }

    /// <summary>代理人（用户 id）</summary>
    public long? DelegateId { get; set; }

    /// <summary>委托范围类型（ALL/CATEGORY/DEFINITION）</summary>
    public string? ScopeType { get; set; }

    /// <summary>范围 id（分类/定义）</summary>
    public long? ScopeId { get; set; }

    /// <summary>生效开始</summary>
    public DateTime? StartAt { get; set; }

    /// <summary>生效结束</summary>
    public DateTime? EndAt { get; set; }

    /// <summary>是否启用（0停用 1启用，默认启用）</summary>
    public int? Enabled { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
