using NSubstitute;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Modules.DocumentLibrary.ReadModels;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class DocumentReportSqliteTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 11, 30, 1, 0, 0, DateTimeKind.Utc);
    private readonly DocumentTestDatabase _database = new();
    private readonly FakeCurrentUser _currentUser = new();

    public Task InitializeAsync()
    {
        _database.InitializeAsync().GetAwaiter().GetResult();
        _currentUser.LoginUser = new LoginUser
        {
            UserId = 1,
            DeptId = 5,
            Roles = [new RoleDto(10, "用户", "user", "5", "0")]
        };
        _database.Fsql.Insert(new DocumentCategory
        {
            Id = 1, ParentId = 0, Name = "默认分类", Code = "DEFAULT", Version = 1, CreateTime = Now
        }).ExecuteAffrows();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task 概览今日上传与访问应按UTC8自然日半开边界统计()
    {
        var todayFrom = new DateTime(2026, 11, 29, 16, 0, 0, DateTimeKind.Utc);
        var tomorrowFrom = todayFrom.AddDays(1);
        await InsertDocumentAsync(10, todayFrom.AddTicks(-1));
        await InsertDocumentAsync(11, todayFrom);
        await InsertDocumentAsync(12, tomorrowFrom);
        await InsertDocumentAsync(13, Now);
        await InsertLogAsync(1, 10, todayFrom.AddTicks(-1));
        await InsertLogAsync(2, 11, todayFrom);
        await InsertLogAsync(3, 12, tomorrowFrom);
        await InsertLogAsync(4, 13, Now);
        var handler = new GetDocumentOverviewQueryHandler(_database.Fsql, AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));

        var overview = await handler.Handle(new GetDocumentOverviewQuery(null), CancellationToken.None);

        Assert.Equal(4, overview.DocumentCount);
        Assert.Equal(2, overview.TodayUploadCount);
        Assert.Equal(2, overview.TodayAccessCount);
    }

    [Fact]
    public async Task 类型报表与文档列表必须复用同一数据可见性条件()
    {
        await InsertDocumentAsync(30, Now, ownerId: 1);
        await InsertDocumentAsync(31, Now, ownerId: 2);
        var access = AccessChecker();
        var pageHandler = new GetDocumentPageQueryHandler(_database.Fsql,
            new DocumentCategoryRepository(_database.Fsql), access,
            ImportReader(), new DocumentFavoriteRepository(_database.Fsql),
            new DocumentAccessLogRepository(_database.Fsql), _currentUser);
        var reportHandler = new GetDocumentByTypeQueryHandler(access, _currentUser, new FixedTimeProvider(Now));

        var page = await pageHandler.Handle(new GetDocumentPageQuery(new DocumentPageQuery
        {
            PageNum = 1,
            PageSize = 50
        }), CancellationToken.None);
        var report = await reportHandler.Handle(new GetDocumentByTypeQuery(null), CancellationToken.None);

        Assert.Equal(30, Assert.Single(page.Rows).Id);
        var row = Assert.Single(report);
        Assert.Equal("txt", row.FileSuffix);
        Assert.Equal(1, row.DocumentCount);
        Assert.Equal(10, row.TotalSize);
    }

    [Fact]
    public async Task 列表映射应批量回填分类标签与知识库导入状态()
    {
        await InsertDocumentAsync(40, Now);
        await InsertDocumentAsync(41, Now);
        await _database.Fsql.Insert(new DocumentTag
        {
            Id = 1, Name = "合同", Color = "#1677ff", CreateTime = Now
        }).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(new DocumentTagBinding { DocumentId = 40, TagId = 1 }).ExecuteAffrowsAsync();
        var imports = Substitute.For<IDocumentKnowledgeImportReader>();
        imports.GetByDocumentIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DocumentKnowledgeImportStatus>>(
            [
                new DocumentKnowledgeImportStatus(40, 7, "制度库", "Ready")
            ]));
        var handler = new GetDocumentPageQueryHandler(_database.Fsql,
            new DocumentCategoryRepository(_database.Fsql), AccessChecker(), imports,
            new DocumentFavoriteRepository(_database.Fsql),
            new DocumentAccessLogRepository(_database.Fsql), _currentUser);

        var page = await handler.Handle(new GetDocumentPageQuery(new DocumentPageQuery
        {
            PageNum = 1,
            PageSize = 50
        }), CancellationToken.None);

        Assert.Equal(2, page.Total);
        var tagged = Assert.Single(page.Rows, row => row.Id == 40);
        Assert.Equal("默认分类", tagged.CategoryName);
        Assert.Equal(new long[] { 1 }, tagged.TagIds);
        Assert.Equal("合同", Assert.Single(tagged.Tags).Name);
        Assert.Equal("制度库", Assert.Single(tagged.KnowledgeImports).KnowledgeName);
        Assert.Empty(page.Rows.Single(row => row.Id == 41).Tags);
        await imports.Received(1).GetByDocumentIdsAsync(
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 2 && ids.Contains(40) && ids.Contains(41)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 分类报表应复用可见性并按分类汇总()
    {
        await InsertDocumentAsync(50, Now, ownerId: 1);
        await InsertDocumentAsync(51, Now, ownerId: 1);
        await InsertDocumentAsync(52, Now, ownerId: 2);
        var handler = new GetDocumentByCategoryQueryHandler(
            new DocumentCategoryRepository(_database.Fsql), AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));

        var report = await handler.Handle(new GetDocumentByCategoryQuery(null), CancellationToken.None);

        var row = Assert.Single(report);
        Assert.Equal(1, row.CategoryId);
        Assert.Equal("默认分类", row.CategoryName);
        Assert.Equal(2, row.DocumentCount);
        Assert.Equal(20, row.TotalSize);
    }

    [Fact]
    public void 报表查询应只接收时间范围参数()
    {
        var parameters = typeof(GetDocumentByTypeQuery).GetConstructors().Single().GetParameters();

        var parameter = Assert.Single(parameters);
        Assert.Equal("Range", parameter.Name);
        Assert.Equal(typeof(DocumentReportQuery), parameter.ParameterType);
    }

    [Fact]
    public async Task 收藏与最近访问范围应按当前用户过滤并保持访问倒序()
    {
        await InsertDocumentAsync(60, Now, ownerId: 1);
        await InsertDocumentAsync(61, Now, ownerId: 1);
        await InsertDocumentAsync(62, Now, ownerId: 1);
        await _database.Fsql.Insert(new DocumentFavorite
        {
            Id = 1, DocumentId = 60, UserId = 1, CreateTime = Now
        }).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(new DocumentFavorite
        {
            Id = 2, DocumentId = 61, UserId = 1, CreateTime = Now.AddMinutes(-1)
        }).ExecuteAffrowsAsync();
        await InsertLogAsync(10, 61, Now.AddMinutes(-10), userId: 1, action: "Preview");
        await InsertLogAsync(11, 62, Now.AddMinutes(-5), userId: 1, action: "Download");
        var handler = new GetDocumentPageQueryHandler(_database.Fsql,
            new DocumentCategoryRepository(_database.Fsql), AccessChecker(),
            ImportReader(), new DocumentFavoriteRepository(_database.Fsql),
            new DocumentAccessLogRepository(_database.Fsql), _currentUser);

        var favorites = await handler.Handle(new GetDocumentPageQuery(new DocumentPageQuery
        {
            PageNum = 1, PageSize = 50, Scope = "favorite"
        }), CancellationToken.None);
        var recent = await handler.Handle(new GetDocumentPageQuery(new DocumentPageQuery
        {
            PageNum = 1, PageSize = 2, Scope = "recent"
        }), CancellationToken.None);

        Assert.Equal(new long[] { 60, 61 }, favorites.Rows.Select(a => a.Id));
        Assert.All(favorites.Rows, row => Assert.True(row.Favorite));
        Assert.Equal(new long[] { 62, 61 }, recent.Rows.Select(a => a.Id));
        Assert.Equal(2, recent.Total);
    }

    [Fact]
    public async Task 列表Ids过滤应只返回指定文档且仍遵守可见性()
    {
        await InsertDocumentAsync(120, Now, ownerId: 1);
        await InsertDocumentAsync(121, Now, ownerId: 1);
        await InsertDocumentAsync(122, Now, ownerId: 2);
        var handler = new GetDocumentPageQueryHandler(_database.Fsql,
            new DocumentCategoryRepository(_database.Fsql), AccessChecker(), ImportReader(),
            new DocumentFavoriteRepository(_database.Fsql),
            new DocumentAccessLogRepository(_database.Fsql), _currentUser);

        var page = await handler.Handle(new GetDocumentPageQuery(new DocumentPageQuery
        {
            PageNum = 1,
            PageSize = 10,
            Ids = [121, 122]
        }), CancellationToken.None);

        Assert.Equal(1, page.Total);
        Assert.Equal(121, Assert.Single(page.Rows).Id);
    }

    [Fact]
    public async Task 访问日志分页应只返回可见文档并支持过滤()
    {
        await InsertDocumentAsync(70, Now, ownerId: 1);
        await InsertDocumentAsync(71, Now, ownerId: 2);
        await InsertLogAsync(20, 70, Now.AddHours(-2), userId: 1, action: "Preview");
        await InsertLogAsync(21, 70, Now.AddHours(-1), userId: 2, action: "Download");
        await InsertLogAsync(22, 71, Now, userId: 1, action: "Preview");
        var handler = new GetDocumentAccessLogPageQueryHandler(_database.Fsql, AccessChecker(),
            new DocumentAccessLogRepository(_database.Fsql), _currentUser);

        var page = await handler.Handle(new GetDocumentAccessLogPageQuery(new DocumentAccessLogQuery
        {
            PageNum = 1, PageSize = 10
        }), CancellationToken.None);
        var filtered = await handler.Handle(new GetDocumentAccessLogPageQuery(new DocumentAccessLogQuery
        {
            PageNum = 1, PageSize = 10, Action = "Download", UserId = 2
        }), CancellationToken.None);

        Assert.Equal(2, page.Total);
        Assert.Equal(new long[] { 21, 20 }, page.Rows.Select(a => a.Id));
        Assert.Equal("文档70", Assert.Single(filtered.Rows).DocumentName);
    }

    [Fact]
    public async Task 访问趋势应按UTC8自然日填充零值()
    {
        var todayFrom = new DateTime(2026, 11, 29, 16, 0, 0, DateTimeKind.Utc);
        await InsertDocumentAsync(80, todayFrom, ownerId: 1);
        await InsertLogAsync(30, 80, todayFrom.AddHours(1), userId: 1, action: "Preview");
        var handler = new GetDocumentTrendQueryHandler(_database.Fsql, AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));

        var trend = await handler.Handle(new GetDocumentTrendQuery(new DocumentReportQuery
        {
            BeginTime = todayFrom, EndTime = todayFrom.AddDays(1)
        }), CancellationToken.None);

        Assert.Equal(2, trend.Count);
        Assert.Equal(new DateTime(2026, 11, 30), trend[0].Date);
        Assert.Equal(1, trend[0].UploadCount);
        Assert.Equal(1, trend[0].AccessCount);
        Assert.Equal(new DateTime(2026, 12, 1), trend[1].Date);
        Assert.Equal(0, trend[1].UploadCount);
        Assert.Equal(0, trend[1].AccessCount);
    }

    [Fact]
    public async Task 有效分享应只统计未取消未过期未达上限()
    {
        await InsertDocumentAsync(90, Now, ownerId: 1);
        await InsertShareAsync(1, 90, Now.AddDays(1), null, 0);
        await InsertShareAsync(2, 90, Now.AddDays(1), null, 0, cancelledBy: 1);
        await InsertShareAsync(3, 90, Now.AddDays(-1), null, 0);
        await InsertShareAsync(4, 90, Now.AddDays(1), 5, 5);
        var handler = new GetDocumentOverviewQueryHandler(_database.Fsql, AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));

        var overview = await handler.Handle(new GetDocumentOverviewQuery(null), CancellationToken.None);

        Assert.Equal(1, overview.ActiveShareCount);
    }

    [Fact]
    public async Task 回收站文档应排除出总数并单独计数()
    {
        await InsertDocumentAsync(91, Now, ownerId: 1);
        await InsertDocumentAsync(92, Now, ownerId: 1);
        await InsertDocumentAsync(93, Now, ownerId: 1);
        await _database.Fsql.Update<Document>(93).Set(a => a.DelFlag, "1").ExecuteAffrowsAsync();
        var handler = new GetDocumentOverviewQueryHandler(_database.Fsql, AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));

        var overview = await handler.Handle(new GetDocumentOverviewQuery(null), CancellationToken.None);

        Assert.Equal(2, overview.DocumentCount);
        Assert.Equal(1, overview.RecycleCount);
    }

    [Fact]
    public async Task 类型与分类报表传区间时只统计区间内新建文档()
    {
        await InsertDocumentAsync(101,
            new DateTime(2026, 11, 25, 0, 0, 0, DateTimeKind.Utc), ownerId: 1);
        await InsertDocumentAsync(102,
            new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc), ownerId: 1);
        var range = new DocumentReportQuery
        {
            BeginTime = new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc)
        };
        var typeHandler = new GetDocumentByTypeQueryHandler(AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));
        var categoryHandler = new GetDocumentByCategoryQueryHandler(
            new DocumentCategoryRepository(_database.Fsql), AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));

        var typeReport = await typeHandler.Handle(new GetDocumentByTypeQuery(range),
            CancellationToken.None);
        var categoryReport = await categoryHandler.Handle(new GetDocumentByCategoryQuery(range),
            CancellationToken.None);

        Assert.Equal(1, Assert.Single(typeReport).DocumentCount);
        Assert.Equal(1, Assert.Single(categoryReport).DocumentCount);
    }

    [Fact]
    public async Task 概览区间上传访问随区间变化而文档总数不变()
    {
        var inRange = new DateTime(2026, 11, 25, 0, 0, 0, DateTimeKind.Utc);
        var outRange = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc);
        await InsertDocumentAsync(111, inRange, ownerId: 1);
        await InsertDocumentAsync(112, outRange, ownerId: 1);
        await InsertLogAsync(50, 111, inRange, userId: 1);
        await InsertLogAsync(51, 112, outRange, userId: 1);
        var range = new DocumentReportQuery
        {
            BeginTime = new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc)
        };
        var handler = new GetDocumentOverviewQueryHandler(_database.Fsql, AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));

        var overview = await handler.Handle(new GetDocumentOverviewQuery(range), CancellationToken.None);

        Assert.Equal(2, overview.DocumentCount);
        Assert.Equal(1, overview.UploadCount);
        Assert.Equal(1, overview.AccessCount);
    }

    [Fact]
    public async Task 报表范围反向或超过一年应拒绝()
    {
        var handler = new GetDocumentOverviewQueryHandler(_database.Fsql, AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));
        var reversed = new DocumentReportQuery
        {
            BeginTime = new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 11, 24, 0, 0, 0, DateTimeKind.Utc)
        };
        var tooLong = new DocumentReportQuery { BeginTime = Now.AddDays(-400), EndTime = Now };

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new GetDocumentOverviewQuery(reversed), CancellationToken.None).AsTask());
        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new GetDocumentOverviewQuery(tooLong), CancellationToken.None).AsTask());
    }


    private async Task InsertShareAsync(long id, long documentId, DateTime expireTime, long? maxVisit,
        long visitCount, long? cancelledBy = null)
    {
        await _database.Fsql.Insert(new DocumentShare
        {
            Id = id,
            DocumentId = documentId,
            ShareCode = $"code{id}",
            ExpireTime = expireTime,
            MaxVisit = maxVisit,
            VisitCount = visitCount,
            CancelledBy = cancelledBy,
            CancelledTime = cancelledBy is null ? null : Now,
            CreateTime = Now,
            Version = 1
        }).ExecuteAffrowsAsync();
    }

    private DocumentAccessChecker AccessChecker()
    {
        var grants = Substitute.For<IResourceGrantService>();
        grants.GetGrantedResourceIdsAsync(Arg.Any<ResourceAccessDescriptor>(),
                Arg.Any<ResourceAccessContext>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Array.Empty<long>()));
        var contexts = Substitute.For<IResourceAccessContextFactory>();
        contexts.CreateAsync(Arg.Any<ResourceAccessDescriptor>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ResourceAccessContext(1, false, [10], 5, [5], null)));
        return new(_database.Fsql, _currentUser, DataScope(), grants, contexts);
    }

    private static IDataScopeService DataScope()
    {
        var scope = Substitute.For<IDataScopeService>();
        scope.GetDeptAndChildAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>([call.Arg<long>()]));
        scope.GetRoleCustomAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));
        return scope;
    }

    private static IDocumentKnowledgeImportReader ImportReader()
    {
        var reader = Substitute.For<IDocumentKnowledgeImportReader>();
        reader.GetByDocumentIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DocumentKnowledgeImportStatus>>([]));
        return reader;
    }

    private async Task InsertDocumentAsync(long id, DateTime createTime, long ownerId = 1)
    {
        var document = Document.Create($"文档{id}", $"DOC_{id}", 1, id + 1000, ".txt", "text/plain", 10,
            ownerId, ownerId == 1 ? 5 : 6, createTime);
        document.Id = id;
        document.CreateTime = createTime;
        await _database.Fsql.Insert(document).ExecuteAffrowsAsync();
    }

    private async Task InsertLogAsync(long id, long documentId, DateTime createTime, long? userId = null,
        string action = "Preview")
    {
        await _database.Fsql.Insert(new DocumentAccessLog
        {
            Id = id,
            DocumentId = documentId,
            UserId = userId,
            Action = action,
            CreateTime = createTime
        }).ExecuteAffrowsAsync();
    }
}
