using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

public sealed class DocumentCategory : AuditableEntity, IAggregateRoot
{
    public const int MaxDepth = 8;

    public long Id { get; set; }
    public long ParentId { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string? Color { get; set; }
    public string? Icon { get; set; }
    public int Sort { get; set; }
    public string? Description { get; set; }
    public int IsSystem { get; set; }
    public int? Version { get; set; } = 1;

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

    public void EnsureMutable()
    {
        if (IsSystem == 1)
        {
            throw new DomainException("内置分类不可修改或删除");
        }
    }

    public void MarkExpectedVersion(int? expectedVersion)
    {
        if (expectedVersion is not { } version || version < 1)
        {
            throw new DomainException("数据版本缺失或非法，请刷新后重试");
        }
        Version = version;
    }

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
