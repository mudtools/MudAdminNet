using System.Reflection;

using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Application.Behaviors;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Application.Validators;
using MudAdmin.Modules.DocumentLibrary.Controllers;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Modules.DocumentLibrary.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence.ResourceAuthorization;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class DocumentApplicationSecurityTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);
    private readonly DocumentTestDatabase _database = new();
    private readonly FakeCurrentUser _currentUser = new();

    public Task InitializeAsync()
    {
        _database.InitializeAsync().GetAwaiter().GetResult();
        _currentUser.LoginUser = User(1);
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task 上传成功应写入文件并绑定标签()
    {
        var fileStore = new FakeDocumentFileStore();
        var repository = Substitute.For<IDocumentRepository>();
        repository.AddAsync(Arg.Any<Document>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<Document>().Id = 100;
            return Task.CompletedTask;
        });
        var categories = Substitute.For<IDocumentCategoryRepository>();
        categories.GetAsync(1, Arg.Any<CancellationToken>()).Returns(Category(1));
        var tags = Substitute.For<IDocumentTagRepository>();
        tags.GetAsync(2, Arg.Any<CancellationToken>()).Returns(new DocumentTag { Id = 2, Name = "合同" });
        var handler = new UploadDocumentCommandHandler(fileStore, repository, categories, tags, _currentUser,
            CodeGenerator(), Options.Create(new DocumentLibraryOptions()), new FixedTimeProvider(Now));
        using var content = new MemoryStream("hello"u8.ToArray());

        var id = await handler.Handle(new UploadDocumentCommand("合同.txt", null, "text/plain", 5,
            content, 1, [2, 2]), CancellationToken.None);

        Assert.Equal(100, id);
        Assert.Equal(1, fileStore.WriteCalls);
        Assert.True(fileStore.Objects.ContainsKey(1));
        await repository.Received(1).ReplaceTagsAsync(100, Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 2, 2 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 上传接口标签参数必须支持重复表单值()
    {
        var upload = typeof(DocumentController).GetMethod(nameof(DocumentController.Upload));
        var parameter = Assert.Single(upload!.GetParameters(), item => item.Name == "tagIds");

        Assert.True(typeof(IEnumerable<long>).IsAssignableFrom(parameter.ParameterType));
    }

    [Fact]
    public async Task 文档落库失败应登记OSS补偿且补偿重复调用安全()
    {
        var fileStore = new FakeDocumentFileStore();
        var repository = Substitute.For<IDocumentRepository>();
        repository.AddAsync(Arg.Any<Document>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("database unavailable")));
        var categories = Substitute.For<IDocumentCategoryRepository>();
        categories.GetAsync(1, Arg.Any<CancellationToken>()).Returns(Category(1));
        var handler = new UploadDocumentCommandHandler(fileStore, repository, categories,
            Substitute.For<IDocumentTagRepository>(), _currentUser, CodeGenerator(),
            Options.Create(new DocumentLibraryOptions()), new FixedTimeProvider(Now));
        var behavior = new TransactionPipelineBehavior<UploadDocumentCommand, long>(Substitute.For<IUnitOfWork>());
        var command = new UploadDocumentCommand("合同.txt", null, "text/plain", 5,
            new MemoryStream("hello"u8.ToArray()), 1, []);
        using var content = (MemoryStream)command.Content;

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await behavior.Handle(command,
            (message, ct) => handler.Handle(message, ct), CancellationToken.None));
        await command.CompensateAsync();
        await command.CompensateAsync();

        Assert.Equal(1, fileStore.DeleteCalls);
        Assert.Empty(fileStore.Objects);
    }

    [Fact]
    public async Task 事务提交失败应回滚并执行上传补偿()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        unitOfWork.CommitAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("commit failed")));
        // 与生产装配一致：补偿行为在事务行为外层，回滚完成后才执行补偿。
        var transaction = new TransactionPipelineBehavior<UploadDocumentCommand, long>(unitOfWork);
        var behavior = new CompensationBehavior<UploadDocumentCommand, long>();
        var command = new UploadDocumentCommand("合同.txt", null, "text/plain", 5,
            new MemoryStream("hello"u8.ToArray()), 1, []);
        using var content = (MemoryStream)command.Content;
        var compensations = 0;
        command.SetCompensation(() =>
        {
            compensations++;
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await behavior.Handle(command,
            (message, cancellationToken) => transaction.Handle(message,
                (_, _) => ValueTask.FromResult(100L), cancellationToken),
            CancellationToken.None));

        Assert.Equal(1, compensations);
        await unitOfWork.Received(1).RollbackAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非所有者不得设置授权且不得改变版本()
    {
        await InsertDocumentAsync(100, ownerId: 1);
        _currentUser.LoginUser = User(2);
        var handler = new SaveDocumentGrantsCommandHandler(Repository(), AccessChecker(),
            Substitute.For<IResourceGrantService>(), _currentUser, new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<NotPermissionException>(async () => await handler.Handle(
            new SaveDocumentGrantsCommand(100, new SaveResourceGrantsBo { Version = 1 }), CancellationToken.None));

        Assert.Equal(1, (await Repository().GetAsync(100))!.Version);
        Assert.Equal(0, await _database.Fsql.Select<ResourceGrant>().Where(a => a.ResourceId == 100).CountAsync());
    }

    [Fact]
    public async Task 授权保存过期版本应冲突()
    {
        await InsertDocumentAsync(110, ownerId: 1);
        var handler = new SaveDocumentGrantsCommandHandler(Repository(), AccessChecker(),
            Substitute.For<IResourceGrantService>(), _currentUser, new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ConcurrencyConflictException>(async () => await handler.Handle(
            new SaveDocumentGrantsCommand(110, new SaveResourceGrantsBo { Version = 99 }),
            CancellationToken.None));
        Assert.Equal(1, (await Repository().GetAsync(110))!.Version);
    }

    [Fact]
    public async Task 授权保存成功应递增文档版本并返回新版本()
    {
        await InsertDocumentAsync(111, ownerId: 1);
        var handler = new SaveDocumentGrantsCommandHandler(Repository(), AccessChecker(),
            Substitute.For<IResourceGrantService>(), _currentUser, new FixedTimeProvider(Now));

        var version = await handler.Handle(
            new SaveDocumentGrantsCommand(111, new SaveResourceGrantsBo { Version = 1 }), CancellationToken.None);

        Assert.Equal(2, version);
        Assert.Equal(2, (await Repository().GetAsync(111))!.Version);
    }

    [Fact]
    public async Task 分类引用统计应包含回收站文档()
    {
        await InsertDocumentAsync(112, ownerId: 1, deleted: true);
        var repository = new DocumentCategoryRepository(_database.Fsql);

        Assert.True(await repository.HasDocumentsAsync(1));
    }

    [Fact]
    public async Task 文档动作应按状态与授权掩码求值()
    {
        var draft = DocumentWithOss(113, 1113);
        draft.Status = DocumentStatuses.Draft;
        var archived = DocumentWithOss(114, 1114);
        archived.Status = DocumentStatuses.Archived;
        var published = DocumentWithOss(115, 1115);
        published.Status = DocumentStatuses.Published;
        var owner = AccessChecker();
        var actions = await owner.ResolveAllowedActionsAsync(User(1), [draft, archived, published]);

        var draftActions = actions[113];
        Assert.True(draftActions.View);
        Assert.True(draftActions.Edit);
        Assert.False(draftActions.Share);
        Assert.True(draftActions.Publish);
        Assert.False(draftActions.Archive);
        Assert.True(draftActions.Grant);

        Assert.False(actions[114].Edit);
        Assert.True(actions[114].Publish);
        Assert.True(actions[115].Archive);
        Assert.True(actions[115].Share);
    }

    [Fact]
    public async Task 归档应取消该文档全部有效分享()
    {
        await InsertDocumentAsync(116, ownerId: 1);
        await _database.Fsql.Update<Document>().Set(a => a.Status, DocumentStatuses.Published)
            .Where(a => a.Id == 116).ExecuteAffrowsAsync();
        var shares = new DocumentShareRepository(_database.Fsql);
        await _database.Fsql.Insert(new DocumentShare
        {
            Id = 901,
            DocumentId = 116,
            ShareCode = "abcdefghijklmnopqrstuv",
            ExpireTime = Now.AddDays(1),
            Version = 1,
            CreateTime = Now
        }).ExecuteAffrowsAsync();
        var handler = new ArchiveDocumentCommandHandler(Repository(), AccessChecker(), shares, _currentUser,
            new FixedTimeProvider(Now));

        await handler.Handle(new ArchiveDocumentCommand(116, 1), CancellationToken.None);

        var share = await shares.GetAsync(901);
        Assert.NotNull(share!.CancelledTime);
    }

    [Fact]
    public async Task 知识库仍引用文档时禁止彻底删除移除引用后可删除()
    {
        await InsertDocumentAsync(120, ownerId: 1, deleted: true);
        var references = Substitute.For<IDocumentKnowledgeReferenceReader>();
        references.HasReferenceAsync(120, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new PurgeDocumentsCommandHandler(Repository(), AccessChecker(), references,
            Substitute.For<IResourceGrantService>(), _currentUser);

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new PurgeDocumentsCommand(new DocumentBatchBo { Ids = [120] }), CancellationToken.None));
        Assert.Contains("知识库引用", error.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.DocumentKnowledgeReference, error.ErrorCode);
        Assert.NotNull(await Repository().GetAsync(120, true));

        references.HasReferenceAsync(120, Arg.Any<CancellationToken>()).Returns(false);
        var purged = await handler.Handle(new PurgeDocumentsCommand(new DocumentBatchBo { Ids = [120] }),
            CancellationToken.None);

        Assert.Equal(1, purged);
        Assert.Null(await Repository().GetAsync(120, true));
    }

    [Fact]
    public async Task 批量导入应按升序锁定文档并发布事件()
    {
        var first = DocumentWithOss(150, 1150);
        var second = DocumentWithOss(140, 1140);
        var repository = Substitute.For<IDocumentRepository>();
        repository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<long>() == 150 ? first : second);
        var knowledgeAuthorizer = Substitute.For<IDocumentKnowledgeImportAuthorizer>();
        var handler = new ImportDocumentsToKnowledgeCommandHandler(repository,
            Substitute.For<IDocumentAccessChecker>(), knowledgeAuthorizer, Reader([]), TextExtractor(), RagOptions(),
            _currentUser);

        var result = await handler.Handle(new ImportDocumentsToKnowledgeCommand(new DocumentBatchKnowledgeImportBo
        {
            DocumentIds = [150, 140, 150],
            KnowledgeIds = [7, 7]
        }), CancellationToken.None);

        Assert.Equal(new long[] { 140, 150 }, result.SubmittedDocumentIds);
        Assert.Empty(result.DuplicatedDocumentIds);
        // 升序加锁（140 先于 150），入参去重后每篇一次。
        var lockOrder = repository.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IDocumentRepository.GetForUpdateAsync))
            .Select(call => (long)call.GetArguments()[0]!)
            .ToArray();
        Assert.Equal(new long[] { 140, 150 }, lockOrder);
        await knowledgeAuthorizer.Received(1).EnsureCanImportAsync(
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 7 })),
            Arg.Any<CancellationToken>());
        Assert.All(new[] { first, second }, document => Assert.Contains(document.DomainEvents,
            item => item is DocumentImportToKnowledgeRequestedEvent requested
                && requested.KnowledgeIds.SequenceEqual(new long[] { 7 })));
    }

    [Fact]
    public async Task 目标知识库缺少导入权限时应拒绝且不发布事件()
    {
        var document = DocumentWithOss(150, 1150);
        var repository = Substitute.For<IDocumentRepository>();
        repository.GetForUpdateAsync(150, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(document);
        var knowledgeAuthorizer = Substitute.For<IDocumentKnowledgeImportAuthorizer>();
        knowledgeAuthorizer.EnsureCanImportAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotPermissionException("无权导入目标知识库")));
        var handler = new ImportDocumentsToKnowledgeCommandHandler(repository,
            Substitute.For<IDocumentAccessChecker>(), knowledgeAuthorizer, Reader([]), TextExtractor(), RagOptions(),
            _currentUser);

        await Assert.ThrowsAsync<NotPermissionException>(() => handler
            .Handle(new ImportDocumentsToKnowledgeCommand(new DocumentBatchKnowledgeImportBo
            {
                DocumentIds = [150],
                KnowledgeIds = [7]
            }), CancellationToken.None).AsTask());

        Assert.DoesNotContain(document.DomainEvents, item => item is DocumentImportToKnowledgeRequestedEvent);
        // 目标库校验先于行锁：被拒绝时不应无谓锁定文档。
        await repository.DidNotReceive().GetForUpdateAsync(Arg.Any<long>(), Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 某篇文档缺少编辑权限时应整单失败且不发布任何事件()
    {
        var editable = DocumentWithOss(150, 1150);
        var forbidden = DocumentWithOss(151, 1151);
        var repository = Substitute.For<IDocumentRepository>();
        repository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<long>() == 150 ? editable : forbidden);
        var accessChecker = Substitute.For<IDocumentAccessChecker>();
        accessChecker.CheckAsync(Arg.Any<LoginUser>(), 151, Arg.Any<string>(), Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotPermissionException("无权编辑该文档")));
        var handler = new ImportDocumentsToKnowledgeCommandHandler(repository, accessChecker,
            Substitute.For<IDocumentKnowledgeImportAuthorizer>(), Reader([]), TextExtractor(), RagOptions(),
            _currentUser);
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var behavior = new TransactionPipelineBehavior<ImportDocumentsToKnowledgeCommand,
            DocumentBatchKnowledgeImportVo>(unitOfWork);

        await Assert.ThrowsAsync<NotPermissionException>(async () => await behavior.Handle(
            new ImportDocumentsToKnowledgeCommand(new DocumentBatchKnowledgeImportBo
            {
                DocumentIds = [150, 151],
                KnowledgeIds = [7]
            }), (message, ct) => handler.Handle(message, ct), CancellationToken.None));

        // 异常发生在提交前：不提交即不入发件箱，前面已改写的聚合也不会被派发。
        await unitOfWork.DidNotReceive().CommitAsync(Arg.Any<CancellationToken>());
        Assert.DoesNotContain(forbidden.DomainEvents, item => item is DocumentImportToKnowledgeRequestedEvent);
    }

    [Fact]
    public async Task 已在全部目标库的文档应跳过且不加锁()
    {
        var repository = Substitute.For<IDocumentRepository>();
        var handler = new ImportDocumentsToKnowledgeCommandHandler(repository,
            Substitute.For<IDocumentAccessChecker>(), Substitute.For<IDocumentKnowledgeImportAuthorizer>(),
            Reader([new DocumentKnowledgeImportStatus(150, 7, "库", "Ready")]), TextExtractor(), RagOptions(),
            _currentUser);

        var result = await handler.Handle(new ImportDocumentsToKnowledgeCommand(new DocumentBatchKnowledgeImportBo
        {
            DocumentIds = [150],
            KnowledgeIds = [7]
        }), CancellationToken.None);

        Assert.Empty(result.SubmittedDocumentIds);
        Assert.Equal(new long[] { 150 }, result.DuplicatedDocumentIds);
        await repository.DidNotReceive().GetForUpdateAsync(Arg.Any<long>(), Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 多库部分已有应只对缺失库发布事件()
    {
        var document = DocumentWithOss(150, 1150);
        var repository = Substitute.For<IDocumentRepository>();
        repository.GetForUpdateAsync(150, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(document);
        var handler = new ImportDocumentsToKnowledgeCommandHandler(repository,
            Substitute.For<IDocumentAccessChecker>(), Substitute.For<IDocumentKnowledgeImportAuthorizer>(),
            Reader([new DocumentKnowledgeImportStatus(150, 7, "已导入的库", "Ready")]), TextExtractor(), RagOptions(),
            _currentUser);

        var result = await handler.Handle(new ImportDocumentsToKnowledgeCommand(new DocumentBatchKnowledgeImportBo
        {
            DocumentIds = [150],
            KnowledgeIds = [7, 8]
        }), CancellationToken.None);

        Assert.Equal(new long[] { 150 }, result.SubmittedDocumentIds);
        Assert.Empty(result.DuplicatedDocumentIds);
        Assert.Contains(document.DomainEvents,
            item => item is DocumentImportToKnowledgeRequestedEvent requested
                && requested.KnowledgeIds.SequenceEqual(new long[] { 8 }));
    }

    [Fact]
    public async Task 超过单次上限应拒绝且不调用任何依赖()
    {
        var repository = Substitute.For<IDocumentRepository>();
        var knowledgeAuthorizer = Substitute.For<IDocumentKnowledgeImportAuthorizer>();
        var handler = new ImportDocumentsToKnowledgeCommandHandler(repository,
            Substitute.For<IDocumentAccessChecker>(), knowledgeAuthorizer, Reader([]), TextExtractor(), RagOptions(),
            _currentUser);

        var error = await Assert.ThrowsAsync<ServiceException>(() => handler
            .Handle(new ImportDocumentsToKnowledgeCommand(new DocumentBatchKnowledgeImportBo
            {
                DocumentIds = Enumerable.Range(1, DocumentKnowledgeImportLimits.MaxDocuments + 1)
                    .Select(index => (long)index).ToArray(),
                KnowledgeIds = [7]
            }), CancellationToken.None).AsTask());

        Assert.Contains("单次最多导入", error.Message, StringComparison.Ordinal);
        await knowledgeAuthorizer.DidNotReceive().EnsureCanImportAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 空入参应拒绝()
    {
        var handler = new ImportDocumentsToKnowledgeCommandHandler(Substitute.For<IDocumentRepository>(),
            Substitute.For<IDocumentAccessChecker>(), Substitute.For<IDocumentKnowledgeImportAuthorizer>(),
            Reader([]), TextExtractor(), RagOptions(), _currentUser);

        await Assert.ThrowsAsync<ServiceException>(() => handler
            .Handle(new ImportDocumentsToKnowledgeCommand(new DocumentBatchKnowledgeImportBo
            {
                DocumentIds = [],
                KnowledgeIds = [7]
            }), CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task 导入音视频或不支持的格式应拒绝且不发布事件()
    {
        var audio = Document.Create("录音", "DOC_150", 1, 1150, ".mp4", "video/mp4", 10, 1, 5, Now);
        audio.Id = 150;
        var repository = Substitute.For<IDocumentRepository>();
        repository.GetForUpdateAsync(150, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(audio);
        var handler = new ImportDocumentsToKnowledgeCommandHandler(repository,
            Substitute.For<IDocumentAccessChecker>(), Substitute.For<IDocumentKnowledgeImportAuthorizer>(),
            Reader([]), TextExtractor(), RagOptions(), _currentUser);

        var error = await Assert.ThrowsAsync<ServiceException>(() => handler
            .Handle(new ImportDocumentsToKnowledgeCommand(new DocumentBatchKnowledgeImportBo
            {
                DocumentIds = [150],
                KnowledgeIds = [7]
            }), CancellationToken.None).AsTask());

        Assert.Contains(DocumentMediaFormats.RejectedMessage, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(audio.DomainEvents, item => item is DocumentImportToKnowledgeRequestedEvent);
    }

    [Fact]
    public void 批量导入校验器应限制文档数与目标库数()
    {
        var validator = new ImportDocumentsToKnowledgeCommandValidator();
        var tooManyDocuments = validator.Validate(new ImportDocumentsToKnowledgeCommand(
            new DocumentBatchKnowledgeImportBo
            {
                DocumentIds = Enumerable.Range(1, DocumentKnowledgeImportLimits.MaxDocuments + 1)
                    .Select(index => (long)index).ToArray(),
                KnowledgeIds = [7]
            }));
        var tooManyLibraries = validator.Validate(new ImportDocumentsToKnowledgeCommand(
            new DocumentBatchKnowledgeImportBo
            {
                DocumentIds = [1],
                KnowledgeIds = Enumerable.Range(1, DocumentKnowledgeImportLimits.MaxKnowledgeLibraries + 1)
                    .Select(index => (long)index).ToArray()
            }));
        var valid = validator.Validate(new ImportDocumentsToKnowledgeCommand(
            new DocumentBatchKnowledgeImportBo { DocumentIds = [1], KnowledgeIds = [7] }));

        Assert.False(tooManyDocuments.IsValid);
        Assert.False(tooManyLibraries.IsValid);
        Assert.True(valid.IsValid);
    }

    [Fact]
    public async Task 下载端口应同时校验功能码与资源位()
    {
        await InsertDocumentAsync(160, ownerId: 1);
        var reader = new DocumentDownloadAccessReader(_currentUser, AccessChecker());

        // 缺少 document:document:download 功能码：连本人文档也不放行（与文档中心下载端点同权）。
        Assert.Empty(await reader.GetDownloadableIdsAsync([160]));

        _currentUser.LoginUser!.MenuPermission.Add("document:document:download");
        Assert.Equal(new long[] { 160 }, await reader.GetDownloadableIdsAsync([160]));

        // 非所有者 + 草稿：无显式授权拒绝，授予 Download 位后放行。
        var other = User(2);
        other.MenuPermission.Add("document:document:download");
        _currentUser.LoginUser = other;
        Assert.Empty(await reader.GetDownloadableIdsAsync([160]));
        await InsertGrantAsync(700, 160, DocumentResourceAccess.DownloadBit, subjectId: 2);
        Assert.Equal(new long[] { 160 }, await reader.GetDownloadableIdsAsync([160]));
    }

    [Fact]
    public async Task 下载端口对超管放行但排除回收站与不存在文档()
    {
        await InsertDocumentAsync(161, ownerId: 2, deleted: true);
        _currentUser.LoginUser = User(SystemConstants.SuperAdminUserId);
        _currentUser.LoginUser.MenuPermission.Add(MudAdmin.SharedKernel.Security.PermissionConstants.AllPermission);
        var reader = new DocumentDownloadAccessReader(_currentUser, AccessChecker());

        Assert.Empty(await reader.GetDownloadableIdsAsync([161, 999]));
    }

    [Fact]
    public async Task 授予编辑授权的用户可以发布归档但不可分享()
    {
        await InsertDocumentAsync(140, ownerId: 2);
        await _database.Fsql.Insert(new ResourceGrant
        {
            Id = 900,
            ResourceType = DocumentResourceAccess.ResourceType,
            ResourceId = 140,
            SubjectType = ResourceGrantSubjects.User,
            SubjectId = 1,
            Actions = DocumentResourceAccess.EditBit,
            CreateTime = Now
        }).ExecuteAffrowsAsync();
        var checker = AccessChecker();

        await checker.CheckAsync(User(1), 140, DocumentActions.Publish);
        await checker.CheckAsync(User(1), 140, DocumentActions.Archive);
        await checker.CheckAsync(User(1), 140, DocumentActions.Edit);
        await Assert.ThrowsAsync<NotPermissionException>(async () =>
            await checker.CheckAsync(User(1), 140, DocumentActions.Share));
    }

    [Fact]
    public async Task 批量下载日志失败应释放当前及已打开文件流()
    {
        var repository = Substitute.For<IDocumentRepository>();
        repository.GetAsync(1, Arg.Any<CancellationToken>()).Returns(DocumentWithOss(1, 1));
        repository.GetAsync(2, Arg.Any<CancellationToken>()).Returns(DocumentWithOss(2, 2));
        var first = new MemoryStream("first"u8.ToArray());
        var second = new MemoryStream("second"u8.ToArray());
        var fileStore = Substitute.For<IDocumentFileStore>();
        fileStore.ReadAsync(1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<DocumentStoredFile?>(new DocumentStoredFile(
                1, "first.txt", "text/plain", 5, first)));
        fileStore.ReadAsync(2, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<DocumentStoredFile?>(new DocumentStoredFile(
                2, "second.txt", "text/plain", 6, second)));
        var logs = Substitute.For<IDocumentAccessLogRepository>();
        var calls = 0;
        logs.AddAsync(Arg.Any<DocumentAccessLog>(), Arg.Any<CancellationToken>()).Returns(call =>
            ++calls == 1 ? Task.CompletedTask : Task.FromException(new InvalidOperationException("log failed")));
        var handler = new ReadDocumentBatchCommandHandler(repository, Substitute.For<IDocumentAccessChecker>(),
            logs, fileStore, _currentUser, Options.Create(new DocumentLibraryOptions()), new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await handler.Handle(
            new ReadDocumentBatchCommand([1, 2]), CancellationToken.None));

        Assert.False(first.CanRead);
        Assert.False(second.CanRead);
    }

    [Fact]
    public async Task 普通预览不得读取回收站文档而回收站预览可读取()
    {
        var document = await InsertDocumentAsync(130, ownerId: 1, deleted: true);
        var fileStore = new FakeDocumentFileStore();
        var stored = await fileStore.WriteAsync("文档.txt", "text/plain", 5,
            new MemoryStream("hello"u8.ToArray()));
        await _database.Fsql.Update<Document>().DisableGlobalFilter().Set(a => a.OssId, stored.OssId)
            .Where(a => a.Id == document.Id).ExecuteAffrowsAsync();
        var logs = Substitute.For<IDocumentAccessLogRepository>();
        var handler = new ReadDocumentContentCommandHandler(Repository(), AccessChecker(), logs, fileStore,
            _currentUser, new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<NotPermissionException>(async () => await handler.Handle(
            new ReadDocumentContentCommand(130, false, null, null), CancellationToken.None));
        Assert.Equal(0, fileStore.ReadCalls);

        var result = await handler.Handle(new ReadDocumentContentCommand(130, false, null, null,
            IncludeDeleted: true), CancellationToken.None);

        Assert.NotNull(result);
        await using (result!.File.Content)
        {
            Assert.Equal("hello", await new StreamReader(result.File.Content!).ReadToEndAsync());
        }
        Assert.Equal(1, fileStore.ReadCalls);
        await logs.Received(1).AddAsync(Arg.Is<DocumentAccessLog>(log =>
            log.DocumentId == 130 && log.Action == "Preview"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 回收站列表应展示已删除文档且不包含正常文档()
    {
        await InsertDocumentAsync(160, ownerId: 1);
        await InsertDocumentAsync(161, ownerId: 1, deleted: true);
        var imports = Substitute.For<IDocumentKnowledgeImportReader>();
        imports.GetByDocumentIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DocumentKnowledgeImportStatus>>([]));
        var handler = new GetRecyclePageQueryHandler(_database.Fsql,
            new DocumentCategoryRepository(_database.Fsql), AccessChecker(), imports,
            _currentUser);

        var page = await handler.Handle(
            new GetRecyclePageQuery(new DocumentPageQuery { PageNum = 1, PageSize = 10 }), CancellationToken.None);

        var row = Assert.Single(page.Rows);
        Assert.Equal(161, row.Id);
        Assert.True(row.Deleted);
        Assert.Equal(Now.AddMinutes(-1), row.DeletedTime);
    }

    [Fact]
    public async Task 回收站列表应显示我删除但非我所有的文档()
    {
        // 当前用户 2，数据范围仅本人（Self）：看不到 owner=1 的普通文档；
        // 但 owner=1、由用户 2 删除的文档应因 DeletedBy 兜底并集而可见。
        _currentUser.LoginUser = new LoginUser
        {
            UserId = 2,
            DeptId = 5,
            Username = "user2",
            Nickname = "用户2",
            Roles = [new RoleDto(10, "用户", "user", "5", "0")]
        };
        await InsertDocumentWithDeleterAsync(180, ownerId: 1, deletedBy: 2);
        await InsertDocumentWithDeleterAsync(181, ownerId: 1, deletedBy: 1);
        var imports = Substitute.For<IDocumentKnowledgeImportReader>();
        imports.GetByDocumentIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DocumentKnowledgeImportStatus>>([]));
        var handler = new GetRecyclePageQueryHandler(_database.Fsql,
            new DocumentCategoryRepository(_database.Fsql), AccessChecker(), imports,
            _currentUser);

        var page = await handler.Handle(
            new GetRecyclePageQuery(new DocumentPageQuery { PageNum = 1, PageSize = 10 }), CancellationToken.None);

        var row = Assert.Single(page.Rows);
        Assert.Equal(180, row.Id);
        Assert.Equal(2, row.DeletedBy);
    }

    [Fact]
    public async Task 恢复回收站文档应重新变为可见()
    {
        await InsertDocumentAsync(170, ownerId: 1, deleted: true);
        var handler = new RestoreDocumentsCommandHandler(Repository(), AccessChecker(), _currentUser,
            new FixedTimeProvider(Now));

        Assert.Equal(1, await handler.Handle(new RestoreDocumentsCommand(new DocumentBatchBo { Ids = [170] }),
            CancellationToken.None));

        var document = await Repository().GetAsync(170);
        Assert.NotNull(document);
        Assert.Equal("0", document!.DelFlag);
        Assert.Null(document.DeletedTime);
    }

    [Fact]
    public void 回收站内容端点必须同时具备回收站与预览下载权限()
    {
        foreach (var (methodName, contentPermission) in new[]
                 {
                     ("RecyclePreview", "document:document:preview"),
                     ("RecycleDownload", "document:document:download")
                 })
        {
            var method = typeof(DocumentController).GetMethod(methodName)!;
            var permission = method.GetCustomAttribute<RequirePermissionAttribute>()!;
            Assert.Equal(new[] { "document:recycle:list", contentPermission }, permission.Permissions);
            Assert.Equal(PermissionMode.All, permission.Mode);
            Assert.NotNull(method.GetCustomAttribute<HttpGetAttribute>());
        }
    }

    [Fact]
    public async Task 分享管理列表只返回具备分享动作的文档分享()
    {
        // 用户 1 对 190 仅有 View 授权，对 191 有 Share 授权；两条分享都应存在，
        // 但分享管理列表只能返回具备文档级分享动作的那一条。
        await InsertPublishedDocumentAsync(190, ownerId: 2);
        await InsertPublishedDocumentAsync(191, ownerId: 2);
        await InsertGrantAsync(900, 190, DocumentResourceAccess.ViewBit);
        await InsertGrantAsync(901, 191, DocumentResourceAccess.ShareBit);
        await InsertShareAsync(910, 190, "sharecode-190-abcdef");
        await InsertShareAsync(911, 191, "sharecode-191-abcdef");

        var page = await SharePageHandler().Handle(new GetSharePageQuery(new DocumentSharePageQuery
        {
            PageNum = 1,
            PageSize = 10
        }), CancellationToken.None);

        var row = Assert.Single(page.Rows);
        Assert.Equal(191, row.DocumentId);
        Assert.Equal("sharecode-191-abcdef", row.ShareCode);
        Assert.DoesNotContain(page.Rows, a => a.ShareCode == "sharecode-190-abcdef");
    }

    [Fact]
    public async Task 超管可查看全部分享记录()
    {
        await InsertPublishedDocumentAsync(192, ownerId: 2);
        await InsertPublishedDocumentAsync(193, ownerId: 3);
        await InsertShareAsync(920, 192, "sharecode-192-abcdef");
        await InsertShareAsync(921, 193, "sharecode-193-abcdef");
        _currentUser.LoginUser = new LoginUser
        {
            UserId = SystemConstants.SuperAdminUserId,
            Username = "admin",
            Nickname = "超级管理员"
        };

        var page = await SharePageHandler().Handle(new GetSharePageQuery(new DocumentSharePageQuery
        {
            PageNum = 1,
            PageSize = 10
        }), CancellationToken.None);

        Assert.Equal(2, page.Total);
        Assert.Equal(new long[] { 192, 193 }, page.Rows.Select(a => a.DocumentId).OrderBy(a => a).ToArray());
    }

    [Fact]
    public async Task 无任何授权的用户查看分享管理返回空页()
    {
        await InsertPublishedDocumentAsync(194, ownerId: 2);
        await InsertShareAsync(930, 194, "sharecode-194-abcdef");

        var page = await SharePageHandler().Handle(new GetSharePageQuery(new DocumentSharePageQuery
        {
            PageNum = 1,
            PageSize = 10
        }), CancellationToken.None);

        Assert.Empty(page.Rows);
        Assert.Equal(0, page.Total);
    }

    private GetSharePageQueryHandler SharePageHandler() => new(
        _database.Fsql,
        new DocumentShareRepository(_database.Fsql),
        new DocumentCategoryRepository(_database.Fsql),
        AccessChecker(),
        _currentUser,
        new FixedTimeProvider(Now));

    private async Task InsertPublishedDocumentAsync(long id, long ownerId)
    {
        await InsertDocumentAsync(id, ownerId);
        await _database.Fsql.Update<Document>().Set(a => a.Status, DocumentStatuses.Published)
            .Where(a => a.Id == id).ExecuteAffrowsAsync();
    }

    private async Task InsertGrantAsync(long id, long documentId, long actions, long subjectId = 1)
    {
        await _database.Fsql.Insert(new ResourceGrant
        {
            Id = id,
            ResourceType = DocumentResourceAccess.ResourceType,
            ResourceId = documentId,
            SubjectType = ResourceGrantSubjects.User,
            SubjectId = subjectId,
            Actions = actions,
            CreateTime = Now
        }).ExecuteAffrowsAsync();
    }

    private async Task InsertShareAsync(long id, long documentId, string shareCode)
    {
        await _database.Fsql.Insert(new DocumentShare
        {
            Id = id,
            DocumentId = documentId,
            ShareCode = shareCode,
            ExpireTime = Now.AddDays(7),
            Version = 1,
            CreateTime = Now
        }).ExecuteAffrowsAsync();
    }

    private DocumentRepository Repository()
    {
        var transactionState = Substitute.For<ITransactionState>();
        transactionState.IsActive.Returns(true);
        return new(_database.Fsql, transactionState);
    }

    private DocumentAccessChecker AccessChecker()
    {
        var descriptor = DocumentResourceAccess.Descriptor;
        var catalog = Substitute.For<IResourceAccessCatalog>();
        catalog.GetDescriptor(descriptor.ResourceType).Returns(descriptor);
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetUserRoleIdsAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([]));
        directory.GetUserDeptIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<long?>(5));
        directory.GetDeptChainAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<long>>([5]));
        directory.GetEnabledDeptIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>([.. call.Arg<IReadOnlyCollection<long>>()]));
        var grants = new ResourceGrantService(_database.Fsql, catalog, directory, []);
        return new(_database.Fsql, _currentUser, Substitute.For<IDataScopeService>(), grants,
            new ResourceAccessContextFactory(_currentUser, directory));
    }

    private async Task<Document> InsertDocumentAsync(long id, long ownerId, bool deleted = false)
    {
        var document = Document.Create($"文档{id}", $"DOC_{id}", 1, id + 1000, ".txt", "text/plain", 10,
            ownerId, 5, Now);
        document.Id = id;
        if (deleted)
        {
            document.SoftDelete(ownerId, Now.AddMinutes(-1));
        }
        await _database.Fsql.Insert(document).ExecuteAffrowsAsync();
        return document;
    }

    private async Task<Document> InsertDocumentWithDeleterAsync(long id, long ownerId, long deletedBy)
    {
        var document = Document.Create($"文档{id}", $"DOC_{id}", 1, id + 1000, ".txt", "text/plain", 10,
            ownerId, 5, Now);
        document.Id = id;
        document.SoftDelete(deletedBy, Now.AddMinutes(-1));
        await _database.Fsql.Insert(document).ExecuteAffrowsAsync();
        return document;
    }

    private static Document DocumentWithOss(long id, long ossId)
    {
        var document = Document.Create($"文档{id}", $"DOC_{id}", 1, ossId, ".txt", "text/plain", 10, 1, 5, Now);
        document.Id = id;
        return document;
    }

    private static readonly string[] ImportableExtensions = [".txt", ".pdf", ".docx"];

    private static IDocumentTextExtractor TextExtractor()
    {
        var extractor = Substitute.For<IDocumentTextExtractor>();
        extractor.SupportedExtensions.Returns(ImportableExtensions);
        return extractor;
    }

    private static IOptions<AiRagOptions> RagOptions() => Options.Create(new AiRagOptions());

    private static IDocumentKnowledgeImportReader Reader(IReadOnlyList<DocumentKnowledgeImportStatus> rows)
    {
        var reader = Substitute.For<IDocumentKnowledgeImportReader>();
        reader.GetByDocumentIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(rows);
        return reader;
    }

    private static IBillCodeGenerator CodeGenerator()
    {
        var generator = Substitute.For<IBillCodeGenerator>();
        generator.NextAsync(Arg.Any<BillCodeRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => new BillCodeResult($"T{Guid.NewGuid():N}", "DOC", "2026", 1,
                DateTimeOffset.UtcNow));
        return generator;
    }

    private static DocumentCategory Category(long id) => new()
    {
        Id = id,
        ParentId = 0,
        Name = "默认分类",
        Code = "DEFAULT",
        Version = 1,
        CreateTime = Now
    };

    private static LoginUser User(long id) => new()
    {
        UserId = id,
        DeptId = 5,
        Username = $"user{id}",
        Nickname = $"用户{id}"
    };
}
