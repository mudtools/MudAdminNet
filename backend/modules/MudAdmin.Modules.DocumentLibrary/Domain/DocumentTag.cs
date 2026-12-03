using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

public sealed class DocumentTag : AuditableEntity
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Color { get; set; }

    public static DocumentTag Create(string name, string? color)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 50)
        {
            throw new DomainException("标签名称不能为空且不能超过 50 个字符");
        }
        return new DocumentTag { Name = name.Trim(), Color = color };
    }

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

public sealed class DocumentTagBinding : EntityBase
{
    public long DocumentId { get; set; }
    public long TagId { get; set; }
}

