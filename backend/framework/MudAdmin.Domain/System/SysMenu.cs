using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Domain.System;

/// <summary>
/// 菜单聚合（sys_menu）。
/// 承载源端 SysMenu 的路由派生规则（routeName/routerPath/componentInfo、isMenuFrame/isInnerLink/isParentView）
/// 与名称/路径不变量；children 为运行时装配的导航结构（不参与映射）。
/// </summary>
public class SysMenu : AuditableEntity, IAggregateRoot
{
    /// <summary>菜单名称长度上限（源 @Size(max=50)）</summary>
    public const int MaxMenuNameLength = 50;

    /// <summary>国际化键长度上限</summary>
    public const int MaxI18nKeyLength = 100;

    /// <summary>路由地址长度上限（源 @Size(max=200)）</summary>
    public const int MaxPathLength = 200;

    /// <summary>组件路径长度上限（源 @Size(max=200)）</summary>
    public const int MaxComponentLength = 200;

    /// <summary>权限标识长度上限（源 @Size(max=100)）</summary>
    public const int MaxPermsLength = 100;

    /// <summary>激活菜单路径长度上限（源 @Size(max=255)）</summary>
    public const int MaxActiveMenuLength = 255;

    /// <summary>扩展字段长度上限（源 @Size(max=2000)）</summary>
    public const int MaxExtLength = 2000;

    private readonly List<SysMenu> _children = [];

    /// <summary>管理端域</summary>
    public const string DomainAdmin = SysMenuDomains.Admin;

    /// <summary>业务应用域</summary>
    public const string DomainBiz = SysMenuDomains.Biz;

    /// <summary>菜单ID</summary>
    public long MenuId { get; set; }

    /// <summary>菜单名称</summary>
    public string MenuName { get; set; } = string.Empty;

    /// <summary>国际化键（内置菜单使用；为空表示按中文菜单名展示）</summary>
    public string? I18nKey { get; set; }

    /// <summary>父菜单ID</summary>
    public long ParentId { get; set; }

    /// <summary>显示顺序</summary>
    public int OrderNum { get; set; }

    /// <summary>路由地址</summary>
    public string? Path { get; set; } = string.Empty;

    /// <summary>组件路径</summary>
    public string? Component { get; set; }

    /// <summary>路由参数</summary>
    public string? QueryParam { get; set; }

    /// <summary>是否为外链（Y是 N否）</summary>
    public string? IsFrame { get; set; } = SystemConstants.No;

    /// <summary>是否缓存（Y缓存 N不缓存）</summary>
    public string? IsCache { get; set; } = SystemConstants.Yes;

    /// <summary>菜单类型（M目录 C菜单 F按钮）</summary>
    public string? MenuType { get; set; } = string.Empty;

    /// <summary>显示状态（0显示 1隐藏）</summary>
    public string? Visible { get; set; } = "0";

    /// <summary>菜单状态（0正常 1停用）</summary>
    public string? Status { get; set; } = SystemConstants.Normal;

    /// <summary>权限标识</summary>
    public string? Perms { get; set; }

    /// <summary>菜单图标</summary>
    public string? Icon { get; set; } = "#";

    /// <summary>激活菜单路径</summary>
    public string? ActiveMenu { get; set; } = string.Empty;

    /// <summary>扩展字段</summary>
    public string? Ext { get; set; } = string.Empty;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>所属域（admin/biz）</summary>
    public string Domain { get; set; } = SysMenuDomains.Admin;

    /// <summary>业务应用ID；null 表示跨应用通用菜单</summary>
    public long? BusinessAppId { get; set; }

    /// <summary>是否业务应用入口（移动端可见）</summary>
    public bool Mobile { get; set; }

    /// <summary>子菜单（运行时装配的导航结构，不参与持久化映射）</summary>
    public IReadOnlyList<SysMenu> Children => _children;

    /// <summary>是否为菜单内部跳转（一级菜单且非外链）</summary>
    public bool IsMenuFrame => ParentId == SystemConstants.TopParentId
                               && MenuType == SystemConstants.TypeMenu
                               && IsFrame == SystemConstants.No;

    /// <summary>是否为内链组件（非外链且地址为 http(s)）</summary>
    public bool IsInnerLink => IsFrame == SystemConstants.No && IsHttp(Path);

    /// <summary>是否为 ParentView 组件（非一级目录）</summary>
    public bool IsParentView => ParentId != SystemConstants.TopParentId && MenuType == SystemConstants.TypeDir;

    /// <summary>路由名称（源 getRouteName：path 首字母大写，菜单内部跳转时为空）</summary>
    public string RouteName => IsMenuFrame ? string.Empty : StringUtils.UpperFirst(Path);

