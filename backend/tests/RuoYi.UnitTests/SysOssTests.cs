using System.Text;
using Microsoft.Extensions.Options;
using NSubstitute;
using RuoYi.Api.Contracts.Context;
using RuoYi.Application.System;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Storage;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.UnitTests;

/// <summary>本地对象存储测试（上传/读取/存在性/删除/URL 与路径穿越防护）。</summary>
public sealed class LocalOssStorageProviderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ruoyi-oss-" + Guid.NewGuid().ToString("N"));

    private LocalOssStorageProvider Provider()
        => new(Options.Create(new OssOptions { RootPath = _root, PublicBase = "/upload" }));

    [Fact]
    public async Task 上传后应可读取存在并删除()
    {
        var provider = Provider();
        var payload = Encoding.UTF8.GetBytes("hello oss");

        using var stream = new MemoryStream(payload);
        var result = await provider.PutAsync(stream, "2026/11/17/a.txt", "text/plain");

        Assert.Equal("2026/11/17/a.txt", result.Key);
        Assert.Equal(payload.Length, result.Size);
        Assert.Equal("/upload/2026/11/17/a.txt", result.Url);
        Assert.True(await provider.ExistsAsync("2026/11/17/a.txt"));

        var read = await provider.GetAsync("2026/11/17/a.txt");
        Assert.Equal(payload, read.Content);

        await provider.DeleteAsync("2026/11/17/a.txt");
        Assert.False(await provider.ExistsAsync("2026/11/17/a.txt"));
        Assert.Null((await provider.GetAsync("2026/11/17/a.txt")).Content);
    }

    [Fact]
    public async Task 非法键应拒绝路径穿越()
    {
        var provider = Provider();
        using var stream = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await provider.PutAsync(stream, "../escape.txt", "text/plain"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}

/// <summary>上传/删除用例测试（key 生成、服务商落库、存储清理）。</summary>
public class SysOssCommandHandlerTests
{
    private static (UploadSysOssCommandHandler Handler, ISysOssRepository Repository,
        LocalOssStorageProvider Provider, string Root) Build()
    {
        var root = Path.Combine(Path.GetTempPath(), "ruoyi-oss-cmd-" + Guid.NewGuid().ToString("N"));
        var provider = new LocalOssStorageProvider(Options.Create(new OssOptions
        {
            RootPath = root,
            PublicBase = "/upload"
        }));

        var repository = Substitute.For<ISysOssRepository>();
        repository.AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<SysOss>().OssId = 1001;
                return Task.CompletedTask;
            });

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(7L);

        return (new UploadSysOssCommandHandler(provider, repository, currentUser), repository, provider, root);
    }

    [Fact]
    public async Task 上传应按日期生成key并落库()
    {
        var (handler, repository, provider, root) = Build();
        try
        {
            var result = await handler.Handle(
                new UploadSysOssCommand("报告.txt", "text/plain", Encoding.UTF8.GetBytes("abc")),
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

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UploadSysOssCommand("a.txt", "text/plain", []), CancellationToken.None));
        Assert.Equal("上传文件不能为空", ex.Message);
    }

    [Fact]
    public async Task 删除应先清理存储再删记录()
    {
        var root = Path.Combine(Path.GetTempPath(), "ruoyi-oss-del-" + Guid.NewGuid().ToString("N"));
        try
        {
            var provider = new LocalOssStorageProvider(Options.Create(new OssOptions { RootPath = root }));
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("x")))
            {
                await provider.PutAsync(stream, "k/file.txt", "text/plain");
            }

            var repository = Substitute.For<ISysOssRepository>();
            repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
                .Returns([new SysOss { OssId = 5, FileName = "k/file.txt", OriginalName = "file.txt" }]);

            var handler = new DeleteSysOssCommandHandler(provider, repository);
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
