namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>业务应用视图对象。</summary>
public class SysBusinessAppVo
{
    /// <summary>应用ID</summary>
    public long Id { get; set; }

    /// <summary>应用编码（永久唯一）</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>应用名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>负责人用户ID（不构成数据权限）</summary>
    public long OwnerUserId { get; set; }

    /// <summary>状态：draft/published/offline</summary>
    public string Status { get; set; } = SysBusinessAppStatuses.Draft;

    /// <summary>应用描述</summary>
    public string? Description { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>乐观锁版本号</summary>
    public int? Version { get; set; }

    /// <summary>关联菜单ID</summary>
    public IReadOnlyCollection<long> MenuIds { get; set; } = [];

    /// <summary>可见范围</summary>
    public IReadOnlyList<SysBusinessAppScopeVo> Scopes { get; set; } = [];

    /// <summary>当前用户可用的有效入口（仅“我的应用”填充）</summary>
    public SysBusinessAppEntryVo? Entry { get; set; }
}

/// <summary>业务应用新增/修改入参；新增时允许暂不配置可见范围。</summary>
public class SysBusinessAppBo
{
    /// <summary>应用ID（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>应用编码（新增必填，创建后不可修改）</summary>
    public string? Code { get; set; }

    /// <summary>应用名称</summary>
    public string? Name { get; set; }

    /// <summary>负责人用户ID</summary>
    public long? OwnerUserId { get; set; }

    /// <summary>应用描述</summary>
    public string? Description { get; set; }

    /// <summary>状态筛选（draft/published/offline；仅列表查询使用）</summary>
    public string? Status { get; set; }

    /// <summary>可见范围；空集合表示清空</summary>
    public List<SysBusinessAppScopeBo> Scopes { get; set; } = [];

    /// <summary>乐观锁版本号（编辑/状态操作必填）</summary>
    public int? Version { get; set; }
}

/// <summary>业务应用可见范围入参。</summary>
public class SysBusinessAppScopeBo
{
    /// <summary>范围类型：All/Role/Dept/User</summary>
    public string? ScopeType { get; set; }

    /// <summary>角色、部门或用户ID；All 固定传 0</summary>
    public long ScopeId { get; set; }
}

/// <summary>业务应用可见范围视图对象。</summary>
public class SysBusinessAppScopeVo
{
    /// <summary>应用ID</summary>
    public long BusinessAppId { get; set; }

    /// <summary>范围类型：All/Role/Dept/User</summary>
    public string ScopeType { get; set; } = SysBusinessAppScopeTypes.All;

    /// <summary>角色、部门或用户ID；All 为 0</summary>
    public long ScopeId { get; set; }
}

/// <summary>业务应用状态操作入参（发布/下架强 CAS 版本）。</summary>
public class SysBusinessAppVersionBo
{
    /// <summary>乐观锁版本号</summary>
    public int? Version { get; set; }
}

/// <summary>业务应用菜单归属替换入参。</summary>
public class SysBusinessAppMenusBo
{
    /// <summary>完整目标菜单ID集合</summary>
    public IReadOnlyCollection<long> MenuIds { get; set; } = [];

    /// <summary>乐观锁版本号</summary>
    public int? Version { get; set; }
}

/// <summary>我的应用返回的有效业务入口。</summary>
public class SysBusinessAppEntryVo
{
    /// <summary>入口菜单ID</summary>
    public long MenuId { get; set; }

    /// <summary>入口菜单名称</summary>
    public string? MenuName { get; set; }

    /// <summary>入口路由地址</summary>
    public string? Path { get; set; }

    /// <summary>入口组件地址</summary>
    public string? Component { get; set; }

    /// <summary>是否为移动入口</summary>
    public bool Mobile { get; set; }

    /// <summary>入口路由参数（与菜单 QueryParam 一致）</summary>
    public string? QueryParam { get; set; }
}