    /// <summary>路由地址（源 getRouterPath：内链替换、一级目录补斜杠、内部跳转为 "/"）</summary>
    public string? RouterPath
    {
        get
        {
            var routerPath = Path;
            if (ParentId != SystemConstants.TopParentId && IsInnerLink)
            {
                routerPath = InnerLinkReplaceEach(routerPath);
            }
            if (ParentId == SystemConstants.TopParentId
                && MenuType == SystemConstants.TypeDir
                && IsFrame == SystemConstants.No)
            {
                return "/" + Path;
            }
            if (IsMenuFrame)
            {
                return "/";
            }
            return routerPath;
        }
    }

    /// <summary>组件信息（源 getComponentInfo：Layout / 自定义 / InnerLink / ParentView）</summary>
    public string ComponentInfo
    {
        get
        {
            if (!string.IsNullOrEmpty(Component) && !IsMenuFrame)
            {
                return Component;
            }
            if (string.IsNullOrEmpty(Component)
                && ParentId != SystemConstants.TopParentId
                && IsInnerLink)
            {
                return SystemConstants.InnerLink;
            }
            if (string.IsNullOrEmpty(Component) && IsParentView)
            {
                return SystemConstants.ParentView;
            }
            return SystemConstants.Layout;
        }
    }

    /// <summary>装配子菜单（导航树构建用；源端由 TreeBuildUtils 回填 children）</summary>
    public void SetChildren(IEnumerable<SysMenu> children)
    {
        _children.Clear();
        _children.AddRange(children);
    }

    /// <summary>新增菜单（对应源 insertMenu 的实体装配）</summary>
    public static SysMenu Create(string? menuName, long parentId, int orderNum, string? menuType, string? path,
        string? component, string? queryParam, string? isFrame, string? isCache, string? visible, string? status,
        string? perms, string? icon, string? activeMenu, string? ext, string? remark,
        string? domain = null, long? businessAppId = null, bool? mobile = null, string? i18nKey = null)
    {
        var entity = new SysMenu();
        entity.ApplyDetails(menuName, menuType, path, component, queryParam, isFrame, isCache,
            visible, status, perms, icon, activeMenu, ext, remark, requireName: true, i18nKey: i18nKey);
        entity.ParentId = parentId;
        entity.OrderNum = orderNum;
        entity.ConfigureDomain(domain ?? SysMenuDomains.Admin, mobile ?? false);
        if (businessAppId.HasValue)
        {
            entity.AssignToBusinessApp(businessAppId);
        }
        return entity;
    }

    /// <summary>修改菜单（对应源 updateMenu；与源 MP 默认 NOT_NULL 策略一致：null 字段不参与 SET）</summary>
    public void UpdateDetails(string? menuName, long? parentId, int? orderNum, string? menuType, string? path,
        string? component, string? queryParam, string? isFrame, string? isCache, string? visible, string? status,
        string? perms, string? icon, string? activeMenu, string? ext, string? remark,
        string? domain = null, long? businessAppId = null, bool? mobile = null,
        bool businessAppIdSpecified = false, string? i18nKey = null)
    {
        if (menuName is { Length: > MaxMenuNameLength })
        {
            throw new DomainException($"菜单名称长度不能超过 {MaxMenuNameLength} 个字符");
        }
        if (parentId.HasValue)
        {
            ParentId = parentId.Value;
        }
        if (orderNum.HasValue)
        {
            OrderNum = orderNum.Value;
        }
        ApplyDetails(menuName, menuType, path, component, queryParam, isFrame, isCache,
            visible, status, perms, icon, activeMenu, ext, remark, requireName: false, i18nKey: i18nKey);
        if (domain is not null || mobile.HasValue)
        {
            ConfigureDomain(domain ?? Domain, mobile ?? Mobile);
        }
        if (IsRouteContainer() && businessAppIdSpecified)
        {
            AssignToBusinessApp(businessAppId);
        }
    }

    /// <summary>配置菜单所属域和移动端入口标识；应用菜单只能位于业务域</summary>
    public void ConfigureDomain(string? domain, bool mobile)
    {
        var normalized = domain ?? SysMenuDomains.Admin;
        if (normalized is not (SysMenuDomains.Admin or SysMenuDomains.Biz))
        {
            throw new DomainException("菜单所属域非法");
        }
        if (normalized == SysMenuDomains.Admin)
        {
            BusinessAppId = null;
        }

        Domain = normalized;
        Mobile = mobile;
    }

