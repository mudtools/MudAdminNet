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

public static class DocumentPermissionSubjects
{
    public const string User = "User";
    public const string Dept = "Dept";
    public const string Role = "Role";
}

public sealed class DocumentPermission : AuditableEntity
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public string SubjectType { get; set; } = "";
    public long SubjectId { get; set; }
    public bool CanView { get; set; }
    public bool CanDownload { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanShare { get; set; }

    public static DocumentPermission Create(long documentId, string subjectType, long subjectId,
        bool canView, bool canDownload, bool canEdit, bool canDelete, bool canShare)
    {
        if (documentId <= 0 || subjectId <= 0)
        {
            throw new DomainException("权限主体标识无效");
        }
        if (subjectType is not (DocumentPermissionSubjects.User or DocumentPermissionSubjects.Dept
            or DocumentPermissionSubjects.Role))
        {
            throw new DomainException("权限主体类型无效");
        }
        return new DocumentPermission
        {
            DocumentId = documentId,
            SubjectType = subjectType,
            SubjectId = subjectId,
            CanView = canView,
            CanDownload = canDownload,
            CanEdit = canEdit,
            CanDelete = canDelete,
            CanShare = canShare
        };
    }

    public bool Allows(string action) => action switch
    {
        DocumentActions.View => CanView,
        DocumentActions.Download => CanDownload,
        // 发布/归档没有独立 ACL 列，按"编辑"动作判定。
        DocumentActions.Edit or DocumentActions.Publish or DocumentActions.Archive => CanEdit,
        DocumentActions.Delete => CanDelete,
        DocumentActions.Share => CanShare,
        _ => false
    };
}
