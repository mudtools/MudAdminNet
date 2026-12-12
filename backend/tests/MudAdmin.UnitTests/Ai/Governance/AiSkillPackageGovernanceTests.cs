using System.IO.Compression;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>
/// PRD-26 复审补齐：上传幂等/升版/并发冲突/补偿、存储回收推进与失败重试、同名多版本绑定不变量。
/// </summary>
public sealed class AiSkillPackageGovernanceTests
{
    private const string SkillMd =
        "---\nname: data-report\ndescription: 数据报表技能，用于按模板生成报表\n---\n# 报表技能\n正文内容";

    private static byte[] Zip(string skillMd = SkillMd)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("SKILL.md");
            using var stream = entry.Open();
            var bytes = Encoding.UTF8.GetBytes(skillMd);
            stream.Write(bytes, 0, bytes.Length);
        }
        return memory.ToArray();
    }

    private static IOptionsMonitor<AiOptions> AiOptionsMonitor(AiSkillOptions? skill = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions { Skill = skill ?? new AiSkillOptions { Enabled = true } });
        return monitor;
    }

    private static IOptionsMonitor<RetentionOptions> RetentionMonitor(int graceDays = 7)
    {
        var monitor = Substitute.For<IOptionsMonitor<RetentionOptions>>();
        monitor.CurrentValue.Returns(new RetentionOptions { SkillPackageGraceDays = graceDays });
        return monitor;
    }

    private static (SysAiSkillPackageHandlers.UploadHandler Handler, UploadAiSkillPackageCommand Command,
        IAiSkillPackageCatalog Catalog, IOssStorageProvider Provider) CreateUploadHandler(
        ISysAiSkillPackageRepository repository)
    {
        var provider = Substitute.For<IOssStorageProvider>();
        provider.ServiceName.Returns("local");
        provider.PutAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => new OssPutResult(call.ArgAt<string>(1), "http://local/" + call.ArgAt<string>(1), 1));

        var resolver = Substitute.For<IOssProviderResolver>();
        resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);

        var catalog = Substitute.For<IAiSkillPackageCatalog>();
        var handler = new SysAiSkillPackageHandlers.UploadHandler(
            repository,
            resolver,
            Substitute.For<ISysOssRepository>(),
            Substitute.For<ICurrentUser>(),
            Options.Create(new OssOptions()),
            AiOptionsMonitor(),
            TimeProvider.System,
            NullLogger<SysAiSkillPackageHandlers.UploadHandler>.Instance,
            catalog);
        var command = new UploadAiSkillPackageCommand("SKILL.md", "application/zip", Zip(), "变更说明");
        return (handler, command, catalog, provider);
    }

    [Fact]
    public async Task 同名同内容上传幂等命中既有版本且不再写存储()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        var existing = new SysAiSkillPackage { Id = 9, Name = "data-report", Version = 2 };
        repository.FindByNameAndSha256Async(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(existing);
        var (handler, command, _, provider) = CreateUploadHandler(repository);

        var result = await handler.Handle(command, default);

        Assert.False(result.Created);
        Assert.Equal(9, result.Id);
        Assert.Equal(2, result.Version);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>());
        await provider.DidNotReceiveWithAnyArgs().PutAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task 同名不同内容按最新版本号升版并失效运行时目录()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetLatestByNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SysAiSkillPackage { Id = 3, Name = "data-report", Version = 2 });
        SysAiSkillPackage? added = null;
        repository.AddAsync(Arg.Do<SysAiSkillPackage>(entity => added = entity), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var (handler, command, catalog, _) = CreateUploadHandler(repository);

        var result = await handler.Handle(command, default);

        Assert.True(result.Created);
        Assert.Equal(3, result.Version);
        Assert.NotNull(added);
        Assert.Equal(3, added!.Version);
        Assert.Equal(64, added.ZipSha256.Length);
        await catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 并发上传撞唯一键时给出可读提示()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetLatestByNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SysAiSkillPackage { Id = 3, Name = "data-report", Version = 2 });
        repository.AddAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException(
                "Duplicate entry 'data-report-3' for key 'uk_sys_ai_skill_package_name_version'")));
        var (handler, command, _, _) = CreateUploadHandler(repository);

        var exception = await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(command, default).AsTask());

        Assert.Contains("并发上传", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 上传事务失败后的补偿删除本次写入的存储对象()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.GetLatestByNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SysAiSkillPackage { Id = 3, Name = "data-report", Version = 2 });
        repository.AddAsync(Arg.Any<SysAiSkillPackage>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var (handler, command, _, provider) = CreateUploadHandler(repository);

        await handler.Handle(command, default);
        await command.CompensateAsync();

        await provider.Received(1).DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------- 存储回收

    private static SysAiSkillPackage DeletedRow(long id, long ossId, int version = 1)
        => new()
        {
            Id = id,
            Name = $"skill-{id}",
            Version = version,
            DeleteTime = DateTime.UtcNow.AddDays(-30),
            DelFlag = "1",
            ZipOssId = ossId,
            ZipSizeBytes = 1
        };

    private static SysOss Oss(long id, string key)
        => new() { OssId = id, FileName = key, Service = "local" };

    [Fact]
    public async Task 回收按行出队并跳过仍被引用与删除失败的行()
    {
        var rows = new[] { DeletedRow(1, 11), DeletedRow(2, 12), DeletedRow(3, 13) };
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        repository.ListDeletedBeforeAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(rows);
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.CountReferencesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(0);
        skillStore.CountReferencesAsync(1, Arg.Any<CancellationToken>()).Returns(1);
        var ossRepository = Substitute.For<ISysOssRepository>();
        ossRepository.GetAsync(11, Arg.Any<CancellationToken>()).Returns(Oss(11, "a.zip"));
        ossRepository.GetAsync(12, Arg.Any<CancellationToken>()).Returns(Oss(12, "b.zip"));
        ossRepository.GetAsync(13, Arg.Any<CancellationToken>()).Returns(Oss(13, "c.zip"));
        var provider = Substitute.For<IOssStorageProvider>();
        provider.DeleteAsync("b.zip", Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("存储不可用")));
        var resolver = Substitute.For<IOssProviderResolver>();
        resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);
        var handler = new SysAiSkillPackageHandlers.RecycleStorageHandler(
            repository, ossRepository, resolver, skillStore, RetentionMonitor(), TimeProvider.System,
            NullLogger<SysAiSkillPackageHandlers.RecycleStorageHandler>.Instance);

        var result = await handler.Handle(new RecycleAiSkillPackageStorageCommand(100), default);

        Assert.Equal(1, result.Recycled);
        Assert.Equal(1, result.SkippedReferenced);
        Assert.Equal(1, result.ObjectDeleteFailed);
        // 只有成功回收的行写 recycle_time；失败行保留记录与未回收标记，下一轮重试
        await repository.Received(1).MarkRecycledAsync(
            Arg.Is<SysAiSkillPackage>(entity => entity.Id == 3 && entity.RecycleTime != null),
            Arg.Any<CancellationToken>());
        await repository.DidNotReceive().MarkRecycledAsync(
            Arg.Is<SysAiSkillPackage>(entity => entity.Id == 2), Arg.Any<CancellationToken>());
        await ossRepository.Received(1).DeleteAsync(
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Single() == 13), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 回收宽限期关闭时不读取待回收行()
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        var handler = new SysAiSkillPackageHandlers.RecycleStorageHandler(
            repository,
            Substitute.For<ISysOssRepository>(),
            Substitute.For<IOssProviderResolver>(),
            Substitute.For<IAiAgentSkillStore>(),
            RetentionMonitor(graceDays: 0),
            TimeProvider.System,
            NullLogger<SysAiSkillPackageHandlers.RecycleStorageHandler>.Instance);

        var result = await handler.Handle(new RecycleAiSkillPackageStorageCommand(100), default);

        Assert.Equal(0, result.Recycled);
        await repository.DidNotReceiveWithAnyArgs().ListDeletedBeforeAsync(default, default, default);
    }

    // ---------------------------------------------------------------- 绑定不变量

    [Fact]
    public void 同一技能只允许绑定一个版本()
    {
        var v1 = new SysAiSkillPackage { Id = 1, Name = "shared", Version = 1 };
        var v2 = new SysAiSkillPackage { Id = 2, Name = "shared", Version = 2 };
        var other = new SysAiSkillPackage { Id = 3, Name = "other", Version = 1 };

        var exception = Assert.Throws<DomainException>(() =>
            SysAiSkillPackage.EnsureSingleVersionPerName([v1, v2]));        Assert.Contains("shared", exception.Message, StringComparison.Ordinal);
        SysAiSkillPackage.EnsureSingleVersionPerName([v2, other]);
    }
}