    /// <summary>显式设置业务应用归属；只有业务域的目录/菜单允许归属，null 表示显式解除</summary>
    public void AssignToBusinessApp(long? businessAppId)
    {
        if (!IsRouteContainer())
        {
            throw new DomainException("只有目录和菜单可以归属业务应用");
        }
        if (businessAppId.HasValue && Domain != SysMenuDomains.Biz)
        {
            throw new DomainException("只有业务域菜单可以归属业务应用");
        }
        if (businessAppId is <= 0)
        {
            throw new DomainException("业务应用ID非法");
        }

        BusinessAppId = businessAppId;
    }

    /// <summary>按钮等非路由节点继承父目录的有效边界，避免形成独立可见域</summary>
    public void InheritDomainBoundary(SysMenu parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (IsRouteContainer())
        {
            throw new DomainException("目录和菜单不能继承父菜单的应用归属");
        }

        Domain = parent.Domain;
        BusinessAppId = parent.BusinessAppId;
        Mobile = parent.Mobile;
    }

    private bool IsRouteContainer() => MenuType is SystemConstants.TypeDir or SystemConstants.TypeMenu;

    /// <summary>内链域名特殊字符替换（源 innerLinkReplaceEach：协议头/www/点/冒号）</summary>
    public static string? InnerLinkReplaceEach(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path;
        }

        return path
            .Replace("http://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("www.", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(".", "/", StringComparison.Ordinal)
            .Replace(":", "/", StringComparison.Ordinal);
    }

    /// <summary>是否为 http(s) 地址（源 StringUtils.ishttp）</summary>
    public static bool IsHttp(string? path)
        => !string.IsNullOrWhiteSpace(path)
           && (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
               || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private void ApplyDetails(string? menuName, string? menuType, string? path, string? component,
        string? queryParam, string? isFrame, string? isCache, string? visible, string? status, string? perms,
        string? icon, string? activeMenu, string? ext, string? remark, bool requireName, string? i18nKey = null)
    {
        if (requireName || menuName is not null)
        {
            if (string.IsNullOrWhiteSpace(menuName))
            {
                throw new DomainException("菜单名称不能为空");
            }
            if (menuName.Length > MaxMenuNameLength)
            {
                throw new DomainException($"菜单名称长度不能超过 {MaxMenuNameLength} 个字符");
            }
            MenuName = menuName;
        }
        if (requireName || menuType is not null)
        {
            if (string.IsNullOrWhiteSpace(menuType))
            {
                throw new DomainException("菜单类型不能为空");
            }
            MenuType = menuType;
        }
        if (path is { Length: > MaxPathLength })
        {
            throw new DomainException($"路由地址长度不能超过 {MaxPathLength} 个字符");
        }
        if (component is { Length: > MaxComponentLength })
        {
            throw new DomainException($"组件路径长度不能超过 {MaxComponentLength} 个字符");
        }
        if (perms is { Length: > MaxPermsLength })
        {
            throw new DomainException($"权限标识长度不能超过 {MaxPermsLength} 个字符");
        }
        if (activeMenu is { Length: > MaxActiveMenuLength })
        {
            throw new DomainException($"激活菜单路径长度不能超过 {MaxActiveMenuLength} 个字符");
        }
        if (ext is { Length: > MaxExtLength })
        {
            throw new DomainException($"扩展字段长度不能超过 {MaxExtLength} 个字符");
        }
        if (i18nKey is { Length: > MaxI18nKeyLength })
        {
            throw new DomainException($"国际化键长度不能超过 {MaxI18nKeyLength} 个字符");
        }
        if (i18nKey is not null)
        {
            I18nKey = string.IsNullOrWhiteSpace(i18nKey) ? null : i18nKey.Trim();
        }

        if (path is not null)
        {
            Path = path;
        }
        if (component is not null)
        {
            Component = component;
        }
        if (queryParam is not null)
        {
            QueryParam = queryParam;
        }
        if (isFrame is not null)
        {
            IsFrame = isFrame;
        }
        if (isCache is not null)
        {
            IsCache = isCache;
        }
        if (visible is not null)
        {
            Visible = visible;
        }
        if (status is not null)
        {
            Status = status;
        }
        if (perms is not null)
        {
            Perms = perms;
        }
        if (icon is not null)
        {
            Icon = icon;
        }
        if (activeMenu is not null)
        {
            ActiveMenu = activeMenu;
        }
        if (ext is not null)
        {
            Ext = ext;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
    }
}

/// <summary>菜单域常量。</summary>
public static class SysMenuDomains
{
    public const string Admin = "admin";
    public const string Biz = "biz";
}
