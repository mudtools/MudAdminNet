using RuoYi.Domain.Common;

namespace RuoYi.Domain.Demo;

/// <summary>测试单表（test_demo；作为迁移验收样本）</summary>
public class TestDemo : LogicalDeleteEntity
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>部门id</summary>
    public long? DeptId { get; set; }

    /// <summary>用户id</summary>
    public long? UserId { get; set; }

    /// <summary>排序号</summary>
    public int? OrderNum { get; set; }

    /// <summary>key键</summary>
    public string? TestKey { get; set; }

    /// <summary>值</summary>
    public string? Value { get; set; }

    /// <summary>版本号</summary>
    public int? Version { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>测试树表（test_tree）</summary>
public class TestTree : LogicalDeleteEntity
{
    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>父id</summary>
    public long ParentId { get; set; }

    /// <summary>树节点名</summary>
    public string? TreeName { get; set; }

    /// <summary>显示顺序</summary>
    public int? OrderNum { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}