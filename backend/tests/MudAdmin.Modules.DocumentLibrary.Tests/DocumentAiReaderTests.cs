using FreeSql;

using Mediator;

using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Application.Behaviors;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Modules.DocumentLibrary.ReadModels;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

/// <summary>
/// AI 文档只读端口与受控生成（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.2 / §8.1）：
/// 功能权限门先于 ACL、可见性与列表同口径、读取切片与续读、AiRead 留痕、生成命令分类兜底与补偿。
/// </summary>
public sealed class DocumentAiReaderTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 12, 1, 2, 0, 0, DateTimeKind.Utc);
    private const string AccessDenied = "文档不存在或无权访问";

    private readonly DocumentTestDatabase _database = new();
    private readonly FakeCurrentUser _currentUser = new();

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        // 默认给齐两个文档功能权限；各用例按需削减，验证权限门先于 ACL 生效
        _currentUser.LoginUser = User(1, "document:list", "document:document:preview");
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task 无文档列表权限时搜索被拒绝且不触达读取命令()
    {
        _currentUser.LoginUser = User(1);
        var mediator = Substitute.For<IMediator>();
        var reader = Reader(mediator);

        var error = await Assert.ThrowsAsync<NotPermissionException>(
            async () => await reader.SearchAsync(new AiDocumentSearchCriteria(null, null, null, 10)));

        Assert.Equal(AccessDenied, error.Message);
        await mediator.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReadDocumentContentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无预览权限时读取被拒绝且不写审计()
    {
        _currentUser.LoginUser = User(1, "document:list");
        var mediator = Substitute.For<IMediator>();
        var reader = Reader(mediator);

        var error = await Assert.ThrowsAsync<NotPermissionException>(
            async () => await reader.ReadAsync(new AiDocumentReadRequest(10, 0, 100), Limits(100)));

        Assert.Equal(AccessDenied, error.Message);
        await mediator.DidNotReceiveWithAnyArgs().Send(Arg.Any<ReadDocumentContentCommand>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无分类权限时分类列表被拒绝()
    {
        _currentUser.LoginUser = User(1, "document:document:preview");
        var reader = Reader(Substitute.For<IMediator>());

        var error = await Assert.ThrowsAsync<NotPermissionException>(
            async () => await reader.ListCategoriesAsync());

        Assert.Equal(AccessDenied, error.Message);
    }

    [Fact]
    public async Task 超管通配权限放行并返回文档()
    {
        _currentUser.LoginUser = User(1, "*:*:*");
        var reader = Reader(Substitute.For<IMediator>());
        await InsertDocumentAsync(10, ownerId: 2);

        var rows = await reader.SearchAsync(new AiDocumentSearchCriteria(null, null, null, 10));

        var document = Assert.Single(rows);
        Assert.Equal(10, document.Id);
    }

    [Fact]
    public async Task 搜索只返回当前用户可见的文档()
    {
        var reader = Reader(Substitute.For<IMediator>());
        await InsertDocumentAsync(10, ownerId: 1);
        // 他人草稿：没有显式授权时不得进入 AI 检索结果
        await InsertDocumentAsync(11, ownerId: 2);

        var rows = await reader.SearchAsync(new AiDocumentSearchCriteria(null, null, null, 10));

        Assert.Contains(rows, item => item.Id == 10);
        Assert.DoesNotContain(rows, item => item.Id == 11);
    }

    [Fact]
    public async Task 关键字与分类过滤在搜索结果中生效()
    {
        await InsertCategoryAsync(1, "制度");
        await InsertCategoryAsync(2, "财务");
        var reader = Reader(Substitute.For<IMediator>());
        await InsertDocumentAsync(10, ownerId: 1, name: "员工手册", categoryId: 1);
        await InsertDocumentAsync(11, ownerId: 1, name: "报销制度", categoryId: 2);

        var byKeyword = await reader.SearchAsync(new AiDocumentSearchCriteria("员工", null, null, 10));
        var byCategory = await reader.SearchAsync(new AiDocumentSearchCriteria(null, 2, null, 10));

        Assert.Equal([10L], byKeyword.Select(item => item.Id));
        Assert.Equal([11L], byCategory.Select(item => item.Id));
    }

    [Fact]
    public async Task 读取复用既有命令并写入AiRead审计动作()
    {
        var document = NewDocument(10);
        var mediator = MediatorReturning(document, 100);
        var reader = Reader(mediator, DocumentTextResult.Ok(new string('a', 100)));

        var content = await reader.ReadAsync(new AiDocumentReadRequest(10, 10, 20), Limits(100));

        await mediator.Received(1).Send(
            Arg.Is<ReadDocumentContentCommand>(command => command.DocumentId == 10 && command.AuditAction == "AiRead"),
            Arg.Any<CancellationToken>());
        Assert.Equal(20, content.ReturnedChars);
        Assert.Equal(20, content.Text.Length);
        Assert.Equal(30, content.NextOffset);
        Assert.True(content.Truncated);
        Assert.False(content.ParseTruncated);
    }

    [Fact]
    public async Task 解析截断与切片截断语义分离()
    {
        var mediator = MediatorReturning(NewDocument(10), 100);
        var reader = Reader(mediator, DocumentTextResult.Ok(new string('a', 100), truncated: true));

        var content = await reader.ReadAsync(new AiDocumentReadRequest(10, 0, 100), Limits(100));

        Assert.False(content.Truncated);
        Assert.True(content.ParseTruncated);
        Assert.Null(content.NextOffset);
    }

    [Fact]
    public async Task 读取失败统一为不存在或无权访问()
    {
        var mediator = Substitute.For<IMediator>();
#pragma warning disable CA2012
        mediator.Send(Arg.Any<ReadDocumentContentCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromException<DocumentContentResult?>(new NotPermissionException("无权访问该文档")));
#pragma warning restore CA2012
        var reader = Reader(mediator);

        var error = await Assert.ThrowsAsync<NotPermissionException>(
            async () => await reader.ReadAsync(new AiDocumentReadRequest(99, 0, 100), Limits(100)));

        Assert.Equal(AccessDenied, error.Message);
    }

    [Fact]
    public async Task 生成文档默认落草稿并回退默认分类()
    {
        await InsertCategoryAsync(2, "未分类", sort: 9);
        await InsertCategoryAsync(3, "制度", sort: 1);
        var fileStore = new FakeDocumentFileStore();
        var repository = Substitute.For<IDocumentRepository>();
        Document? saved = null;
        repository.AddAsync(Arg.Any<Document>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                saved = call.Arg<Document>();
                saved.Id = 500;
                return Task.CompletedTask;
            });
        var handler = GenerateHandler(fileStore, repository);

        var id = await handler.Handle(new GenerateDocumentCommand(new DocumentGenerateBo
        {
            Title = "季度总结",
            Format = "docx",
            Markdown = "# 第一节\n正文",
            CategoryId = 0
        }), CancellationToken.None);

        Assert.Equal(500, id);
        Assert.NotNull(saved);
        Assert.Equal(DocumentStatuses.Draft, saved.Status);
        Assert.Equal(".docx", saved.FileSuffix);
        Assert.Equal(2, saved.CategoryId);
        Assert.Equal(1, fileStore.WriteCalls);
    }

    [Fact]
    public async Task 生成xlsx复用既有导出端口()
    {
        await InsertCategoryAsync(2, "未分类", sort: 1);
        var excelExporter = Substitute.For<IExcelExporter>();
        excelExporter.ExportSheetsAsync(Arg.Any<IReadOnlyList<(string, IReadOnlyList<string>,
                IReadOnlyList<IReadOnlyList<object?>>)>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new byte[] { 1, 2, 3 }));
        var handler = GenerateHandler(new FakeDocumentFileStore(), Substitute.For<IDocumentRepository>(),
            excelExporter);

        await handler.Handle(new GenerateDocumentCommand(new DocumentGenerateBo
        {
            Title = "统计表",
            Format = "xlsx",
            Tables =
            [
                new DocumentGenerateSheetBo
                {
                    SheetName = "汇总",
                    Headers = ["名称", "数量"],
                    Rows = [["甲", "1"], ["乙", "2"]]
                }
            ]
        }), CancellationToken.None);

        await excelExporter.Received(1).ExportSheetsAsync(Arg.Any<IReadOnlyList<(string, IReadOnlyList<string>,
            IReadOnlyList<IReadOnlyList<object?>>)>>(), "统计表", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 生成时没有任何分类返回可读错误()
    {
        var handler = GenerateHandler(new FakeDocumentFileStore(), Substitute.For<IDocumentRepository>());

        var error = await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new GenerateDocumentCommand(new DocumentGenerateBo
            {
                Title = "季度总结",
                Format = "docx",
                Markdown = "正文"
            }), CancellationToken.None));

        Assert.Contains("文档分类", error.Message);
    }

    [Fact]
    public async Task 落库失败后补偿删除已写入的对象()
    {
        await InsertCategoryAsync(2, "未分类", sort: 1);
        var fileStore = new FakeDocumentFileStore();
        var repository = Substitute.For<IDocumentRepository>();
        repository.AddAsync(Arg.Any<Document>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("database unavailable")));
        var handler = GenerateHandler(fileStore, repository);
        var command = new GenerateDocumentCommand(new DocumentGenerateBo
        {
            Title = "季度总结",
            Format = "docx",
            Markdown = "正文"
        });
        var behavior = new TransactionPipelineBehavior<GenerateDocumentCommand, long>(
            Substitute.For<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>());

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await behavior.Handle(command, (message, ct) => handler.Handle(message, ct), CancellationToken.None));
        await command.CompensateAsync();

        Assert.Equal(1, fileStore.WriteCalls);
        Assert.Equal(1, fileStore.DeleteCalls);
        Assert.Empty(fileStore.Objects);
    }

    private DocumentAiReader Reader(IMediator mediator, DocumentTextResult? extraction = null)
        => new(mediator, _database.Fsql, _currentUser, Substitute.For<IClientInfo>(), AccessChecker(),
            new DocumentCategoryRepository(_database.Fsql), new DocumentTagRepository(_database.Fsql),
            Extractor(extraction ?? DocumentTextResult.Ok("正文")));

    private GenerateDocumentCommandHandler GenerateHandler(FakeDocumentFileStore fileStore,
        IDocumentRepository repository, IExcelExporter? excelExporter = null)
    {
        var docxGenerator = Substitute.For<IDocumentDocxGenerator>();
        docxGenerator.Generate(Arg.Any<DocumentDocxRequest>())
            .Returns(new DocumentGenerateResult("PK\u0003\u0004"u8.ToArray(), "文档.docx",
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document"));
        return new(docxGenerator,
            excelExporter ?? Substitute.For<IExcelExporter>(),
            fileStore, repository, new DocumentCategoryRepository(_database.Fsql),
            new DocumentTagRepository(_database.Fsql), _currentUser, CodeGenerator(),
            Options.Create(new DocumentLibraryOptions()), new FixedTimeProvider(Now));
    }

    private static IBillCodeGenerator CodeGenerator()
    {
        var generator = Substitute.For<IBillCodeGenerator>();
        generator.NextAsync(Arg.Any<BillCodeRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => new BillCodeResult($"T{Guid.NewGuid():N}", "DOC", "2026", 1,
                DateTimeOffset.UtcNow));
        return generator;
    }

    private static IMediator MediatorReturning(Document document, int textLength)
    {
        var mediator = Substitute.For<IMediator>();
        var bytes = System.Text.Encoding.UTF8.GetBytes(new string('a', textLength));
        var result = new DocumentContentResult(
            new DocumentStoredFile(document.OssId, document.GetDownloadFileName(), document.ContentType,
                bytes.Length, new MemoryStream(bytes)), document);
#pragma warning disable CA2012
        mediator.Send(Arg.Any<ReadDocumentContentCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<DocumentContentResult?>(result));
#pragma warning restore CA2012
        return mediator;
    }

    private static IDocumentTextExtractor Extractor(DocumentTextResult result)
    {
        var extractor = Substitute.For<IDocumentTextExtractor>();
        extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(result));
        return extractor;
    }

    private static AiDocumentReadLimits Limits(int maxParseChars) => new(20 * 1024 * 1024, 30, maxParseChars);

    private static Document NewDocument(long id)
    {
        var document = Document.Create($"文档{id}", $"DOC_{id}", 1, id + 1000, ".txt", "text/plain", 10, 1, 5, Now);
        document.Id = id;
        return document;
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
        var scope = Substitute.For<IDataScopeService>();
        scope.GetDeptAndChildAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>([call.Arg<long>()]));
        scope.GetRoleCustomAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));
        return new(_database.Fsql, _currentUser, scope, grants, contexts);
    }

    private async Task InsertDocumentAsync(long id, long ownerId, string? name = null, long categoryId = 1)
    {
        var document = Document.Create(name ?? $"文档{id}", $"DOC_{id}", categoryId, id + 1000, ".txt",
            "text/plain", 10, ownerId, 5, Now);
        document.Id = id;
        await _database.Fsql.Insert(document).ExecuteAffrowsAsync();
    }

    private async Task InsertCategoryAsync(long id, string name, int sort = 1)
        => await _database.Fsql.Insert(new DocumentCategory
        {
            Id = id,
            ParentId = 0,
            Name = name,
            Code = $"C{id}",
            Sort = sort,
            Version = 1,
            CreateTime = Now
        }).ExecuteAffrowsAsync();

    private static LoginUser User(long id, params string[] permissions) => new()
    {
        UserId = id,
        DeptId = 5,
        Username = $"user{id}",
        Nickname = $"用户{id}",
        MenuPermission = permissions.ToHashSet(StringComparer.Ordinal),
        RolePermission = permissions.Contains("*:*:*", StringComparer.Ordinal)
            ? new HashSet<string>(StringComparer.Ordinal) { "*:*:*" }
            : new HashSet<string>(StringComparer.Ordinal)
    };
}
