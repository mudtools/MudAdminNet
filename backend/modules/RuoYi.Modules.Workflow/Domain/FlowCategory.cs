namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 流程分类聚合（flow_category，对应源 FlowCategory / FlwCategoryServiceImpl）。
/// 领域规则：名称必填且不超过 30 字符、祖级列表（ancestors）维护、父级迁移后后代祖级链级联重算；
/// 属性 setter 仅为 FreeSql 映射保留，业务代码一律走 <see cref="Create"/> 与行为方法。
/// </summary>
public class FlowCategory : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>分类名称长度上限（源 @Size(max = 30) / varchar(30)）</summary>
    public const int MAX_CATEGORY_NAME_LENGTH = 30;

    /// <summary>根节点父级 id（源顶级分类 parent_id = 0）</summary>
    public const long ROOT_PARENT_ID = 0L;

    /// <summary>根节点祖级列表（源顶级分类 ancestors = "0"）</summary>
    public const string ROOT_ANCESTORS = "0";

    /// <summary>默认流程分类 id（源 FlowConstant.FLOW_CATEGORY_ID，不允许删除）</summary>
    public const long DEFAULT_CATEGORY_ID = 100L;

    /// <summary>流程分类ID</summary>
    public long CategoryId { get; set; }

    /// <summary>父流程分类id</summary>
    public long ParentId { get; set; }

    /// <summary>祖级列表（逗号分隔的祖先分类 id）</summary>
    public string? Ancestors { get; set; } = ROOT_ANCESTORS;

    /// <summary>流程分类名称</summary>
    public string CategoryName { get; set; } = string.Empty;

    /// <summary>显示顺序</summary>
    public int OrderNum { get; set; }

    /// <summary>
    /// 新增分类（对应源 insertByBo）：父分类必须存在（由用例校验后传入其祖先链），
    /// 祖级列表 = 父分类 ancestors + 父分类 id（源 category.setAncestors(info.getAncestors() + SEPARATOR + parentId)）。
    /// </summary>
    public static FlowCategory Create(long parentId, string? parentAncestors, string? categoryName, int orderNum)
    {
        ValidateName(categoryName);

        return new FlowCategory
        {
            ParentId = parentId,
            Ancestors = BuildAncestors(parentAncestors, parentId),
            CategoryName = categoryName!,
            OrderNum = orderNum
        };
    }

    /// <summary>修改分类基本信息（对应源 updateByBo 的字段更新部分；父级变更走 <see cref="MoveTo"/>）</summary>
    public void UpdateDetails(string? categoryName, int orderNum)
    {
        ValidateName(categoryName);

        CategoryName = categoryName!;
        OrderNum = orderNum;
    }

    /// <summary>迁移到新父分类（对应源 updateByBo 的 parentId 变更分支）：重算祖级列表</summary>
    public void MoveTo(FlowCategory newParent)
    {
        ParentId = newParent.CategoryId;
        Ancestors = BuildAncestors(newParent.Ancestors, newParent.CategoryId);
    }

    /// <summary>
    /// 父分类迁移后重算后代祖先链（对应源 updateCategoryChildren 的 replaceFirst 语义）：
    /// 只替换祖级列表中首次出现的旧前缀，保持后续层级不变。
    /// </summary>
    public void RebaseAncestors(string? oldAncestors, string? newAncestors)
    {
        if (string.IsNullOrEmpty(oldAncestors) || string.IsNullOrEmpty(newAncestors))
        {
            return;
        }

        var current = Ancestors ?? string.Empty;
        var index = current.IndexOf(oldAncestors, StringComparison.Ordinal);
        if (index < 0)
        {
            Ancestors = newAncestors;
            return;
        }

        Ancestors = string.Concat(current.AsSpan(0, index), newAncestors, current.AsSpan(index + oldAncestors.Length));
    }

    /// <summary>拼接祖级列表：父级 ancestors + 父级 id（父级为空时以根 0 起算）</summary>
    public static string BuildAncestors(string? parentAncestors, long parentId)
    {
        var prefix = string.IsNullOrWhiteSpace(parentAncestors) ? ROOT_ANCESTORS : parentAncestors;
        return $"{prefix},{parentId}";
    }

    /// <summary>拆分祖级列表为分类 id（忽略非法项，用于后代精确匹配，避免 id=1 命中 10/21）</summary>
    public static IReadOnlyList<long> ParseAncestors(string? ancestors)
    {
        if (string.IsNullOrWhiteSpace(ancestors))
        {
            return [];
        }

        // 刻意不用 LINQ：Domain 程序集内的 lambda 会生成编译器闭包类型，干扰"领域实体必须显式映射"门禁
        var result = new List<long>();
        foreach (var text in ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(text, out var id) && id > 0)
            {
                result.Add(id);
            }
        }
        return result;
    }

    private static void ValidateName(string? categoryName)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            throw new DomainException("流程分类名称不能为空");
        }
        if (categoryName.Length > MAX_CATEGORY_NAME_LENGTH)
        {
            throw new DomainException($"流程分类名称长度不能超过 {MAX_CATEGORY_NAME_LENGTH} 个字符");
        }
    }
}
