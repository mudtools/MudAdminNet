using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

/// <summary>文档标签：可复用于多份文档的分类标记。</summary>
public sealed class DocumentTag : AuditableEntity
{
    /// <summary>标签主键。</summary>
    public long Id { get; set; }

    /// <summary>标签名称。</summary>
    public string Name { get; set; } = "";

    /// <summary>标签展示色。</summary>
    public string? Color { get; set; }

    /// <summary>新建标签，名称非空且不超过 50 字符。</summary>
    public static DocumentTag Create(string name, string? color)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 50)
        {
            throw new DomainException("标签名称不能为空且不能超过 50 个字符");
        }
        return new DocumentTag { Name = name.Trim(), Color = color };
    }

    /// <summary>更新标签名称与展示色。</summary>
    public void Update(string name, string? color)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 50)
        {
            throw new DomainException("标签名称不能为空且不能超过 50 个字符");
        }
        Name = name.Trim();
        Color = color;
    }
}

/// <summary>文档与标签的关联行。</summary>
public sealed class DocumentTagBinding : EntityBase
{
    /// <summary>文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>标签主键。</summary>
    public long TagId { get; set; }
}

