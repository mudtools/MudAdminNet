using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;


namespace MudAdmin.Modules.AiKnowledge.Tests.AccessControl;

/// <summary>
/// 停用知识库不得接收新增内容（导入 + 上传）：
/// 索引器会跳过停用库，收下只会留下永不处理的 Pending 行并挤占索引批次。
/// </summary>
public sealed class AiKnowledgeDocumentGuardTests
{
    private const long KnowledgeId = 700;

    [Fact]
    public async Task 导入到停用知识库应拒绝且文案含库名()
    {
        var store = StoreReturning(Knowledge("停用的库", AiKnowledgeStatus.Disabled));
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        var authorizer = new AiKnowledgeDocumentImportAuthorizer(guard, store);

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            authorizer.EnsureCanImportAsync([KnowledgeId]));

        Assert.Contains("停用的库", error.Message, StringComparison.Ordinal);
        Assert.Contains("已停用", error.Message, StringComparison.Ordinal);
        // 启停是更强的拒绝条件：命中后不再走权限校验（避免把"已停用"报成"无权限"）。
        await guard.DidNotReceive().EnsureAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 不可见知识库导入应返回不存在或无权且不泄露库名()
    {
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns((AiKnowledgeBase?)null);
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        var authorizer = new AiKnowledgeDocumentImportAuthorizer(guard, store);

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            authorizer.EnsureCanImportAsync([KnowledgeId]));

        Assert.Contains("不存在或无权访问", error.Message, StringComparison.Ordinal);
        await guard.DidNotReceive().EnsureAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 启用知识库导入应校验编辑权()
    {
        var store = StoreReturning(Knowledge("启用的库", AiKnowledgeStatus.Enabled));
        var guard = Substitute.For<IAiKnowledgeAccessGuard>();
        var authorizer = new AiKnowledgeDocumentImportAuthorizer(guard, store);

        await authorizer.EnsureCanImportAsync([KnowledgeId, KnowledgeId]);

        // 入参去重后只校验一次。
        await guard.Received(1).EnsureAsync(KnowledgeId, AiKnowledgeResourceAccess.EditBit,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 上传到停用知识库应拒绝且不写文件不建行()
    {
        var store = StoreReturning(Knowledge("停用的库", AiKnowledgeStatus.Disabled));
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        var fileWriter = Substitute.For<IKnowledgeFileWriter>();
        var handler = UploadHandler(store, documentStore, fileWriter);

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new UploadAiKnowledgeDocumentCommand(KnowledgeId, "测试.txt", "text/plain", 10,
                new MemoryStream("内容"u8.ToArray())), CancellationToken.None).AsTask());

        Assert.Contains("已停用", error.Message, StringComparison.Ordinal);
        await fileWriter.DidNotReceive().WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(),
            Arg.Any<Stream>(), ct: Arg.Any<CancellationToken>());
        await documentStore.DidNotReceive().AddDocumentAsync(Arg.Any<AiKnowledgeDocument>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 上传到启用知识库应写入并建行()
    {
        var store = StoreReturning(Knowledge("启用的库", AiKnowledgeStatus.Enabled));
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        var fileWriter = Substitute.For<IKnowledgeFileWriter>();
        fileWriter.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
              ct: Arg.Any<CancellationToken>())
            .Returns(new AiStoredFileRef(880, "测试.txt", "text/plain", 10));
        var handler = UploadHandler(store, documentStore, fileWriter);

        var vo = await handler.Handle(new UploadAiKnowledgeDocumentCommand(KnowledgeId, "测试.txt", "text/plain",
            10, new MemoryStream("内容"u8.ToArray())), CancellationToken.None);

        Assert.Equal(KnowledgeId, vo.KnowledgeId);
        Assert.Null(vo.SourceDocumentId);
        await documentStore.Received(1).AddDocumentAsync(Arg.Any<AiKnowledgeDocument>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(".doc", ".docx")]
    [InlineData(".xls", ".xlsx")]
    [InlineData(".ppt", ".pptx")]
    public async Task 上传旧版Office格式应前置拒绝且不落文件(string extension, string target)
    {
        var store = StoreReturning(Knowledge("启用的库", AiKnowledgeStatus.Enabled));
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        var fileWriter = Substitute.For<IKnowledgeFileWriter>();
        var handler = UploadHandler(store, documentStore, fileWriter);

        var error = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new UploadAiKnowledgeDocumentCommand(KnowledgeId, $"旧档{extension}",
                "application/octet-stream", 10, new MemoryStream("内容"u8.ToArray())), CancellationToken.None)
                .AsTask());

