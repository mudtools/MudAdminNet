using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>
/// 流程分类视图对象（对应源 FlowCategoryVo；字段与响应契约 1:1）。
/// parentName 由读模型按分类字典回填（源 @Translation(category_id_to_name, mapper="parentId")），
/// 不引入新的翻译类型，避免模块向共享内核/基础设施注册 provider。
/// </summary>
public class FlowCategoryVo
{
    /// <summary>流程分类ID</summary>
    [ExcelColumn("流程分类ID", Order = 1)]
    public long CategoryId { get; set; }

    /// <summary>父级分类id</summary>
    public long ParentId { get; set; }

    /// <summary>父级分类名称（读模型回填）</summary>
    public string? ParentName { get; set; }

    /// <summary>祖级列表</summary>
    public string? Ancestors { get; set; }

    /// <summary>流程分类名称</summary>
    [ExcelColumn("流程分类名称", Order = 2)]
    public string? CategoryName { get; set; }

    /// <summary>显示顺序</summary>
    [ExcelColumn("显示顺序", Order = 3)]
    public int OrderNum { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 4)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>
/// 流程分类业务对象（对应源 FlowCategoryBo）：
/// 同一类同时承载列表筛选（categoryId/parentId/categoryName）与新增/修改表单。
/// </summary>
public class FlowCategoryBo
{
    /// <summary>流程分类ID（编辑必填）</summary>
    public long? CategoryId { get; set; }

    /// <summary>父流程分类id（新增/编辑必填）</summary>
    public long? ParentId { get; set; }

    /// <summary>流程分类名称</summary>
    public string? CategoryName { get; set; }

    /// <summary>显示顺序</summary>
    public int? OrderNum { get; set; }
}

/// <summary>
/// 流程分类树节点（对应源 selectCategoryTreeList 产出的 hutool Tree：
/// 基础键 id/parentId/label/weight/children；前端 antd Tree 以 label 作标题、id 作键）。
/// </summary>
public class FlowCategoryTreeVo
{
    /// <summary>节点ID（分类ID）</summary>
    public long Id { get; set; }

    /// <summary>父节点ID</summary>
    public long ParentId { get; set; }

    /// <summary>节点标题</summary>
    public string? Label { get; set; }

    /// <summary>排序权重</summary>
    public int Weight { get; set; }

    /// <summary>子节点</summary>
    public List<FlowCategoryTreeVo> Children { get; set; } = [];
}
