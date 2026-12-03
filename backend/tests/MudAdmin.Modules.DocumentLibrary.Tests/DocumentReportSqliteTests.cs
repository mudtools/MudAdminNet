using NSubstitute;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Modules.DocumentLibrary.ReadModels;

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

        var overview = await handler.Handle(new GetDocumentOverviewQuery(), CancellationToken.None);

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
            new DocumentCategoryRepository(_database.Fsql, TimeProvider.System), access,
            ImportReader(), _currentUser);
        var reportHandler = new GetDocumentByTypeQueryHandler(access, _currentUser);

        var page = await pageHandler.Handle(new GetDocumentPageQuery(new DocumentPageQuery
        {
            PageNum = 1,
            PageSize = 50
        }), CancellationToken.None);
        var report = await reportHandler.Handle(new GetDocumentByTypeQuery(), CancellationToken.None);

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
            new DocumentCategoryRepository(_database.Fsql, TimeProvider.System), AccessChecker(), imports,
            _currentUser);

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
            new DocumentCategoryRepository(_database.Fsql, TimeProvider.System), AccessChecker(), _currentUser);

        var report = await handler.Handle(new GetDocumentByCategoryQuery(), CancellationToken.None);

        var row = Assert.Single(report);
        Assert.Equal(1, row.CategoryId);
        Assert.Equal("默认分类", row.CategoryName);
        Assert.Equal(2, row.DocumentCount);
        Assert.Equal(20, row.TotalSize);
    }

    [Fact]
    public void 报表查询应由服务端固定统计区间()
    {
        var parameters = typeof(GetDocumentByTypeQuery).GetConstructors().Single().GetParameters();

        Assert.Empty(parameters);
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

    private async Task InsertLogAsync(long id, long documentId, DateTime createTime)
    {
        await _database.Fsql.Insert(new DocumentAccessLog
        {
            Id = id,
            DocumentId = documentId,
            Action = "Preview",
            CreateTime = createTime
        }).ExecuteAffrowsAsync();
    }
}
