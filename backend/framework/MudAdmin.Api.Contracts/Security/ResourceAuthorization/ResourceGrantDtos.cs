namespace MudAdmin.Api.Contracts.Security.ResourceAuthorization;

/// <summary>授权项请求体。</summary>
public sealed class ResourceGrantItemBo
{
    public int SubjectType { get; set; }
    public long SubjectId { get; set; }
    public long Actions { get; set; }
}

/// <summary>全量保存授权请求体。</summary>
public sealed class SaveResourceGrantsBo
{
    /// <summary>资源版本（有版本 CAS 的模块必填；无版本资源传 0 表示不校验）。</summary>
    public int Version { get; set; }

    public IReadOnlyList<ResourceGrantItemBo> Items { get; set; } = [];
}

/// <summary>授权项回显。</summary>
public sealed class ResourceGrantItemVo
{
    public int SubjectType { get; set; }
    public long SubjectId { get; set; }
    public long Actions { get; set; }
}

/// <summary>只读继承分组（如流程分类对流程定义的继承）。</summary>
public sealed class ResourceGrantInheritedGroupVo
{
    public long GroupId { get; set; }
    public string? GroupName { get; set; }
    public IReadOnlyList<ResourceGrantItemVo> Items { get; set; } = [];
}

/// <summary>授权配置回显。</summary>
public sealed class ResourceGrantConfigVo
{
    public string ResourceType { get; set; } = "";
    public long ResourceId { get; set; }
    public int Version { get; set; }
    public IReadOnlyList<ResourceGrantItemVo> Items { get; set; } = [];
    public IReadOnlyList<ResourceGrantInheritedGroupVo> Inherited { get; set; } = [];
}
