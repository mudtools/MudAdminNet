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
    /// <summary>后端逐行求值的前端动作集合，前端按“功能码 && allowedActions”渲染。</summary>
    public IReadOnlyList<string> AllowedActions { get; set; } = [];
    /// <summary>当前用户是否已收藏该文档；列表按页批量回填。</summary>
    public bool Favorite { get; set; }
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

public sealed class DocumentBatchKnowledgeImportBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
    public IReadOnlyList<long> KnowledgeIds { get; set; } = [];
}

/// <summary>
/// 批量导入结果：<see cref="SubmittedDocumentIds"/> 为至少向一个目标库发起了导入的文档，
/// <see cref="DuplicatedDocumentIds"/> 为目标库全部已有、整篇跳过的文档。
/// </summary>
public sealed class DocumentBatchKnowledgeImportVo
{
    public IReadOnlyList<long> SubmittedDocumentIds { get; set; } = [];
    public IReadOnlyList<long> DuplicatedDocumentIds { get; set; } = [];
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

public sealed class DocumentShareCreatedVo
{
    public long Id { get; set; }
    public string ShareCode { get; set; } = "";
}

/// <summary>分享续期/重生成：版本用于并发校验，重新生成后旧分享码立即失效。</summary>
public sealed class DocumentShareRenewBo
{
    public int Version { get; set; }
    public DateTime? ExpireTime { get; set; }
    public int? ExpireDays { get; set; }
    public long? MaxVisit { get; set; }
    public bool RegenerateCode { get; set; }
}

public sealed class DocumentPolicyVo
{
    public long MaxUploadBytes { get; set; }
    public IReadOnlyList<string> AllowedExtensions { get; set; } = [];
    public int ShareDefaultExpireDays { get; set; }
    public int ShareMaxExpireDays { get; set; }
    public int RecycleRetentionDays { get; set; }
    public int AccessLogRetentionDays { get; set; }
    public int BatchOperationMaxCount { get; set; }
    public long BatchDownloadMaxBytes { get; set; }
}

public sealed class DocumentRecyclePolicyVo
{
    public int RecycleRetentionDays { get; set; }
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
    /// <summary>查询时间范围内的上传数</summary>
    public int UploadCount { get; set; }
    /// <summary>查询时间范围内的访问次数</summary>
    public int AccessCount { get; set; }
    public int ActiveShareCount { get; set; }
    public int RecycleCount { get; set; }
}

/// <summary>报表时间范围；为空时按近 7 天处理（趋势接口），明细报表为空时统计全部。</summary>
public sealed class DocumentReportQuery
{
    public DateTime? BeginTime { get; set; }
    public DateTime? EndTime { get; set; }
}

/// <summary>按自然日（UTC+8）聚合的上传/访问趋势。</summary>
public sealed class DocumentTrendPointVo
{
    public DateTime Date { get; set; }
    public int UploadCount { get; set; }
    public int AccessCount { get; set; }
}

public sealed class DocumentAccessLogVo
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public string DocumentName { get; set; } = "";
    public string FileSuffix { get; set; } = "";
    public string Action { get; set; } = "";
    public long? UserId { get; set; }
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
    public string? UserName { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreateTime { get; set; }
}

public sealed class DocumentAccessLogQuery : PageQuery
{
    public long? DocumentId { get; set; }
    public long? UserId { get; set; }
    public string? Action { get; set; }
    public DateTime? BeginTime { get; set; }
    public DateTime? EndTime { get; set; }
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
    /// <summary>列表范围：all/mine/shared/recent/favorite；为空等同 all。</summary>
    public string? Scope { get; set; }

    /// <summary>按 ID 精确过滤（选择器已选水合）；为空不限制，仍走 ACL 与数据范围。</summary>
    public IReadOnlyList<long> Ids { get; set; } = [];
}

public sealed class DocumentSharePageQuery : PageQuery
{
    public long? DocumentId { get; set; }
    public string? DocumentName { get; set; }
    public string? ShareCode { get; set; }
    public long? CategoryId { get; set; }
    public string? Status { get; set; }
}

/// <summary>
/// AI 生成文档请求（受控生成：内容来自对话，写入由用户显式触发）：
/// <see cref="Format"/> 支持 docx / xlsx；<see cref="CategoryId"/> 无效时后端回退到默认分类。
/// </summary>
public sealed class DocumentGenerateBo
{
    public string Title { get; set; } = "";
    public string Format { get; set; } = "docx";
    /// <summary>docx 正文（Markdown 子集）；生成 xlsx 时可留空</summary>
    public string? Markdown { get; set; }
    public long CategoryId { get; set; }
    public IReadOnlyList<long> TagIds { get; set; } = [];
    /// <summary>生成 xlsx 时的表格，每项一个工作表</summary>
    public IReadOnlyList<DocumentGenerateSheetBo> Tables { get; set; } = [];
}

/// <summary>生成 xlsx 时的一个工作表：表头与每行列数一致。</summary>
public sealed class DocumentGenerateSheetBo
{
    public string SheetName { get; set; } = "";
    public IReadOnlyList<string> Headers { get; set; } = [];
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; set; } = [];
}
