using RuoYi.Domain.Common;

namespace RuoYi.Domain.System;

/// <summary>菜单权限表（sys_menu）</summary>
public class SysMenu : AuditableEntity
{
    /// <summary>菜单ID</summary>
    public long MenuId { get; set; }

    /// <summary>菜单名称</summary>
    public string MenuName { get; set; } = string.Empty;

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
    public string? IsFrame { get; set; } = "N";

    /// <summary>是否缓存（Y缓存 N不缓存）</summary>
    public string? IsCache { get; set; } = "Y";

    /// <summary>菜单类型（M目录 C菜单 F按钮）</summary>
    public string? MenuType { get; set; } = string.Empty;

    /// <summary>显示状态（0显示 1隐藏）</summary>
    public string? Visible { get; set; } = "0";

    /// <summary>菜单状态（0正常 1停用）</summary>
    public string? Status { get; set; } = "0";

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
}

/// <summary>部门表（sys_dept）</summary>
public class SysDept : LogicalDeleteEntity
{
    /// <summary>部门id</summary>
    public long DeptId { get; set; }

    /// <summary>父部门id</summary>
    public long ParentId { get; set; }

    /// <summary>祖级列表</summary>
    public string? Ancestors { get; set; } = string.Empty;

    /// <summary>部门名称</summary>
    public string DeptName { get; set; } = string.Empty;

    /// <summary>部门类别编码</summary>
    public string? DeptCategory { get; set; }

    /// <summary>显示顺序</summary>
    public int OrderNum { get; set; }

    /// <summary>负责人（用户ID）</summary>
    public long? Leader { get; set; }

    /// <summary>联系电话</summary>
    public string? Phone { get; set; }

    /// <summary>邮箱</summary>
    public string? Email { get; set; }

    /// <summary>部门状态（0正常 1停用）</summary>
    public string? Status { get; set; } = "0";
}

/// <summary>岗位信息表（sys_post）</summary>
public class SysPost : LogicalDeleteEntity
{
    /// <summary>岗位ID</summary>
    public long PostId { get; set; }

    /// <summary>部门id</summary>
    public long DeptId { get; set; }

    /// <summary>岗位编码</summary>
    public string PostCode { get; set; } = string.Empty;

    /// <summary>岗位类别编码</summary>
    public string? PostCategory { get; set; }

    /// <summary>岗位名称</summary>
    public string PostName { get; set; } = string.Empty;

    /// <summary>显示顺序</summary>
    public int PostSort { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>用户与岗位关联表（sys_user_post，复合主键）</summary>
public class SysUserPost
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>岗位ID</summary>
    public long PostId { get; set; }
}