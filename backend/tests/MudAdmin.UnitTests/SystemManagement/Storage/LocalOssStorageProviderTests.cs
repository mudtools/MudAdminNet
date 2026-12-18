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

/// <summary>本地对象存储测试（上传/读取/存在性/删除/URL 与路径穿越防护）。</summary>
public sealed class LocalOssStorageProviderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mudadmin-oss-" + Guid.NewGuid().ToString("N"));

    private LocalOssStorageProvider Provider()
        => new(Options.Create(new OssOptions { RootPath = _root, PublicBase = "/upload" }),
            NullLogger<LocalOssStorageProvider>.Instance);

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
