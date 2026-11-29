using MudAdmin.Modules.Workflow.Application;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>发起范围直接配置；空集合表示删除直接配置。</summary>
public sealed class FlowStartScopeBo
{
    public bool AllUsers { get; set; }
    public IReadOnlyList<long> RoleIds { get; set; } = [];
    public IReadOnlyList<long> DeptIds { get; set; } = [];
    public IReadOnlyList<long> UserIds { get; set; } = [];
}

/// <summary>发起范围配置回显。</summary>
public sealed class FlowStartScopeConfigVo
{
    public int TargetType { get; set; }
    public long TargetId { get; set; }
    public bool AllUsers { get; set; }
    public IReadOnlyList<long> RoleIds { get; set; } = [];
    public IReadOnlyList<long> DeptIds { get; set; } = [];
    public IReadOnlyList<long> UserIds { get; set; } = [];
    public IReadOnlyList<FlowStartScopeInheritedVo> Inherited { get; set; } = [];
    public string UnconfiguredPolicy { get; set; } = WorkflowStartScopeOptions.AdminOnly;
}

/// <summary>定义继承的分类发起范围。</summary>
public sealed class FlowStartScopeInheritedVo
{
    public long CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public bool AllUsers { get; set; }
    public IReadOnlyList<long> RoleIds { get; set; } = [];
    public IReadOnlyList<long> DeptIds { get; set; } = [];
    public IReadOnlyList<long> UserIds { get; set; } = [];
}
