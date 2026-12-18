using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.Platform;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.SystemManagement.Storage;

/// <summary>上传/删除用例测试（key 生成、服务商落库、存储清理）。</summary>
public class SysOssCommandHandlerTests
{
    private static (UploadSysOssStreamCommandHandler Handler, ISysOssRepository Repository,
        LocalOssStorageProvider Provider, string Root) Build(long maxFileSize = 20 * 1024 * 1024)
    {
        var root = Path.Combine(Path.GetTempPath(), "mudadmin-oss-cmd-" + Guid.NewGuid().ToString("N"));
        var provider = new LocalOssStorageProvider(Options.Create(new OssOptions
        {
            RootPath = root,
            PublicBase = "/upload"
        }), NullLogger<LocalOssStorageProvider>.Instance);

        var repository = Substitute.For<ISysOssRepository>();
        repository.AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<SysOss>().OssId = 1001;
                return Task.CompletedTask;
            });

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(7L);

        var resolver = Substitute.For<IOssProviderResolver>();
        resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);

        return (new UploadSysOssStreamCommandHandler(resolver, repository, currentUser,
            Options.Create(new OssOptions { MaxFileSize = maxFileSize }), TimeProvider.System), repository, provider, root);
    }

    [Fact]
    public async Task 上传应按日期生成key并落库()
    {
        var (handler, repository, provider, root) = Build();
        try
        {
            using var body = new MemoryStream(Encoding.UTF8.GetBytes("abc"));
            var result = await handler.Handle(
                new UploadSysOssStreamCommand("报告.txt", "text/plain", body.Length, body),
                CancellationToken.None);

            Assert.Equal("报告.txt", result.FileName);
            Assert.Equal("1001", result.OssId);
            Assert.StartsWith("/upload/", result.Url);
            Assert.EndsWith(".txt", result.Url);

            var entity = (SysOss)repository.ReceivedCalls()
                .Single(c => c.GetMethodInfo().Name == nameof(ISysOssRepository.AddAsync))
                .GetArguments()[0]!;
            Assert.Equal("local", entity.Service);
            Assert.Equal(7L, entity.CreateBy);
            Assert.Matches(@"^\d{4}/\d{2}/\d{2}/[0-9a-f]{32}\.txt$", entity.FileName);
            Assert.True(await provider.ExistsAsync(entity.FileName));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task 上传空内容应报错()
    {
        var (handler, _, _, _) = Build();

        using var body = new MemoryStream([]);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UploadSysOssStreamCommand("a.txt", "text/plain", 0, body),
                CancellationToken.None));
        Assert.Equal("上传文件不能为空", ex.Message);
    }

    /// <summary>上传上限（Oss:MaxFileSize）在唯一收口点校验：超限给中文业务错误，不写存储、不落库</summary>
    [Fact]
    public async Task 超过上限的上传应返回业务错误且不落库()
    {
        var (handler, repository, provider, root) = Build(maxFileSize: 4);
        try
        {
            using var body = new MemoryStream(Encoding.UTF8.GetBytes("12345"));
            var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
                await handler.Handle(
                    new UploadSysOssStreamCommand("big.txt", "text/plain", body.Length, body),
                    CancellationToken.None));

            Assert.Contains("超过上限", ex.Message);
            Assert.Contains("MB", ex.Message);
            await repository.DidNotReceive().AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>());
            // 存储目录可能尚未创建（未发生写入），存在时也必须为空
            Assert.False(Directory.Exists(root) && Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Any());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>流式路径（docs/需求说明-01-系统基础设施.md）：请求流直通存储，不整体缓冲、不关闭调用方流</summary>
    [Fact]
    public async Task 流式上传应落库且不关闭调用方流()
    {
        var (_, repository, provider, root) = Build();
        try
        {
            var resolver = Substitute.For<IOssProviderResolver>();
            resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);
            var currentUser = Substitute.For<ICurrentUser>();
            currentUser.UserId.Returns(7L);
            var handler = new UploadSysOssStreamCommandHandler(resolver, repository, currentUser,
                Options.Create(new OssOptions()), TimeProvider.System);

            using var stream = new MemoryStream(Encoding.UTF8.GetBytes("stream-body"));
            var result = await handler.Handle(
                new UploadSysOssStreamCommand("流式.txt", "text/plain", stream.Length, stream), CancellationToken.None);

            Assert.Equal("流式.txt", result.FileName);
            Assert.True(stream.CanRead, "Handler 不应释放调用方持有的请求流");
            Assert.True(await provider.ExistsAsync(
                ((SysOss)repository.ReceivedCalls()
                    .Single(c => c.GetMethodInfo().Name == nameof(ISysOssRepository.AddAsync))
                    .GetArguments()[0]!).FileName));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    // 预签名（源 OssClient.getPrivateUrl）

    [Fact]
    public async Task 预签名应按记录服务商生成地址()
    {
        var provider = Substitute.For<IOssStorageProvider>();
        provider.GetPresignedUrlAsync("k/a.txt", Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns("https://signed.example/a.txt");
        var resolver = Substitute.For<IOssProviderResolver>();
        resolver.ResolveAsync("minio", Arg.Any<CancellationToken>()).Returns(provider);
        var repository = Substitute.For<ISysOssRepository>();
        repository.GetAsync(9, Arg.Any<CancellationToken>())
            .Returns(new SysOss { OssId = 9, FileName = "k/a.txt", Service = "minio" });

        var handler = new GetSysOssPresignedUrlQueryHandler(resolver, repository);
        var url = await handler.Handle(new GetSysOssPresignedUrlQuery(9, 60), CancellationToken.None);

        Assert.Equal("https://signed.example/a.txt", url);
        await provider.Received(1).GetPresignedUrlAsync("k/a.txt", TimeSpan.FromSeconds(60),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 预签名过期时间应限幅()
    {
        var provider = Substitute.For<IOssStorageProvider>();
        var resolver = Substitute.For<IOssProviderResolver>();
        resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);
        var repository = Substitute.For<ISysOssRepository>();
        repository.GetAsync(9, Arg.Any<CancellationToken>())
            .Returns(new SysOss { OssId = 9, FileName = "k/a.txt", Service = "local" });

        var handler = new GetSysOssPresignedUrlQueryHandler(resolver, repository);
        await handler.Handle(new GetSysOssPresignedUrlQuery(9, int.MaxValue), CancellationToken.None);

        // 上限 7 天
        await provider.Received(1).GetPresignedUrlAsync("k/a.txt", TimeSpan.FromSeconds(7 * 24 * 3600),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 预签名文件不存在应报错()
    {
        var resolver = Substitute.For<IOssProviderResolver>();
        var repository = Substitute.For<ISysOssRepository>();
        repository.GetAsync(1, Arg.Any<CancellationToken>()).Returns((SysOss?)null);

        var handler = new GetSysOssPresignedUrlQueryHandler(resolver, repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetSysOssPresignedUrlQuery(1, 60), CancellationToken.None));
        Assert.Contains("文件不存在", ex.Message);
    }

    [Fact]
    public async Task 删除应先清理存储再删记录()
    {
        var root = Path.Combine(Path.GetTempPath(), "mudadmin-oss-del-" + Guid.NewGuid().ToString("N"));
        try
        {
            var provider = new LocalOssStorageProvider(Options.Create(new OssOptions { RootPath = root }),
    NullLogger<LocalOssStorageProvider>.Instance);
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("x")))
            {
                await provider.PutAsync(stream, "k/file.txt", "text/plain");
            }

            var repository = Substitute.For<ISysOssRepository>();
            repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
                .Returns([new SysOss { OssId = 5, FileName = "k/file.txt", OriginalName = "file.txt" }]);

            var resolver = Substitute.For<IOssProviderResolver>();
            resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);

            var handler = new DeleteSysOssCommandHandler(resolver, repository,
                Substitute.For<ITranslationCacheInvalidator>());
            await handler.Handle(new DeleteSysOssCommand([5]), CancellationToken.None);

            Assert.False(await provider.ExistsAsync("k/file.txt"));
            await repository.Received(1).DeleteAsync(
                Arg.Is<IReadOnlyCollection<long>>(ids => ids.Contains(5L)), Arg.Any<CancellationToken>());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
