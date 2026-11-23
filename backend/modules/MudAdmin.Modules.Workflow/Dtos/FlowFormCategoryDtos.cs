namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>表单分类新增/修改入参</summary>
public class FlowFormCategoryBo
{
    /// <summary>分类ID（修改必填）</summary>
    public long? CategoryId { get; set; }

    /// <summary>父分类id（新增必填；顶级传 0）</summary>
    public long? ParentId { get; set; }

    /// <summary>分类名称</summary>
    public string? CategoryName { get; set; }

    /// <summary>显示顺序</summary>
    public int? OrderNum { get; set; }
}
