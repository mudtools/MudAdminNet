using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.DocumentLibrary.Events;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

/// <summary>文档生命周期状态。</summary>
public static class DocumentStatuses
{
    /// <summary>草稿：上传后初始状态，可编辑。</summary>
    public const string Draft = "Draft";

    /// <summary>已发布：对外可见。</summary>
    public const string Published = "Published";

    /// <summary>已归档：需重新发布后才能编辑。</summary>
    public const string Archived = "Archived";
}

/// <summary>文档操作类型，用于操作日志。</summary>
public static class DocumentActions
{
    /// <summary>查看。</summary>
    public const string View = "View";

    /// <summary>下载。</summary>
    public const string Download = "Download";

    /// <summary>编辑。</summary>
    public const string Edit = "Edit";

    /// <summary>删除。</summary>
    public const string Delete = "Delete";

    /// <summary>分享。</summary>
    public const string Share = "Share";

    /// <summary>发布。</summary>
    public const string Publish = "Publish";

    /// <summary>归档。</summary>
    public const string Archive = "Archive";
}

/// <summary>文档聚合：承载文件元数据、生命周期状态与回收站语义。</summary>
public sealed class Document : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>文档主键。</summary>
    public long Id { get; set; }

    /// <summary>文档名称。</summary>
    public string Name { get; set; } = "";

    /// <summary>文档编号。</summary>
    public string Code { get; set; } = "";

    /// <summary>所属分类主键。</summary>
    public long CategoryId { get; set; }

    /// <summary>对象存储主键。</summary>
    public long OssId { get; set; }

    /// <summary>文件扩展名（含前导点，规范化为小写）。</summary>
    public string FileSuffix { get; set; } = "";

    /// <summary>文件 MIME 类型。</summary>
    public string ContentType { get; set; } = "application/octet-stream";

    /// <summary>文件字节数。</summary>
    public long FileSize { get; set; }

    /// <summary>文档状态（见 <see cref="DocumentStatuses"/>）。</summary>
    public string Status { get; set; } = DocumentStatuses.Draft;

    /// <summary>文档归属用户主键。</summary>
    public long OwnerId { get; set; }

    /// <summary>文档归属部门主键。</summary>
    public long? OwnerDeptId { get; set; }

    /// <summary>移入回收站的操作人主键。</summary>
    public long? DeletedBy { get; set; }

    /// <summary>移入回收站的时间（UTC）。</summary>
    public DateTime? DeletedTime { get; set; }

    /// <summary>新建文档，初始为草稿；校验名称、编号、分类、文件与扩展名。</summary>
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

    /// <summary>更新名称与分类；已归档文档须先重新发布。</summary>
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

    /// <summary>发布草稿或已归档文档。</summary>
    public void Publish()
    {
        if (Status is not (DocumentStatuses.Draft or DocumentStatuses.Archived))
        {
            throw new DomainException("只有草稿或已归档文档可以发布");
        }
        Status = DocumentStatuses.Published;
    }

    /// <summary>归档已发布文档。</summary>
    public void Archive()
    {
        if (Status != DocumentStatuses.Published)
        {
            throw new DomainException("只有已发布文档可以归档");
        }
        Status = DocumentStatuses.Archived;
    }

    /// <summary>移入回收站，记录操作人与时间。</summary>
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

    /// <summary>从回收站恢复，清空删除痕迹。</summary>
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

    /// <summary>发起彻底删除：抛出清理对象存储文件的领域事件。</summary>
    public void MarkPurged()
    {
        if (DelFlag != "1")
        {
            throw new DomainException("只有回收站中的文档可以彻底删除");
        }
        RaiseDomainEvent(new DocumentPurgedEvent(Id, OssId));
    }

    /// <summary>发起向指定知识库导入的请求，抛出领域事件交给消费者执行。</summary>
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

    /// <summary>取下载文件名：名称未带扩展名时补上规范化后缀。</summary>
    public string GetDownloadFileName()
    {
        var suffix = NormalizeSuffix(FileSuffix);
        return Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? Name : Name + suffix;
    }

    /// <summary>规范化扩展名：转小写、补前导点，并校验长度在 2~16 之间。</summary>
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
