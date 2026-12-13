using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 菜单视图对象（对应源 SysMenuVo；字段与响应契约 1:1）。
/// children 与源一致默认空集合。
/// </summary>
public class SysMenuVo
{
    /// <summary>菜单ID</summary>
    public long MenuId { get; set; }

    /// <summary>菜单名称</summary>
    public string? MenuName { get; set; }

    /// <summary>国际化键（内置菜单使用；为空表示按中文菜单名展示）</summary>
    public string? I18nKey { get; set; }

    /// <summary>父菜单ID</summary>
    public long ParentId { get; set; }

    /// <summary>显示顺序</summary>
    public int OrderNum { get; set; }

    /// <summary>路由地址</summary>
    public string? Path { get; set; }

    /// <summary>组件路径</summary>
    public string? Component { get; set; }

    /// <summary>路由参数</summary>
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

    /// <summary>权限标识</summary>
    public string? Perms { get; set; }

    /// <summary>菜单图标</summary>
    public string? Icon { get; set; }

    /// <summary>激活菜单路径</summary>
    public string? ActiveMenu { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext { get; set; }

    /// <summary>创建部门</summary>
    public long? CreateDept { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>所属域（admin/biz）</summary>
    public string Domain { get; set; } = "admin";

    /// <summary>业务应用ID；null 表示通用菜单</summary>
    public long? BusinessAppId { get; set; }

    /// <summary>是否为业务应用移动入口</summary>
    public bool Mobile { get; set; }

    /// <summary>子菜单</summary>
    public List<SysMenuVo> Children { get; set; } = [];
}

/// <summary>
/// 菜单业务对象（对应源 SysMenuBo；列表筛选 + 新增/修改表单共用）。
/// </summary>
public class SysMenuBo
{
    /// <summary>菜单ID（编辑必填）</summary>
    public long? MenuId { get; set; }

    /// <summary>父菜单ID</summary>
    public long? ParentId { get; set; }

    /// <summary>菜单名称</summary>
    public string? MenuName { get; set; }

    /// <summary>国际化键（内置菜单使用；传空字符串表示清除）</summary>
    public string? I18nKey { get; set; }

    /// <summary>显示顺序</summary>
    public int? OrderNum { get; set; }

    /// <summary>路由地址</summary>
    public string? Path { get; set; }

    /// <summary>组件路径</summary>
    public string? Component { get; set; }

    /// <summary>路由参数</summary>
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

    /// <summary>权限标识</summary>
    public string? Perms { get; set; }

    /// <summary>菜单图标</summary>
    public string? Icon { get; set; }

    /// <summary>激活菜单路径</summary>
    public string? ActiveMenu { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext { get; set; }

    /// <summary>备注</summary>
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

    /// <summary>是否为业务应用移动入口</summary>
    public bool? Mobile { get; set; }
}

/// <summary>
/// 前端路由（对应源 RouterVo；@JsonInclude(NON_EMPTY) → null/空集合字段不输出，
/// 故 children/meta/redirect 等在无值时保持 null，避免多出空数组）。
/// </summary>
public class RouterVo
{
    /// <summary>路由名字</summary>
    public string? Name { get; set; }

    /// <summary>路由地址</summary>
    public string? Path { get; set; }

    /// <summary>是否隐藏路由（侧边栏不显示）</summary>
    public bool? Hidden { get; set; }

    /// <summary>重定向地址（noRedirect 时面包屑不可点击）</summary>
    public string? Redirect { get; set; }

    /// <summary>组件地址</summary>
    public string? Component { get; set; }

    /// <summary>路由参数</summary>
    public string? Query { get; set; }

    /// <summary>扩展字段</summary>
    public string? Ext { get; set; }

    /// <summary>所属域（admin/biz）</summary>
    public string Domain { get; set; } = "admin";

    /// <summary>业务应用ID；null 表示跨应用通用菜单</summary>
    public long? BusinessAppId { get; set; }

    /// <summary>是否为业务应用移动入口</summary>
    public bool Mobile { get; set; }

    /// <summary>子路由多于一个时始终显示父级</summary>
    public bool? AlwaysShow { get; set; }

    /// <summary>路由显示信息</summary>
    public RouterMetaVo? Meta { get; set; }

    /// <summary>子路由</summary>
    public List<RouterVo>? Children { get; set; }
}

/// <summary>路由显示信息（对应源 MetaVo）</summary>
public class RouterMetaVo
{
    /// <summary>路由标题（中文兜底名）</summary>
    public string? Title { get; set; }

    /// <summary>国际化键（内置菜单使用；前端键优先、标题兜底）</summary>
    public string? I18nKey { get; set; }

    /// <summary>路由图标</summary>
    public string? Icon { get; set; }

    /// <summary>为 true 时不被 keep-alive 缓存</summary>
    public bool? NoCache { get; set; }

    /// <summary>内链地址（http(s) 开头）</summary>
    public string? Link { get; set; }

    /// <summary>激活菜单</summary>
    public string? ActiveMenu { get; set; }
}

/// <summary>
/// 菜单下拉树节点（对应源 TreeBuildUtils.buildMenuTreeSelect 的 hutool Tree：
/// 基础键 id/parentId/label/weight/children，另加 menuType/icon/visible/status）。
/// </summary>
public class SysMenuTreeVo
{
    /// <summary>节点ID（菜单ID）</summary>
    public long Id { get; set; }

    /// <summary>父节点ID</summary>
    public long ParentId { get; set; }

    /// <summary>节点名称（源 nameKey = label）</summary>
    public string? Label { get; set; }

    /// <summary>权重（显示顺序）</summary>
    public int Weight { get; set; }

    /// <summary>子节点</summary>
    public List<SysMenuTreeVo> Children { get; set; } = [];

    /// <summary>菜单类型</summary>
    public string? MenuType { get; set; }

    /// <summary>菜单图标</summary>
    public string? Icon { get; set; }

    /// <summary>权限标识（授权树按权限码搜索需要；按钮节点的权限码在这里）</summary>
    public string? Perms { get; set; }

    /// <summary>显示状态</summary>
    public string? Visible { get; set; }

    /// <summary>菜单状态</summary>
    public string? Status { get; set; }

    /// <summary>所属域（admin/biz）</summary>
    public string Domain { get; set; } = "admin";

    /// <summary>业务应用ID；null 表示通用菜单</summary>
    public long? BusinessAppId { get; set; }

    /// <summary>是否为业务应用移动入口</summary>
    public bool Mobile { get; set; }
}

/// <summary>角色菜单树下拉（对应源 MenuTreeSelectVo：checkedKeys + menus）</summary>
public class SysRoleMenuTreeVo
{
    /// <summary>已选中的菜单ID集合</summary>
    public IReadOnlyCollection<long> CheckedKeys { get; set; } = [];

    /// <summary>菜单下拉树</summary>
    public IReadOnlyList<SysMenuTreeVo> Menus { get; set; } = [];
}
