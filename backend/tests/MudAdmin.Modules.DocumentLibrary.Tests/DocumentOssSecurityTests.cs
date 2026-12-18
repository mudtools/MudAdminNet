using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class DocumentOssSecurityTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);
    private readonly DocumentTestDatabase _database = new();
    private readonly IOssProviderResolver _resolver = Substitute.For<IOssProviderResolver>();
    private readonly ISysOssRepository _repository = Substitute.For<ISysOssRepository>();
    private readonly ITranslationCacheInvalidator _translation = Substitute.For<ITranslationCacheInvalidator>();
    private readonly FakeCurrentUser _currentUser = new()
    {
        LoginUser = new LoginUser { UserId = 1, DeptId = 5 }
    };

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task 文档上传必须使用专用私有配置并写入私有前缀()
    {
        var provider = Provider();
        _resolver.ResolvePrivateAsync("docs-private", Arg.Any<CancellationToken>()).Returns(provider);
        provider.PutAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(new OssPutResult(call.ArgAt<string>(1), "https://cdn/file", 5)));
        _repository.AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<SysOss>().OssId = 42;
            return Task.CompletedTask;
        });
        var store = Store();
        using var content = new MemoryStream("hello"u8.ToArray());

        var file = await store.WriteAsync("合同.txt", "text/plain", 5, content);

        Assert.Equal(42, file.OssId);
        await _resolver.Received(1).ResolvePrivateAsync("docs-private", Arg.Any<CancellationToken>());
        await _resolver.DidNotReceive().ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await provider.Received(1).PutAsync(Arg.Any<Stream>(),
            Arg.Is<string>(key => key.StartsWith(DocumentFileStore.PrivateObjectPrefix, StringComparison.Ordinal)),
            "text/plain", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档元数据落库失败应删除已写入的私有对象()
    {
        var provider = Provider();
        _resolver.ResolvePrivateAsync("docs-private", Arg.Any<CancellationToken>()).Returns(provider);
        provider.PutAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(new OssPutResult(call.ArgAt<string>(1), "url", 5)));
        _repository.AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("metadata failed")));
        var store = Store();
        using var content = new MemoryStream("hello"u8.ToArray());

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await store.WriteAsync("合同.txt", "text/plain", 5, content));

        await provider.Received(1).DeleteAsync(
            Arg.Is<string>(key => key.StartsWith(DocumentFileStore.PrivateObjectPrefix, StringComparison.Ordinal)),
            CancellationToken.None);
    }

    [Fact]
    public async Task 文档端口读取或删除非私有文档对象必须拒绝且不得访问存储()
    {
        _repository.GetAsync(7, Arg.Any<CancellationToken>()).Returns(new SysOss
        {
            OssId = 7,
            FileName = "public/other.txt",
            OriginalName = "other.txt",
            Service = "local"
        });
        var store = Store();

        await Assert.ThrowsAsync<ServiceException>(async () => await store.ReadAsync(7));
        await Assert.ThrowsAsync<ServiceException>(async () => await store.DeleteAsync(7));

        await _resolver.DidNotReceive().ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _resolver.DidNotReceive().ResolvePrivateAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 文档端口读取私有对象并应幂等删除对象记录与缓存()
    {
        var entity = new SysOss
        {
            OssId = 42,
            FileName = DocumentFileStore.PrivateObjectPrefix + "2026/11/30/file.txt",
            OriginalName = "file.txt",
            Service = "local"
        };
        var reads = 0;
        _repository.GetAsync(42, Arg.Any<CancellationToken>()).Returns(_ => reads++ < 2 ? entity : null);
        var provider = Provider();
        provider.GetAsync(entity.FileName, Arg.Any<CancellationToken>())
            .Returns(new OssGetResult("hello"u8.ToArray(), "text/plain"));
        _resolver.ResolvePrivateAsync("local", Arg.Any<CancellationToken>()).Returns(provider);
        var store = Store();

        var file = await store.ReadAsync(42);
        Assert.NotNull(file);
        await using (file!.Content)
        {
            Assert.Equal("hello", await new StreamReader(file.Content!).ReadToEndAsync());
        }
        await store.DeleteAsync(42);
        await store.DeleteAsync(42);

        await provider.Received(1).DeleteAsync(entity.FileName, Arg.Any<CancellationToken>());
        await _repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 42 })),
            Arg.Any<CancellationToken>());
        await _translation.Received(1).InvalidateAsync(TranslationTypes.OssIdToUrl,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 42 })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 通用OSS列表与按ID查询不得返回文档私有对象()
    {
        await _database.Fsql.Insert(new List<SysOss>
        {
            new() { OssId = 1, FileName = "public/file.txt", OriginalName = "public.txt", Service = "local", CreateTime = Now },
            new() { OssId = 2, FileName = DocumentFileStore.PrivateObjectPrefix + "secret.txt", OriginalName = "secret.txt", Service = "local", CreateTime = Now }
        }).ExecuteAffrowsAsync();
        var configs = Substitute.For<ISysConfigRepository>();
        configs.GetByKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((SysConfig?)null);
        var pageHandler = new GetSysOssPageQueryHandler(_database.Fsql, configs, _currentUser);
        var idsHandler = new GetSysOssByIdsQueryHandler(_database.Fsql);

        var page = await pageHandler.Handle(new GetSysOssPageQuery(new PageQuery { PageNum = 1, PageSize = 50 },
            null, null, null, null, null, null), CancellationToken.None);
        var byIds = await idsHandler.Handle(new GetSysOssByIdsQuery([1, 2]), CancellationToken.None);

        Assert.Equal(1, page.Rows.Single().OssId);
        Assert.Equal(1, byIds.Single().OssId);
    }

    [Fact]
    public async Task 通用OSS下载预签名与删除必须拒绝文档私有对象()
    {
        var entity = new SysOss
        {
            OssId = 9,
            FileName = DocumentFileStore.PrivateObjectPrefix + "secret.txt",
            OriginalName = "secret.txt",
            Service = "local"
        };
        _repository.GetAsync(9, Arg.Any<CancellationToken>()).Returns(entity);
        _repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(new List<SysOss> { entity, new SysOss { OssId = 10, FileName = "public.txt", OriginalName = "public.txt" } });
        var download = new DownloadSysOssQueryHandler(_resolver, _repository);
        var presigned = new GetSysOssPresignedUrlQueryHandler(_resolver, _repository);
        var delete = new DeleteSysOssCommandHandler(_resolver, _repository, _translation);

        await Assert.ThrowsAsync<NotPermissionException>(async () =>
            await download.Handle(new DownloadSysOssQuery(9), CancellationToken.None));
        await Assert.ThrowsAsync<NotPermissionException>(async () =>
            await presigned.Handle(new GetSysOssPresignedUrlQuery(9, 60), CancellationToken.None));
        await Assert.ThrowsAsync<ServiceException>(async () =>
            await delete.Handle(new DeleteSysOssCommand([9, 10]), CancellationToken.None));

        await _resolver.DidNotReceive().ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData(null)]
    public async Task 文档专用S3配置为非私有策略时必须拒绝(string? accessPolicy)
    {
        var configs = Substitute.For<ISysOssConfigRepository>();
        configs.GetByKeyAsync("docs-private", Arg.Any<CancellationToken>()).Returns(Config(accessPolicy));
        var resolver = new OssProviderResolver(configs,
    new LocalOssStorageProvider(Options.Create(new OssOptions()), NullLogger<LocalOssStorageProvider>.Instance));

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await resolver.ResolvePrivateAsync("docs-private"));

        Assert.Contains("私有桶", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 文档专用S3私有配置应允许解析而本地配置仍回退本地存储()
    {
        var configs = Substitute.For<ISysOssConfigRepository>();
        configs.GetByKeyAsync("docs-private", Arg.Any<CancellationToken>()).Returns(Config("0"));
        var local = new LocalOssStorageProvider(Options.Create(new OssOptions()),
    NullLogger<LocalOssStorageProvider>.Instance);
        var resolver = new OssProviderResolver(configs, local);

        var provider = await resolver.ResolvePrivateAsync("docs-private");
        Assert.IsType<S3OssStorageProvider>(provider);
        ((S3OssStorageProvider)provider).Dispose();

        configs.GetByKeyAsync("local", Arg.Any<CancellationToken>()).Returns(Config("1", "local"));
        Assert.Same(local, await resolver.ResolvePrivateAsync("local"));
    }

    private DocumentFileStore Store() => new(_resolver, _repository, _currentUser,
        Options.Create(new OssOptions()), Options.Create(new DocumentLibraryOptions { OssConfigKey = "docs-private" }),
        new FixedTimeProvider(Now), _translation, NullLogger<DocumentFileStore>.Instance);

    private static IOssStorageProvider Provider()
    {
        var provider = Substitute.For<IOssStorageProvider>();
        provider.ServiceName.Returns("local");
        return provider;
    }

    private static SysOssConfig Config(string? accessPolicy, string key = "docs-private") => new()
    {
        ConfigKey = key,
        AccessKey = "test-access-key",
        SecretKey = "test-secret-key",
        BucketName = "documents",
        Endpoint = "127.0.0.1:1",
        IsHttps = "N",
        Region = "us-east-1",
        AccessPolicy = accessPolicy,
        Status = "Y"
    };
}
