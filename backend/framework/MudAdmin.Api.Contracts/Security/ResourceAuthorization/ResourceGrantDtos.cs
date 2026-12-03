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

/// <summary>资源动作描述（schema 端点返回，供前端统一授权组件渲染）。</summary>
public sealed class ResourceAccessActionVo
{
    /// <summary>动作位（long 全局序列化为字符串，避免前端精度丢失）。</summary>
    public long Bit { get; set; }

    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>未命中授权行时的兜底策略（None/DataScope/Everyone/ModulePolicy）。</summary>
    public string Fallback { get; set; } = "";
}

/// <summary>资源访问描述符（GET /system/resource-access/schema/{resourceType}）。</summary>
public sealed class ResourceAccessSchemaVo
{
    public string ResourceType { get; set; } = "";

    public string DisplayName { get; set; } = "";

    public IReadOnlyList<ResourceAccessActionVo> Actions { get; set; } = [];

    public IReadOnlyList<int> AllowedSubjects { get; set; } = [];

    /// <summary>授权模式（Additive/Restrictive）。</summary>
    public string GrantMode { get; set; } = "";

    /// <summary>部门主体匹配方式（Exact/SelfAndAncestors）。</summary>
    public string DeptMatch { get; set; } = "";

    public bool OwnerBypass { get; set; }

    public bool SupportsInheritance { get; set; }

    public string ManagePermissionCode { get; set; } = "";

    public static ResourceAccessSchemaVo From(ResourceAccessDescriptor descriptor) => new()
    {
        ResourceType = descriptor.ResourceType,
        DisplayName = descriptor.DisplayName,
        Actions = [.. descriptor.Actions.Select(a => new ResourceAccessActionVo
        {
            Bit = a.Bit,
            Code = a.Code,
            Name = a.Name,
            Fallback = a.Fallback.ToString()
        })],
        AllowedSubjects = [.. descriptor.AllowedSubjects],
        GrantMode = descriptor.GrantMode.ToString(),
        DeptMatch = descriptor.DeptMatch.ToString(),
        OwnerBypass = descriptor.OwnerBypass,
        SupportsInheritance = descriptor.SupportsInheritance,
        ManagePermissionCode = descriptor.ManagePermissionCode
    };
}
