using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>菜单视图对象（字段与响应契约 1:1）；children 默认空集合。</summary>
public class SysMenuVo
{
    public long MenuId { get; set; }

    public string? MenuName { get; set; }

    /// <summary>国际化键（内置菜单使用；为空表示按中文菜单名展示）</summary>
    public string? I18nKey { get; set; }

    public long ParentId { get; set; }

    public int OrderNum { get; set; }

    public string? Path { get; set; }

    public string? Component { get; set; }

    public string? QueryParam { get; set; }

    /// <summary>是否为外链（Y是 N否）</summary>
    public string? IsFrame { get; set; }

    /// <summary>是否缓存（Y缓存 N不缓存）</summary>
    public string? IsCache { get; set; }

    /// <summary>菜单类型（M目录 C菜单 F按钮）</summary>
    public string? MenuType { get; set; }

    /// <summary>显示状态（0显示 1隐藏）</summary>
    public string? Visible { get; set; }

    /// <summary>菜单状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    public string? Perms { get; set; }

    public string? Icon { get; set; }

    public string? ActiveMenu { get; set; }

    public string? Ext { get; set; }

    public long? CreateDept { get; set; }

    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>所属域（admin/biz）</summary>
    public string Domain { get; set; } = SysMenuDomains.Admin;

    /// <summary>业务应用ID；null 表示通用菜单</summary>
    public long? BusinessAppId { get; set; }

    public bool Mobile { get; set; }

    public List<SysMenuVo> Children { get; set; } = [];
}

/// <summary>菜单业务对象（列表筛选 + 新增/修改表单共用）。</summary>
public class SysMenuBo
{
    /// <summary>菜单ID（编辑必填）</summary>
    public long? MenuId { get; set; }

    public long? ParentId { get; set; }

    public string? MenuName { get; set; }

    /// <summary>国际化键（内置菜单使用；传空字符串表示清除）</summary>
    public string? I18nKey { get; set; }

    public int? OrderNum { get; set; }

    public string? Path { get; set; }

    public string? Component { get; set; }

    public string? QueryParam { get; set; }

    /// <summary>是否为外链（Y是 N否）</summary>
    public string? IsFrame { get; set; }

    /// <summary>是否缓存（Y缓存 N不缓存）</summary>
    public string? IsCache { get; set; }

    /// <summary>菜单类型（M目录 C菜单 F按钮）</summary>
    public string? MenuType { get; set; }

    /// <summary>显示状态（0显示 1隐藏）</summary>
    public string? Visible { get; set; }

    /// <summary>菜单状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    public string? Perms { get; set; }

    public string? Icon { get; set; }

    public string? ActiveMenu { get; set; }

    public string? Ext { get; set; }

    public string? Remark { get; set; }

    /// <summary>所属域（admin/biz；目录/菜单可配置，按钮继承父菜单）</summary>
    public string? Domain { get; set; }

    /// <summary>业务应用ID是否由请求显式提供</summary>
    [JsonIgnore]
    public bool HasBusinessAppId { get; private set; }

    /// <summary>业务应用ID；显式传 null 并在编辑提交时解除归属</summary>
    public long? BusinessAppId
    {
        get => _businessAppId;
        set
        {
            _businessAppId = value;
            HasBusinessAppId = true;
        }
    }

    private long? _businessAppId;

    public bool? Mobile { get; set; }
}

/// <summary>前端路由：NON_EMPTY 序列化，children/meta/redirect 无值时保持 null，不输出空数组。</summary>
public class RouterVo
{
    public string? Name { get; set; }

    public string? Path { get; set; }

    /// <summary>是否隐藏路由（侧边栏不显示）</summary>
    public bool? Hidden { get; set; }

    /// <summary>重定向地址（noRedirect 时面包屑不可点击）</summary>
    public string? Redirect { get; set; }

    public string? Component { get; set; }

    public string? Query { get; set; }

    public string? Ext { get; set; }

    /// <summary>所属域（admin/biz）</summary>
    public string Domain { get; set; } = SysMenuDomains.Admin;

    /// <summary>业务应用ID；null 表示跨应用通用菜单</summary>
    public long? BusinessAppId { get; set; }

    public bool Mobile { get; set; }

    /// <summary>侧栏分组标识（供一级菜单分组标题使用，含 Layout 包装节点）</summary>
    public string? Group { get; set; }

    /// <summary>子路由多于一个时始终显示父级</summary>
    public bool? AlwaysShow { get; set; }

    public RouterMetaVo? Meta { get; set; }

    public List<RouterVo>? Children { get; set; }
}

/// <summary>路由显示信息</summary>
public class RouterMetaVo
{
    /// <summary>路由标题（中文兜底名）</summary>
    public string? Title { get; set; }

    /// <summary>国际化键（内置菜单使用；前端键优先、标题兜底）</summary>
    public string? I18nKey { get; set; }

    public string? Icon { get; set; }

    /// <summary>为 true 时不被 keep-alive 缓存</summary>
    public bool? NoCache { get; set; }

    /// <summary>侧栏分组标识（一级菜单分组标题；仅分组内一级菜单输出）</summary>
    public string? Group { get; set; }

    /// <summary>内链地址（http(s) 开头）</summary>
    public string? Link { get; set; }

    public string? ActiveMenu { get; set; }
}

/// <summary>菜单下拉树节点：基础键 id/parentId/label/weight/children，另加 menuType/icon/visible/status。</summary>
public class SysMenuTreeVo
{
    public long Id { get; set; }

    public long ParentId { get; set; }

    /// <summary>节点名称（label 键）</summary>
    public string? Label { get; set; }

    /// <summary>权重（显示顺序）</summary>
    public int Weight { get; set; }

    public List<SysMenuTreeVo> Children { get; set; } = [];

    public string? MenuType { get; set; }

    public string? Icon { get; set; }

    /// <summary>权限标识（授权树按权限码搜索；按钮节点的权限码在此）</summary>
    public string? Perms { get; set; }

    public string? Visible { get; set; }

    public string? Status { get; set; }

    /// <summary>所属域（admin/biz）</summary>
    public string Domain { get; set; } = SysMenuDomains.Admin;

    /// <summary>业务应用ID；null 表示通用菜单</summary>
    public long? BusinessAppId { get; set; }

    public bool Mobile { get; set; }
}

/// <summary>角色菜单树下拉（checkedKeys + menus）</summary>
public class SysRoleMenuTreeVo
{
    public IReadOnlyCollection<long> CheckedKeys { get; set; } = [];

    public IReadOnlyList<SysMenuTreeVo> Menus { get; set; } = [];
}
