using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.DocumentLibrary.Events;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

public static class DocumentStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Archived = "Archived";
}

public static class DocumentActions
{
    public const string View = "View";
    public const string Download = "Download";
    public const string Edit = "Edit";
    public const string Delete = "Delete";
    public const string Share = "Share";
    public const string Publish = "Publish";
    public const string Archive = "Archive";
}

public sealed class Document : ConcurrencyEntity, IAggregateRoot
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public long CategoryId { get; set; }
    public long OssId { get; set; }
    public string FileSuffix { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public long FileSize { get; set; }
    public string Status { get; set; } = DocumentStatuses.Draft;
    public long OwnerId { get; set; }
    public long? OwnerDeptId { get; set; }
    public long? DeletedBy { get; set; }
    public DateTime? DeletedTime { get; set; }

    public static Document Create(string name, string code, long categoryId, long ossId, string fileSuffix,
        string contentType, long fileSize, long ownerId, long? ownerDeptId, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255)
        {
            throw new DomainException("文档名称不能为空且不能超过 255 个字符");
        }
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            throw new DomainException("文档编号不能为空且不能超过 64 个字符");
        }
        if (categoryId <= 0 || ossId <= 0)
        {
            throw new DomainException("文档分类或文件标识无效");
        }
        if (fileSize <= 0)
        {
            throw new DomainException("文档大小必须大于零");
        }
        var suffix = NormalizeSuffix(fileSuffix);
        return new Document
        {
            Name = name.Trim(),
            Code = code.Trim(),
            CategoryId = categoryId,
            OssId = ossId,
            FileSuffix = suffix,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            FileSize = fileSize,
            Status = DocumentStatuses.Draft,
            OwnerId = ownerId,
            OwnerDeptId = ownerDeptId,
            CreateBy = ownerId,
            CreateDept = ownerDeptId,
            CreateTime = nowUtc,
            // 上传即首次落库，更新时间与上传时间保持一致，避免列表出现空更新时间。
            UpdateTime = nowUtc,
            Version = 1
        };
    }

    public void UpdateMetadata(string name, long categoryId)
    {
        if (Status == DocumentStatuses.Archived)
        {
            throw new DomainException("已归档文档需重新发布后编辑");
        }
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255)
        {
            throw new DomainException("文档名称不能为空且不能超过 255 个字符");
        }
        if (categoryId <= 0)
        {
            throw new DomainException("文档分类无效");
        }
        Name = name.Trim();
        CategoryId = categoryId;
    }

    public void Publish()
    {
        if (Status is not (DocumentStatuses.Draft or DocumentStatuses.Archived))
        {
            throw new DomainException("只有草稿或已归档文档可以发布");
        }
        Status = DocumentStatuses.Published;
    }

    public void Archive()
    {
        if (Status != DocumentStatuses.Published)
        {
            throw new DomainException("只有已发布文档可以归档");
        }
        Status = DocumentStatuses.Archived;
    }

    public void SoftDelete(long operatorId, DateTime nowUtc)
    {
        if (DelFlag == "1")
        {
            throw new DomainException("文档已在回收站中");
        }
        DelFlag = "1";
        DeletedBy = operatorId;
        DeletedTime = nowUtc;
    }

    public void Restore()
    {
        if (DelFlag != "1")
        {
            throw new DomainException("文档不在回收站中");
        }
        DelFlag = "0";
        DeletedBy = null;
        DeletedTime = null;
    }

    public void MarkPurged()
    {
        if (DelFlag != "1")
        {
            throw new DomainException("只有回收站中的文档可以彻底删除");
        }
        RaiseDomainEvent(new DocumentPurgedEvent(Id, OssId));
    }

    public void RequestKnowledgeImport(IReadOnlyList<long> knowledgeIds, long operatorId)
    {
        if (knowledgeIds.Count == 0 || knowledgeIds.Any(id => id <= 0))
        {
            throw new DomainException("请选择要导入的知识库");
        }
        var fileName = GetDownloadFileName();
        RaiseDomainEvent(new DocumentImportToKnowledgeRequestedEvent(Id, OssId, fileName, ContentType,
            FileSize, knowledgeIds.Distinct().ToArray(), operatorId));
    }

    public string GetDownloadFileName()
    {
        var suffix = NormalizeSuffix(FileSuffix);
        return Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? Name : Name + suffix;
    }

    public static string NormalizeSuffix(string suffix)
    {
        var value = string.IsNullOrWhiteSpace(suffix) ? "" : suffix.Trim().ToLowerInvariant();
        if (!value.StartsWith('.'))
        {
            value = "." + value;
        }
        if (value.Length is < 2 or > 16)
        {
            throw new DomainException("文件扩展名无效");
        }
        return value;
    }
}
