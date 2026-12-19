using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

/// <summary>文档分类聚合：维护树形层级与内置分类不可变约束。</summary>
public sealed class DocumentCategory : AuditableEntity, IAggregateRoot
{
    /// <summary>分类树最大层级。</summary>
    public const int MaxDepth = 8;

    /// <summary>分类主键。</summary>
    public long Id { get; set; }

    /// <summary>父分类主键；0 表示根级分类。</summary>
    public long ParentId { get; set; }

    /// <summary>分类名称。</summary>
    public string Name { get; set; } = "";

    /// <summary>分类编码（大写）。</summary>
    public string Code { get; set; } = "";

    /// <summary>分类展示色。</summary>
    public string? Color { get; set; }

    /// <summary>分类图标标识。</summary>
    public string? Icon { get; set; }

    /// <summary>同级排序值。</summary>
    public int Sort { get; set; }

    /// <summary>分类描述。</summary>
    public string? Description { get; set; }

    /// <summary>是否内置分类（1 为内置，禁止修改与删除）。</summary>
    public int IsSystem { get; set; }

    /// <summary>并发版本号。</summary>
    public int? Version { get; set; } = 1;

    /// <summary>新建分类，编码统一为大写；层级有效性由调用方另行校验。</summary>
    public static DocumentCategory Create(long parentId, string name, string code, string? color, string? icon,
        int sort, string? description, DateTime nowUtc)
    {
        ValidateText(name, code);
        return new DocumentCategory
        {
            ParentId = parentId,
            Name = name.Trim(),
            Code = code.Trim().ToUpperInvariant(),
            Color = color,
            Icon = icon,
            Sort = sort,
            Description = description,
            CreateTime = nowUtc,
            Version = 1
        };
    }

    /// <summary>更新分类信息并校验目标父节点，防止环与超深层级。</summary>
    public void Update(string name, string code, string? color, string? icon, int sort, string? description,
        long newParentId, IReadOnlyCollection<DocumentCategory> allCategories)
    {
        EnsureMutable();
        ValidateText(name, code);
        ValidatePlacement(Id, newParentId, allCategories);
        Name = name.Trim();
        Code = code.Trim().ToUpperInvariant();
        Color = color;
        Icon = icon;
        Sort = sort;
        Description = description;
        ParentId = newParentId;
    }

    /// <summary>拒绝修改或删除内置分类。</summary>
    public void EnsureMutable()
    {
        if (IsSystem == 1)
        {
            throw new DomainException("内置分类不可修改或删除");
        }
    }

    /// <summary>写入调用方期望的并发版本，供仓储 CAS 校验。</summary>
    public void MarkExpectedVersion(int? expectedVersion)
    {
        if (expectedVersion is not { } version || version < 1)
        {
            throw new DomainException("数据版本缺失或非法，请刷新后重试");
        }
        Version = version;
    }

    /// <summary>校验移动后的父节点：禁止环，且整棵子树不得超出最大层级。</summary>
    public static void ValidatePlacement(long categoryId, long parentId,
        IReadOnlyCollection<DocumentCategory> allCategories)
    {
        // categoryId=0 表示"新建节点"：此时 parentId=0 是合法的根级分类。
        if (parentId < 0 || (categoryId != 0 && categoryId == parentId))
        {
            throw new DomainException("分类父节点无效");
        }
        var map = allCategories.ToDictionary(a => a.Id);
        var currentId = parentId;
        var parentDepth = 0;
        var visited = new HashSet<long>();
        while (currentId != 0)
        {
            if (categoryId != 0 && currentId == categoryId)
            {
                throw new DomainException("分类不能移动到自身或其子节点下");
            }
            if (!visited.Add(currentId))
            {
                throw new DomainException("分类不能移动到自身或其子节点下");
            }
            if (!map.TryGetValue(currentId, out var current))
            {
                throw new DomainException("父分类不存在");
            }
            parentDepth++;
            if (parentDepth + 1 > MaxDepth)
            {
                throw new DomainException($"分类层级不能超过 {MaxDepth} 层");
            }
            currentId = current.ParentId;
        }

        if (categoryId == 0 || !map.ContainsKey(categoryId))
        {
            return;
        }
        var pending = new Queue<(long Id, int Depth)>();
        pending.Enqueue((categoryId, 0));
        while (pending.TryDequeue(out var node))
        {
            if (parentDepth + node.Depth + 1 > MaxDepth)
            {
                throw new DomainException($"分类层级不能超过 {MaxDepth} 层");
            }
            foreach (var child in allCategories.Where(a => a.ParentId == node.Id))
            {
                pending.Enqueue((child.Id, node.Depth + 1));
            }
        }
    }

    /// <summary>校验名称与编码非空且长度合规。</summary>
    private static void ValidateText(string name, string code)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
        {
            throw new DomainException("分类名称不能为空且不能超过 100 个字符");
        }
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            throw new DomainException("分类编码不能为空且不能超过 64 个字符");
        }
    }
}
