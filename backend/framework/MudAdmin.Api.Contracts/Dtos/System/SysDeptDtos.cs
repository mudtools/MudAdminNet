using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 部门视图对象（对应源 SysDeptVo；字段与响应契约 1:1）。
/// children 与源一致默认空集合（列表接口每行 children 为 []，树由前端/树接口构建）；
/// leaderName 由 [Translation] 在响应写出前回填（源 @Translation(USER_ID_TO_NICKNAME, mapper="leader")）。
/// </summary>
public class SysDeptVo
{
    /// <summary>部门id</summary>
    public long DeptId { get; set; }

    /// <summary>父部门id</summary>
    public long? ParentId { get; set; }

    /// <summary>父部门名称（仅详情接口回填）</summary>
    public string? ParentName { get; set; }

    /// <summary>祖级列表</summary>
    public string? Ancestors { get; set; }

    /// <summary>部门名称</summary>
    public string? DeptName { get; set; }

    /// <summary>部门类别编码</summary>
    public string? DeptCategory { get; set; }

    /// <summary>显示顺序</summary>
    public int? OrderNum { get; set; }

    /// <summary>负责人ID</summary>
    public long? Leader { get; set; }

    /// <summary>负责人昵称（翻译回填）</summary>
    [Translation(TranslationType.USER_ID_TO_NICKNAME, Mapper = nameof(Leader))]
    public string? LeaderName { get; set; }

    /// <summary>联系电话</summary>
    public string? Phone { get; set; }

    /// <summary>邮箱</summary>
    public string? Email { get; set; }

    /// <summary>部门状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>乐观锁版本号（W8：详情回显，编辑提交回传做强 CAS）</summary>
    public int? Version { get; set; }

    /// <summary>子部门（源默认空集合）</summary>
    public List<SysDeptVo> Children { get; set; } = [];
}

/// <summary>
/// 部门业务对象（对应源 SysDeptBo；Controller 绑定入参，校验见 SysDeptValidators）。
/// ancestors 由领域行为维护，不参与绑定。
/// </summary>
public class SysDeptBo
{
    /// <summary>部门id（编辑必填）</summary>
    public long? DeptId { get; set; }

    /// <summary>父部门ID（新增必填）</summary>
    public long? ParentId { get; set; }

    /// <summary>部门名称</summary>
    public string? DeptName { get; set; }

    /// <summary>部门类别编码</summary>
    public string? DeptCategory { get; set; }

    /// <summary>显示顺序</summary>
    public int? OrderNum { get; set; }

    /// <summary>负责人（用户ID）</summary>
    public long? Leader { get; set; }

    /// <summary>联系电话</summary>
    public string? Phone { get; set; }

    /// <summary>邮箱</summary>
    public string? Email { get; set; }

    /// <summary>部门状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>归属部门id（部门树搜索，取该部门及其下级）</summary>
    public long? BelongDeptId { get; set; }

    /// <summary>乐观锁版本号（W8：编辑提交回传，强 CAS 期望版本）</summary>
    public int? Version { get; set; }
}

/// <summary>
/// 部门下拉树节点（对应源 hutool Tree&lt;Long&gt;：TreeBuildUtils 将 nameKey 调整为 label）：
/// 序列化键为 id / parentId / label / weight / children / extra（extra.disabled 表示停用不可选）。
/// </summary>
public class SysDeptTreeVo
{
    /// <summary>节点ID（部门ID）</summary>
    public long Id { get; set; }

    /// <summary>父节点ID</summary>
    public long ParentId { get; set; }

    /// <summary>节点名称（源 nameKey = label）</summary>
    public string? Label { get; set; }

    /// <summary>权重（部门显示顺序）</summary>
    public int Weight { get; set; }

    /// <summary>子节点</summary>
    public List<SysDeptTreeVo> Children { get; set; } = [];

    /// <summary>扩展属性（源 putExtra；含 disabled）</summary>
    public Dictionary<string, object?>? Extra { get; set; }
}
