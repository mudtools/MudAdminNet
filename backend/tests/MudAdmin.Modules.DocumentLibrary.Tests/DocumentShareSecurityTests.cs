using System.Reflection;

using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Identity.Security;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Controllers;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.Modules.DocumentLibrary.ReadModels;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class DocumentShareSecurityTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);
    private readonly BcryptPasswordService _passwords = new();

    [Fact]
    public async Task 创建分享应仅持久化提取码哈希()
    {
        var shares = Substitute.For<IDocumentShareRepository>();
        DocumentShare? captured = null;
        shares.AddAsync(Arg.Any<DocumentShare>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            captured = call.Arg<DocumentShare>();
            captured.Id = 100;
            return Task.CompletedTask;
        });
        var documents = Substitute.For<IDocumentRepository>();
        documents.GetAsync(1, Arg.Any<CancellationToken>()).Returns(DocumentEntity());
        var access = Substitute.For<IDocumentAccessChecker>();
        var currentUser = new FakeCurrentUser { LoginUser = new LoginUser { UserId = 1, DeptId = 5 } };
        var handler = new CreateDocumentShareCommandHandler(shares, documents, access, _passwords, currentUser,
            Options.Create(new DocumentLibraryOptions { ShareDefaultExpireDays = 3 }), new FixedTimeProvider(Now));

        var result = await handler.Handle(new CreateDocumentShareCommand(new CreateDocumentShareBo
        {
            DocumentId = 1,
            Password = "extract-secret",
            MaxVisit = 10
        }), CancellationToken.None);

        Assert.Equal(captured!.Id, result.Id);
        Assert.Equal(captured.ShareCode, result.ShareCode);
        Assert.NotNull(captured.PasswordHash);
        Assert.NotEqual("extract-secret", captured.PasswordHash);
        Assert.DoesNotContain("extract-secret", captured.PasswordHash!, StringComparison.Ordinal);
        Assert.True(_passwords.Verify(captured.PasswordHash, "extract-secret"));
        Assert.False(_passwords.Verify(captured.PasswordHash, "wrong"));
        Assert.Equal(Now.AddDays(3), captured.ExpireTime);
        Assert.Matches("^[A-Za-z0-9_-]{22}$", captured.ShareCode);
    }

    [Fact]
    public async Task 未发布文档不得创建分享()
    {
        var shares = Substitute.For<IDocumentShareRepository>();
        var documents = Substitute.For<IDocumentRepository>();
        var draft = DocumentEntity();
        draft.Status = DocumentStatuses.Draft;
        documents.GetAsync(1, Arg.Any<CancellationToken>()).Returns(draft);
        var handler = new CreateDocumentShareCommandHandler(shares, documents,
            Substitute.For<IDocumentAccessChecker>(), _passwords,
            new FakeCurrentUser { LoginUser = new LoginUser { UserId = 1, DeptId = 5 } },
            Options.Create(new DocumentLibraryOptions()), new FixedTimeProvider(Now));

        var error = await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new CreateDocumentShareCommand(new CreateDocumentShareBo { DocumentId = 1 }), CancellationToken.None));

        Assert.Contains("已发布", error.Message, StringComparison.Ordinal);
        await shares.DidNotReceive().AddAsync(Arg.Any<DocumentShare>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong")]
    public async Task 匿名内容错误或缺失提取码不得读取文件计数或写日志(string? password)
    {
        var share = Share(1, _passwords.Hash("correct"), Now.AddHours(1), 10);
        var shares = Substitute.For<IDocumentShareRepository>();
        shares.GetByCodeAsync(share.ShareCode, Arg.Any<CancellationToken>()).Returns(share);
        var documents = Substitute.For<IDocumentRepository>();
        var logs = Substitute.For<IDocumentAccessLogRepository>();
        var files = new FakeDocumentFileStore();
        var handler = Handler(shares, documents, logs, files);

        var error = await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new ReadDocumentShareContentCommand(new DocumentShareContentBo
            {
                Code = share.ShareCode,
                Password = password
            }, "127.0.0.1", "agent"), CancellationToken.None));

        Assert.Contains("提取码", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, files.ReadCalls);
        await shares.DidNotReceive().TryIncrementVisitAsync(Arg.Any<long>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await logs.DidNotReceive().AddAsync(Arg.Any<DocumentAccessLog>(), Arg.Any<CancellationToken>());
        await documents.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("expired")]
    [InlineData("exhausted")]
    public async Task 匿名内容遇到取消过期耗尽应在读文件前拒绝(string state)
    {
        var share = Share(2, null, Now.AddHours(1), 1);
        if (state == "cancelled")
        {
            share.Cancel(1, Now.AddMinutes(-1));
        }
        else if (state == "expired")
        {
            share.ExpireTime = Now;
        }
        else
        {
            share.VisitCount = 1;
        }
        var shares = Substitute.For<IDocumentShareRepository>();
        shares.GetByCodeAsync(share.ShareCode, Arg.Any<CancellationToken>()).Returns(share);
        var documents = Substitute.For<IDocumentRepository>();
        var logs = Substitute.For<IDocumentAccessLogRepository>();
        var files = new FakeDocumentFileStore();
        var handler = Handler(shares, documents, logs, files);

        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new ReadDocumentShareContentCommand(new DocumentShareContentBo { Code = share.ShareCode },
                null, null), CancellationToken.None));

        Assert.Equal(0, files.ReadCalls);
        await shares.DidNotReceive().TryIncrementVisitAsync(Arg.Any<long>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await logs.DidNotReceive().AddAsync(Arg.Any<DocumentAccessLog>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 匿名内容成功应原子计数并记录无用户分享审计且不依赖数据权限()
    {
        var share = Share(3, null, Now.AddHours(1), null);
        var shares = Substitute.For<IDocumentShareRepository>();
        shares.GetByCodeAsync(share.ShareCode, Arg.Any<CancellationToken>()).Returns(share);
        shares.TryIncrementVisitAsync(share.Id, Now, Arg.Any<CancellationToken>()).Returns(true);
        var documents = Substitute.For<IDocumentRepository>();
        documents.GetAsync(1, Arg.Any<CancellationToken>()).Returns(DocumentEntity());
        var logs = Substitute.For<IDocumentAccessLogRepository>();
        var files = new FakeDocumentFileStore();
        await files.WriteAsync("文档.txt", "text/plain", 5, new MemoryStream("hello"u8.ToArray()));
        var handler = Handler(shares, documents, logs, files);

        var file = await handler.Handle(new ReadDocumentShareContentCommand(new DocumentShareContentBo
        {
            Code = share.ShareCode,
            Download = true
        }, "127.0.0.1", "agent"), CancellationToken.None);

        Assert.NotNull(file);
        await using (file!.Content)
        {
            Assert.Equal("hello", await new StreamReader(file.Content!).ReadToEndAsync());
        }
        await shares.Received(1).TryIncrementVisitAsync(share.Id, Now, Arg.Any<CancellationToken>());
        await logs.Received(1).AddAsync(Arg.Is<DocumentAccessLog>(log =>
            log.DocumentId == 1 && log.ShareId == share.Id && log.UserId == null &&
            log.Action == "ShareDownload" && log.Ip == "127.0.0.1"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 分享解析未知分享码应返回明确业务错误()
    {
        var shares = Substitute.For<IDocumentShareRepository>();
        shares.GetByCodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((DocumentShare?)null);
        var documents = Substitute.For<IDocumentRepository>();
        var handler = new ResolveShareQueryHandler(shares, documents, _passwords, new FixedTimeProvider(Now));

        var exception = await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new ResolveShareQuery(new ResolveDocumentShareBo { Code = "unknown-code" }),
            CancellationToken.None));

        Assert.Contains("分享不存在", exception.Message);
        await documents.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 分享解析错误提取码不得读取文档正确提取码只返回安全字段()
    {
        var share = Share(4, _passwords.Hash("correct"), Now.AddHours(1), null);
        var shares = Substitute.For<IDocumentShareRepository>();
        shares.GetByCodeAsync(share.ShareCode, Arg.Any<CancellationToken>()).Returns(share);
        var documents = Substitute.For<IDocumentRepository>();
        documents.GetAsync(1, Arg.Any<CancellationToken>()).Returns(DocumentEntity());
        var handler = new ResolveShareQueryHandler(shares, documents, _passwords, new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new ResolveShareQuery(new ResolveDocumentShareBo { Code = share.ShareCode, Password = "wrong" }),
            CancellationToken.None));
        await documents.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());

        var result = await handler.Handle(new ResolveShareQuery(new ResolveDocumentShareBo
        {
            Code = share.ShareCode,
            Password = "correct"
        }), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("文档.txt", result!.FileName);
        Assert.True(result.RequiresPassword);
        var propertyNames = typeof(DocumentShareResolveVo).GetProperties().Select(property => property.Name).ToArray();
        Assert.DoesNotContain("PasswordHash", propertyNames);
        Assert.DoesNotContain("OssId", propertyNames);
        Assert.DoesNotContain("Url", propertyNames);
    }

    [Fact]
    public async Task 分享解析未提交提取码时应只回传需要提取码信号且不泄露元数据()
    {
        var share = Share(5, _passwords.Hash("correct"), Now.AddHours(1), null);
        var shares = Substitute.For<IDocumentShareRepository>();
        shares.GetByCodeAsync(share.ShareCode, Arg.Any<CancellationToken>()).Returns(share);
        var documents = Substitute.For<IDocumentRepository>();
        documents.GetAsync(1, Arg.Any<CancellationToken>()).Returns(DocumentEntity());
        var handler = new ResolveShareQueryHandler(shares, documents, _passwords, new FixedTimeProvider(Now));

        var result = await handler.Handle(new ResolveShareQuery(new ResolveDocumentShareBo
        {
            Code = share.ShareCode
        }), CancellationToken.None);

        Assert.True(result.RequiresPassword);
        Assert.Equal(string.Empty, result.FileName);
        Assert.Equal(string.Empty, result.FileSuffix);
        Assert.Equal(0L, result.FileSize);
        await documents.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 匿名分享端点必须为POSTBody并按IP限流()
    {
        var controller = typeof(DocumentPublicShareController);
        Assert.NotNull(controller.GetCustomAttribute<AllowAnonymousAttribute>());
        foreach (var name in new[] { "Resolve", "Content" })
        {
            var method = controller.GetMethods()
                .Single(candidate => candidate.Name == name && candidate.DeclaringType == controller);
            Assert.NotNull(method.GetCustomAttribute<HttpPostAttribute>());
            var parameter = method.GetParameters()[0];
            Assert.NotNull(parameter.GetCustomAttribute<FromBodyAttribute>());
            var limit = method.GetCustomAttribute<RateLimitAttribute>()!;
            Assert.Equal(RateLimitPartition.Ip, limit.Partition);
            Assert.Equal(60, limit.Seconds);
            Assert.Equal(name == "Resolve" ? 30 : 60, limit.Count);
        }
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "文档.txt")]
    public async Task 匿名内容响应应禁止嗅探并正确区分预览与下载(bool download, string? downloadName)
    {
        var stream = new MemoryStream("hello"u8.ToArray());
        var mediator = Substitute.For<IMediator>();
        // CA2012：NSubstitute 以"记录调用"方式配置返回值，不消费返回的 ValueTask，属框架约定
#pragma warning disable CA2012
        mediator.Send(Arg.Any<ReadDocumentShareContentCommand>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<DocumentStoredFile?>(new DocumentStoredFile(
                1, "文档.txt", "text/plain", 5, stream)));
#pragma warning restore CA2012
        var httpContext = new DefaultHttpContext();
        var controller = new DocumentPublicShareController(mediator,
            new HttpContextAccessor { HttpContext = httpContext })
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var result = await controller.Content(new DocumentShareContentBo { Code = "code", Download = download },
            CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("text/plain", file.ContentType);
        Assert.Equal(downloadName ?? string.Empty, file.FileDownloadName);
        Assert.Equal("nosniff", httpContext.Response.Headers["X-Content-Type-Options"].ToString());
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task 分享续期应更新有效期并在重生成时替换分享码()
    {
        var share = Share(5, null, Now.AddDays(1), 3);
        var originalCode = share.ShareCode;
        var shares = Substitute.For<IDocumentShareRepository>();
        shares.GetAsync(5, Arg.Any<CancellationToken>()).Returns(share);
        shares.UpdateAsync(Arg.Any<DocumentShare>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var documents = Substitute.For<IDocumentRepository>();
        documents.GetAsync(1, Arg.Any<CancellationToken>()).Returns(DocumentEntity());
        var handler = new RenewDocumentShareCommandHandler(shares, documents,
            Substitute.For<IDocumentAccessChecker>(),
            new FakeCurrentUser { LoginUser = new LoginUser { UserId = 1, DeptId = 5 } },
            Options.Create(new DocumentLibraryOptions { ShareDefaultExpireDays = 3, ShareMaxExpireDays = 30 }),
            new FixedTimeProvider(Now));

        var result = await handler.Handle(new RenewDocumentShareCommand(5, new DocumentShareRenewBo
        {
            Version = 1,
            ExpireDays = 5,
            MaxVisit = 8,
            RegenerateCode = true
        }), CancellationToken.None);

        Assert.Equal(Now.AddDays(5), share.ExpireTime);
        Assert.Equal(8, share.MaxVisit);
        Assert.NotEqual(originalCode, result.ShareCode);
        Assert.Equal(share.ShareCode, result.ShareCode);
        await shares.Received(1).UpdateAsync(share, Now, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 已取消分享不得续期()
    {
        var share = Share(6, null, Now.AddDays(1), 3);
        share.Cancel(1, Now.AddMinutes(-1));
        var shares = Substitute.For<IDocumentShareRepository>();
        shares.GetAsync(6, Arg.Any<CancellationToken>()).Returns(share);
        var documents = Substitute.For<IDocumentRepository>();
        documents.GetAsync(1, Arg.Any<CancellationToken>()).Returns(DocumentEntity());
        var handler = new RenewDocumentShareCommandHandler(shares, documents,
            Substitute.For<IDocumentAccessChecker>(),
            new FakeCurrentUser { LoginUser = new LoginUser { UserId = 1, DeptId = 5 } },
            Options.Create(new DocumentLibraryOptions { ShareDefaultExpireDays = 3, ShareMaxExpireDays = 30 }),
            new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new RenewDocumentShareCommand(6,
                new DocumentShareRenewBo { Version = 1, ExpireDays = 2 }), CancellationToken.None));
    }

    private ReadDocumentShareContentCommandHandler Handler(IDocumentShareRepository shares,
        IDocumentRepository documents, IDocumentAccessLogRepository logs, FakeDocumentFileStore files)
        => new(shares, documents, logs, files, _passwords, new FixedTimeProvider(Now));

    private static DocumentShare Share(long id, string? passwordHash, DateTime expireTime, long? maxVisit)
    {
        var share = DocumentShare.Create(1, passwordHash, expireTime, maxVisit, Now.AddMinutes(-1));
        share.Id = id;
        return share;
    }

    private static Document DocumentEntity()
    {
        var document = Document.Create("文档.txt", "DOC_1", 1, 1, ".txt", "text/plain", 5, 1, 5, Now);
        document.Id = 1;
        document.Publish();
        return document;
    }
}
