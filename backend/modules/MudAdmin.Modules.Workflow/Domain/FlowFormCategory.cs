namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 表单分类聚合（flow_form_category）：表单库分组，树结构与 <see cref="FlowCategory"/> 同构。
/// 名称必填且不超过 30 字符；祖级列表由父级派生，业务代码只走 <see cref="Create"/> 与行为方法。
/// </summary>
public class FlowFormCategory : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>分类名称长度上限（varchar(30)）</summary>
    public const int MaxCategoryNameLength = 30;

    /// <summary>根节点父级 id</summary>
    public const long RootParentId = 0L;

    /// <summary>根节点祖级列表</summary>
    public const string RootAncestors = "0";

    /// <summary>表单分类ID</summary>
    public long CategoryId { get; set; }

    /// <summary>父表单分类id</summary>
    public long ParentId { get; set; }

    /// <summary>祖级列表（逗号分隔的祖先分类 id）</summary>
    public string? Ancestors { get; set; } = RootAncestors;

    /// <summary>表单分类名称</summary>
    public string CategoryName { get; set; } = string.Empty;

    /// <summary>显示顺序</summary>
    public int OrderNum { get; set; }

    /// <summary>新增分类：祖级列表 = 父分类 ancestors + 父分类 id</summary>
    public static FlowFormCategory Create(long parentId, string? parentAncestors, string? categoryName, int orderNum)
    {
        ValidateName(categoryName);
        return new FlowFormCategory
        {
            ParentId = parentId,
            // 顶级分类无父级，祖级列表直接以根 0 起算；子级才拼接父级 id
            Ancestors = parentId == RootParentId
                ? RootAncestors
                : FlowCategory.BuildAncestors(parentAncestors, parentId),
            CategoryName = categoryName!,
            OrderNum = orderNum
        };
    }

    /// <summary>修改分类基本信息</summary>
    public void UpdateDetails(string? categoryName, int orderNum)
    {
        ValidateName(categoryName);
        CategoryName = categoryName!;
        OrderNum = orderNum;
    }

    /// <summary>迁移到新父分类：重算祖级列表</summary>
    public void MoveTo(FlowFormCategory newParent)
    {
        ParentId = newParent.CategoryId;
        Ancestors = FlowCategory.BuildAncestors(newParent.Ancestors, newParent.CategoryId);
    }

    /// <summary>父分类迁移后重算后代祖先链（与 FlowCategory 同语义）</summary>
    public void RebaseAncestors(string? oldAncestors, string? newAncestors)
    {
        if (string.IsNullOrEmpty(oldAncestors) || string.IsNullOrEmpty(newAncestors))
        {
            return;
        }

        var current = Ancestors ?? string.Empty;
        var index = current.IndexOf(oldAncestors, StringComparison.Ordinal);
        Ancestors = index < 0
            ? newAncestors
            : string.Concat(current.AsSpan(0, index), newAncestors, current.AsSpan(index + oldAncestors.Length));
    }

    private static void ValidateName(string? categoryName)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            throw new DomainException("表单分类名称不能为空");
        }
        if (categoryName.Length > MaxCategoryNameLength)
        {
            throw new DomainException($"表单分类名称长度不能超过 {MaxCategoryNameLength} 个字符");
        }
    }
}
