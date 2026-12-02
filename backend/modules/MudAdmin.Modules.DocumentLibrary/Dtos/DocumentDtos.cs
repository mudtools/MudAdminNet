using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.DocumentLibrary.Dtos;

public sealed class DocumentVo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public long CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public long OssId { get; set; }
    public string FileSuffix { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long FileSize { get; set; }
    public string Status { get; set; } = "";
    public long OwnerId { get; set; }
    public long? OwnerDeptId { get; set; }
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(OwnerId))]
    public string? OwnerName { get; set; }
    public IReadOnlyList<long> TagIds { get; set; } = [];
    public IReadOnlyList<DocumentTagVo> Tags { get; set; } = [];
    public IReadOnlyList<DocumentKnowledgeImportStatus> KnowledgeImports { get; set; } = [];
    public int Version { get; set; }
    public bool Deleted { get; set; }
    public long? DeletedBy { get; set; }
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(DeletedBy))]
    public string? DeletedByName { get; set; }
    public DateTime? DeletedTime { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

public sealed class DocumentUpdateBo
{
    public long Id { get; set; }
    public int Version { get; set; }
    public string Name { get; set; } = "";
    public long CategoryId { get; set; }
    public IReadOnlyList<long> TagIds { get; set; } = [];
}

public sealed class DocumentBatchMoveBo
{
    public IReadOnlyList<long> Ids { get; set; } = [];
    public long CategoryId { get; set; }
}

public sealed class DocumentBatchBo
{
    public IReadOnlyList<long> Ids { get; set; } = [];
}

public sealed class DocumentImportKnowledgeBo
{
    public IReadOnlyList<long> KnowledgeIds { get; set; } = [];
}

public sealed class DocumentCategoryVo
{
    public long Id { get; set; }
    public long ParentId { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string? Color { get; set; }
    public string? Icon { get; set; }
    public int Sort { get; set; }
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
    public IReadOnlyList<DocumentCategoryVo> Children { get; set; } = [];
}

public sealed class DocumentCategoryBo
{
    public long Id { get; set; }
    public long ParentId { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string? Color { get; set; }
    public string? Icon { get; set; }
    public int Sort { get; set; }
    public string? Description { get; set; }
    public int? Version { get; set; }
}

public sealed class DocumentTagVo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Color { get; set; }
    public int UseCount { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

public sealed class DocumentTagBo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Color { get; set; }
}

public sealed class DocumentPermissionVo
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
}

public sealed class DocumentPermissionBo
{
    public string SubjectType { get; set; } = "";
    public long SubjectId { get; set; }
    public bool CanView { get; set; }
    public bool CanDownload { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanShare { get; set; }
}

public sealed class SetDocumentPermissionsBo
{
    public int Version { get; set; }
    public IReadOnlyList<DocumentPermissionBo> Permissions { get; set; } = [];
}

public sealed class DocumentShareVo
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public string DocumentName { get; set; } = "";
    public long CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public long? CreateBy { get; set; }
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(CreateBy))]
    public string? CreateByName { get; set; }
    public string ShareCode { get; set; } = "";
    public bool HasPassword { get; set; }
    public DateTime ExpireTime { get; set; }
    public long VisitCount { get; set; }
    public long? MaxVisit { get; set; }
    public bool IsCancelled { get; set; }
    public bool IsExpired { get; set; }
    public bool IsExhausted { get; set; }
    public int Version { get; set; }
    public DateTime? CreateTime { get; set; }
}

public sealed class CreateDocumentShareBo
{
    public long DocumentId { get; set; }
    public string? Password { get; set; }
    public DateTime? ExpireTime { get; set; }
    public int? ExpireDays { get; set; }
    public long? MaxVisit { get; set; }
}

public sealed class ResolveDocumentShareBo
{
    public string Code { get; set; } = "";
    public string? Password { get; set; }
}

public sealed class DocumentShareContentBo
{
    public string Code { get; set; } = "";
    public string? Password { get; set; }
    public bool Download { get; set; }
}

public sealed class DocumentShareResolveVo
{
    public string FileName { get; set; } = "";
    public string FileSuffix { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long FileSize { get; set; }
    public bool RequiresPassword { get; set; }
    public DateTime ExpireTime { get; set; }
}

public sealed class DocumentOverviewVo
{
    public int DocumentCount { get; set; }
    public long TotalSize { get; set; }
    public int TodayUploadCount { get; set; }
    public int TodayAccessCount { get; set; }
    public int ActiveShareCount { get; set; }
    public int RecycleCount { get; set; }
}

public sealed class DocumentTypeReportItemVo
{
    public string FileSuffix { get; set; } = "";
    public int DocumentCount { get; set; }
    public long TotalSize { get; set; }
}

public sealed class DocumentCategoryReportItemVo
{
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = "";
    public int DocumentCount { get; set; }
    public long TotalSize { get; set; }
}

public sealed class DocumentPageQuery : PageQuery
{
    public string? Keyword { get; set; }
    public long? CategoryId { get; set; }
    public IReadOnlyList<long> TagIds { get; set; } = [];
    public string? Status { get; set; }
}

public sealed class DocumentSharePageQuery : PageQuery
{
    public long? DocumentId { get; set; }
    public string? DocumentName { get; set; }
    public string? ShareCode { get; set; }
    public long? CategoryId { get; set; }
    public string? Status { get; set; }
}