        Assert.Contains(extension, error.Message, StringComparison.Ordinal);
        Assert.Contains(target, error.Message, StringComparison.Ordinal);
        await fileWriter.DidNotReceive().WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(),
            Arg.Any<Stream>(), ct: Arg.Any<CancellationToken>());
        await documentStore.DidNotReceive().AddDocumentAsync(Arg.Any<AiKnowledgeDocument>(),
            Arg.Any<CancellationToken>());
    }

    private static UploadAiKnowledgeDocumentCommandHandler UploadHandler(IAiKnowledgeStore store,
        IAiKnowledgeDocumentStore documentStore, IKnowledgeFileWriter fileWriter)
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var extractor = Substitute.For<IDocumentTextExtractor>();
        extractor.SupportedExtensions.Returns([".txt"]);
        return new UploadAiKnowledgeDocumentCommandHandler(store, documentStore, fileWriter,
            Substitute.For<IKnowledgeFileStore>(), Substitute.For<IAiKnowledgeAccessGuard>(), currentUser, extractor,
            CodeGenerator(),
            Substitute.For<Microsoft.Extensions.Logging.ILogger<UploadAiKnowledgeDocumentCommandHandler>>(),
            Options.Create(new AiRagOptions()));
    }

    private static IBillCodeGenerator CodeGenerator()
    {
        var generator = Substitute.For<IBillCodeGenerator>();
        generator.NextAsync(Arg.Any<BillCodeRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => new BillCodeResult($"T{Guid.NewGuid():N}", "KBDOC", "2026", 1,
                DateTimeOffset.UtcNow));
        return generator;
    }

    private static IAiKnowledgeStore StoreReturning(AiKnowledgeBase knowledge)
    {
        var store = Substitute.For<IAiKnowledgeStore>();
        store.GetAsync(KnowledgeId, Arg.Any<CancellationToken>()).Returns(knowledge);
        return store;
    }

    [Fact]
    public async Task 上传落库失败应补偿删除已写OSS并重抛()
    {
        var store = StoreReturning(Knowledge("启用的库", AiKnowledgeStatus.Enabled));
        var documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
        documentStore.AddDocumentAsync(Arg.Any<AiKnowledgeDocument>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ServiceException("落库失败")));
        var fileWriter = Substitute.For<IKnowledgeFileWriter>();
        fileWriter.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
               ct: Arg.Any<CancellationToken>())
            .Returns(new AiStoredFileRef(880, "测试.txt", "text/plain", 10));
        var fileStore = Substitute.For<IKnowledgeFileStore>();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var extractor = Substitute.For<IDocumentTextExtractor>();
        extractor.SupportedExtensions.Returns([".txt"]);
        var handler = new UploadAiKnowledgeDocumentCommandHandler(store, documentStore, fileWriter, fileStore,
            Substitute.For<IAiKnowledgeAccessGuard>(), currentUser, extractor,
            CodeGenerator(),
            Substitute.For<Microsoft.Extensions.Logging.ILogger<UploadAiKnowledgeDocumentCommandHandler>>(),
            Options.Create(new AiRagOptions()));

        await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new UploadAiKnowledgeDocumentCommand(KnowledgeId, "测试.txt", "text/plain", 10,
                new MemoryStream("内容"u8.ToArray())), CancellationToken.None).AsTask());

        // 落库失败后必须补偿删除已写 OSS（修复）。
        await fileStore.Received(1).DeleteAsync(880, Arg.Any<CancellationToken>());
    }

    private static AiKnowledgeBase Knowledge(string name, string status)
    {
        var knowledge = AiKnowledgeBase.Create(name, null, "embedding", 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        knowledge.Status = status;
        return knowledge;
    }
}
