using Mediator;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.DocumentLibrary.Application;

public sealed record GetDocumentPageQuery(DocumentPageQuery Page) : IQuery<PageResult<DocumentVo>>;
public sealed record GetDocumentQuery(long Id) : IQuery<DocumentVo?>;
public sealed record GetCategoryTreeQuery : IQuery<IReadOnlyList<DocumentCategoryVo>>;
public sealed record GetTagPageQuery(PageQuery Page, string? Keyword) : IQuery<PageResult<DocumentTagVo>>;
public sealed record GetRecyclePageQuery(DocumentPageQuery Page) : IQuery<PageResult<DocumentVo>>;
public sealed record GetPermissionPageQuery(DocumentPageQuery Page) : IQuery<PageResult<DocumentVo>>;
public sealed record GetDocumentPermissionsQuery(long DocumentId) : IQuery<IReadOnlyList<DocumentPermissionVo>>;
public sealed record GetSharePageQuery(DocumentSharePageQuery Page) : IQuery<PageResult<DocumentShareVo>>;
public sealed record ResolveShareQuery(ResolveDocumentShareBo Body) : IQuery<DocumentShareResolveVo>;
public sealed record GetDocumentOverviewQuery : IQuery<DocumentOverviewVo>;
public sealed record GetDocumentByTypeQuery : IQuery<IReadOnlyList<DocumentTypeReportItemVo>>;
public sealed record GetDocumentByCategoryQuery : IQuery<IReadOnlyList<DocumentCategoryReportItemVo>>;
