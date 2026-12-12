using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

namespace MudAdmin.UnitTests;

/// <summary>本地对象存储测试（上传/读取/存在性/删除/URL 与路径穿越防护）。</summary>
public sealed class LocalOssStorageProviderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mudadmin-oss-" + Guid.NewGuid().ToString("N"));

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

    [Fact]
    public async Task 预签名地址在本地存储应退化为直链()
    {
        var provider = Provider();
        var url = await provider.GetPresignedUrlAsync("2026/11/19/b.txt", TimeSpan.FromMinutes(5));
        Assert.Equal("/upload/2026/11/19/b.txt", url);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}

/// <summary>Oss:RootPath 解析：相对路径按宿主内容根解析并绝对化归一化，消除对进程工作目录的依赖。</summary>
public sealed class OssOptionsResolutionTests
{
    [Fact]
    public void 相对根路径应按宿主内容根解析为绝对路径()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), "mudadmin-content-" + Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Oss:RootPath"] = "../MudAdmin.Api/upload"
            })
            .Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(contentRoot);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(environment);
        services.AddMudAdminPlatform(configuration);
        // OssOptions / IOssProviderResolver 由 Platform.Storage 装配（已从 AddMudAdminPlatform 迁出）
        services.AddMudAdminStorage(configuration);
        using var provider = services.BuildServiceProvider();

        var rootPath = provider.GetRequiredService<IOptions<OssOptions>>().Value.RootPath;

        Assert.Equal(Path.GetFullPath(Path.Combine(contentRoot, "../MudAdmin.Api/upload")), rootPath);
        Assert.True(Path.IsPathRooted(rootPath));
    }
}

/// <summary>OSS 配置用例测试（默认唯一性、key 唯一、领域默认值）。</summary>
public class SysOssConfigCommandHandlerTests
{
    [Fact]
    public void 新增配置应填充默认值()
    {
        var config = SysOssConfig.Create("minio", "ak", "sk", "mudadmin", null, null, "127.0.0.1:9000", null, null,
            null, null, null, null);

        Assert.Equal(string.Empty, config.Prefix);
        Assert.Equal(string.Empty, config.Domain);
        Assert.Equal(SystemConstants.No, config.Status);
        Assert.Equal(SystemConstants.No, config.IsHttps);
        Assert.False(config.IsDefault);
    }

    [Fact]
    public async Task 切换默认配置应先把全部置非默认()
    {
        var config = SysOssConfig.Create("minio", "ak", "sk", "mudadmin", null, null, "127.0.0.1:9000",
            SystemConstants.Yes, null, SystemConstants.No, null, null, null);
        config.OssConfigId = 3;

        var repository = Substitute.For<ISysOssConfigRepository>();
        repository.GetAsync(3L, Arg.Any<CancellationToken>()).Returns(config);
        repository.UpdateAsync(config, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new ChangeSysOssConfigStatusCommandHandler(repository);
        await handler.Handle(new ChangeSysOssConfigStatusCommand(new SysOssConfigBo { OssConfigId = 3 }),
            CancellationToken.None);

        await repository.Received(1).SetAllStatusAsync(SystemConstants.No, Arg.Any<CancellationToken>());
        Assert.True(config.IsDefault);
    }

    [Fact]
    public async Task 新增重复配置key应报错()
    {
        var repository = Substitute.For<ISysOssConfigRepository>();
        repository.ExistsByKeyAsync("minio", null, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new AddSysOssConfigCommandHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysOssConfigCommand(new SysOssConfigBo
            {
                ConfigKey = "minio",
                BucketName = "mudadmin"
            }), CancellationToken.None));

        Assert.Contains("配置key已存在", ex.Message);
    }
}

/// <summary>上传/删除用例测试（key 生成、服务商落库、存储清理）。</summary>
public class SysOssCommandHandlerTests
{
    private static (UploadSysOssCommandHandler Handler, ISysOssRepository Repository,
        LocalOssStorageProvider Provider, string Root) Build(long maxFileSize = 20 * 1024 * 1024)
    {
        var root = Path.Combine(Path.GetTempPath(), "mudadmin-oss-cmd-" + Guid.NewGuid().ToString("N"));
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

        var resolver = Substitute.For<IOssProviderResolver>();
        resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);

        return (new UploadSysOssCommandHandler(resolver, repository, currentUser,
            Options.Create(new OssOptions { MaxFileSize = maxFileSize }), TimeProvider.System), repository, provider, root);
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

    /// <summary>上传上限（Oss:MaxFileSize）在唯一收口点校验：超限给中文业务错误，不写存储、不落库</summary>
    [Fact]
    public async Task 超过上限的上传应返回业务错误且不落库()
    {
        var (handler, repository, provider, root) = Build(maxFileSize: 4);
        try
        {
            var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
                await handler.Handle(
                    new UploadSysOssCommand("big.txt", "text/plain", Encoding.UTF8.GetBytes("12345")),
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

    // —— 预签名（源 OssClient.getPrivateUrl） ——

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
            var provider = new LocalOssStorageProvider(Options.Create(new OssOptions { RootPath = root }));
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
