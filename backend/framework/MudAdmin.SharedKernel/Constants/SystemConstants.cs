namespace MudAdmin.SharedKernel.Constants;

/// <summary>系统常量信息（与源端 SystemConstants 对齐）</summary>
public static class SystemConstants
{
    /// <summary>正常状态</summary>
    public const string Normal = "0";

    /// <summary>异常状态</summary>
    public const string Disable = "1";

    /// <summary>是</summary>
    public const string Yes = "Y";

    /// <summary>否</summary>
    public const string No = "N";

    /// <summary>菜单类型（目录）</summary>
    public const string TypeDir = "M";

    /// <summary>菜单类型（菜单）</summary>
    public const string TypeMenu = "C";

    /// <summary>菜单类型（按钮）</summary>
    public const string TypeButton = "F";

    /// <summary>Layout 组件标识</summary>
    public const string Layout = "Layout";

    /// <summary>ParentView 组件标识</summary>
    public const string ParentView = "ParentView";

    /// <summary>InnerLink 组件标识</summary>
    public const string InnerLink = "InnerLink";

    /// <summary>超级管理员用户ID</summary>
    public const long SuperAdminUserId = 1761100000000000001L;

    /// <summary>超级管理员角色ID</summary>
    public const long SuperAdminRoleId = 1761300000000000001L;

    /// <summary>超级管理员角色 roleKey</summary>
    public const string SuperAdminRoleKey = "superadmin";

    /// <summary>公网演示站点共享账号用户ID（自助改密守卫用；种子定义见 InstallSeedData）</summary>
    public const long DemoAccountUserId = 1761900000000000006L;

    /// <summary>顶级父节点ID（源 Constants.TOP_PARENT_ID）</summary>
    public const long TopParentId = 0L;

    /// <summary>路由重定向标识（目录路由：面包屑不可点击）</summary>
    public const string NoRedirect = "noRedirect";

    /// <summary>根部门祖级列表</summary>
    public const string RootDeptAncestors = "0";

    /// <summary>默认部门 ID</summary>
    public const long DefaultDeptId = 1761000000000000100L;

    /// <summary>排除敏感属性字段</summary>
    public static readonly string[] ExcludeProperties = ["password", "oldPassword", "newPassword", "confirmPassword"];
}