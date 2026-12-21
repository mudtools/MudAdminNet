using System.IO.Compression;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.UnitTests.Testing.TestDoubles;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>
/// 上传幂等/升版/墓碑名称/补偿、编辑与回滚生成新版本、存储回收推进与失败重试、绑定不变量。
/// </summary>
public sealed class AiSkillGovernanceTests
{
    private const string SkillMd =
        "---\nname: data-report\ndescription: 数据报表技能，用于按模板生成报告\n---\n# 报表技能\n正文内容";

    private static byte[] Zip(string skillMd = SkillMd, params (string Path, string Content)[] extras)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("SKILL.md");
            if (skillMd.Length > 0)
            {
                using var stream = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(skillMd);
                stream.Write(bytes, 0, bytes.Length);
            }
            foreach (var (path, content) in extras)
            {
                var extra = archive.CreateEntry(path);
                using var extraStream = extra.Open();
                var bytes = Encoding.UTF8.GetBytes(content);
                extraStream.Write(bytes, 0, bytes.Length);
            }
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
        monitor.CurrentValue.Returns(new RetentionOptions { SkillGraceDays = graceDays });
        return monitor;
    }

    private static (IOssProviderResolver Resolver, IOssStorageProvider Provider, ISysOssRepository OssRepository)
        CreateStorage(byte[]? sourceZip = null, string sourceKey = "source.zip", long uploadedOssId = 7001)
    {
        var provider = Substitute.For<IOssStorageProvider>();
        provider.ServiceName.Returns("local");
        provider.PutAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => new OssPutResult(call.ArgAt<string>(1), "http://local/" + call.ArgAt<string>(1),
                (call.ArgAt<Stream>(0).Length)));
        provider.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(new OssGetResult(
                call.ArgAt<string>(0) == sourceKey ? sourceZip : null, "application/zip")));

        var resolver = Substitute.For<IOssProviderResolver>();
        resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);

        var ossRepository = Substitute.For<ISysOssRepository>();
        ossRepository.When(repository => repository.AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>()))
            .Do(call => call.Arg<SysOss>().OssId = uploadedOssId);
        return (resolver, provider, ossRepository);
    }

    private static AiSkillVersionPublisher CreatePublisher(
        ISysAiSkillRepository skillRepository, ISysAiSkillVersionRepository versionRepository,
        IOssProviderResolver resolver, ISysOssRepository ossRepository, IAiSkillCatalog catalog,
        IAiAgentSkillStore? skillStore = null, AiSkillDependencyValidator? validator = null)
        => new(skillRepository, versionRepository,
            new AiSkillPackageStore(resolver, ossRepository, Substitute.For<ICurrentUser>(),
                Options.Create(new OssOptions()), TimeProvider.System, NullLogger<AiSkillPackageStore>.Instance),
            catalog,
            new AiSkillReferenceGuard(skillStore ?? Substitute.For<IAiAgentSkillStore>()),
            validator ?? new AiSkillDependencyValidatorDouble().Validator,
            TimeProvider.System);

    private static (SysAiSkillHandlers.UploadHandler Handler, UploadAiSkillCommand Command,
        IAiSkillCatalog Catalog, IOssStorageProvider Provider) CreateUploadHandler(
        ISysAiSkillRepository skillRepository, ISysAiSkillVersionRepository versionRepository,
        byte[]? zip = null)
    {
        var (resolver, provider, ossRepository) = CreateStorage();
        var catalog = Substitute.For<IAiSkillCatalog>();
        var handler = new SysAiSkillHandlers.UploadHandler(AiOptionsMonitor(),
            CreatePublisher(skillRepository, versionRepository, resolver, ossRepository, catalog));
        var command = new UploadAiSkillCommand("SKILL.md", "application/zip", zip ?? Zip(), "变更说明");
        return (handler, command, catalog, provider);
    }

    [Fact]
    public async Task 同名同内容上传幂等命中既有版本且不再写存储()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var existingSkill = new SysAiSkill { Id = 9, Name = "data-report" };
        skillRepository.GetByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(existingSkill));
        var existingVersion = SysAiSkillVersion.Create(9, 2, "描述", "正文", null, 11,
            new string('a', 64), 1, null, AiSkillVersionSources.Upload);
        existingVersion.Id = 91;
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.FindBySkillAndShaAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(existingVersion));
        var (handler, command, _, provider) = CreateUploadHandler(skillRepository, versionRepository);

        var result = await handler.Handle(command, default);

        Assert.False(result.Created);
        Assert.Equal(9, result.SkillId);
        Assert.Equal(91, result.VersionId);
        Assert.Equal(2, result.VersionNo);
        Assert.Contains("一致", result.Message, StringComparison.Ordinal);
        await versionRepository.DidNotReceive().AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>());
        await provider.DidNotReceiveWithAnyArgs().PutAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task 同名不同内容按最新版本号升版并失效运行时目录()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var existingSkill = new SysAiSkill { Id = 3, Name = "data-report" };
        skillRepository.GetByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(existingSkill));
        skillRepository.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.FindBySkillAndShaAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));
        versionRepository.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        SysAiSkillVersion? added = null;
        versionRepository.AddAsync(Arg.Do<SysAiSkillVersion>(entity => added = entity),
            Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var (handler, command, catalog, _) = CreateUploadHandler(skillRepository, versionRepository);

        var result = await handler.Handle(command, default);

        Assert.True(result.Created);
        Assert.Equal(3, result.SkillId);
        Assert.Equal(3, result.VersionNo);
        Assert.Contains("已创建技能新版本（v3）", result.Message, StringComparison.Ordinal);
        Assert.NotNull(added);
        Assert.Equal(3, added!.VersionNo);
        Assert.Equal(3, added.SkillId);
        Assert.Equal(AiSkillVersionSources.Upload, added.Source);
        Assert.Equal(SysAiSkillVersion.MaxSha256Length, added.ZipSha256.Length);
        await catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新技能上传创建资产与首版本()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(null));
        SysAiSkill? addedSkill = null;
        skillRepository.When(repository => repository.AddAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                addedSkill = call.Arg<SysAiSkill>();
                addedSkill.Id = 500;
            });
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetNextVersionNoAsync(500, Arg.Any<CancellationToken>()).Returns(1);
        versionRepository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var (handler, command, catalog, _) = CreateUploadHandler(skillRepository, versionRepository);

        var result = await handler.Handle(command, default);

        Assert.True(result.Created);
        Assert.Equal(500, result.SkillId);
        Assert.Equal(1, result.VersionNo);
        Assert.Contains("技能上传成功（v1）", result.Message, StringComparison.Ordinal);
        Assert.NotNull(addedSkill);
        Assert.Equal("data-report", addedSkill!.Name);
        await catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 已删除墓碑名称不可复用()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var tombstone = new SysAiSkill { Id = 9, Name = "data-report", DelFlag = "1" };
        skillRepository.GetByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(tombstone));
        var (handler, command, _, provider) = CreateUploadHandler(skillRepository,
            Substitute.For<ISysAiSkillVersionRepository>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(command, default).AsTask());

        Assert.Contains("名称不可复用", exception.Message, StringComparison.Ordinal);
        await provider.DidNotReceiveWithAnyArgs().PutAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task 并发上传撞唯一键时给出可读提示()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(new SysAiSkill { Id = 3, Name = "data-report" }));
        skillRepository.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.FindBySkillAndShaAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));
        versionRepository.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        versionRepository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException(
                "Duplicate entry '3-3' for key 'uk_sys_ai_skill_version_skill_no'")));
        var (handler, command, _, _) = CreateUploadHandler(skillRepository, versionRepository);

        var exception = await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(command, default).AsTask());

        Assert.Contains("并发上传", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 上传事务失败后的补偿删除本次写入的存储对象()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetByNameAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(new SysAiSkill { Id = 3, Name = "data-report" }));
        skillRepository.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.FindBySkillAndShaAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));
        versionRepository.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        versionRepository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("落库失败")));
        var (handler, command, _, provider) = CreateUploadHandler(skillRepository, versionRepository);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(command, default).AsTask());
        await provider.Received(1).PutAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await command.CompensateAsync();

        await provider.Received(1).DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------- 编辑 / 回滚

    private static (SysAiSkillVersion Base, SysAiSkillVersion Target) EditFixture()
    {
        var baseVersion = SysAiSkillVersion.Create(3, 2, "旧描述", "旧正文", "[]", 50,
            new string('a', 64), 1, null, AiSkillVersionSources.Upload);
        baseVersion.Id = 10;
        var target = SysAiSkillVersion.Create(3, 1, "更早描述", "更早正文", null, 48,
            new string('b', 64), 1, null, AiSkillVersionSources.Upload);
        target.Id = 8;
        return (baseVersion, target);
    }

    private static (SysAiSkillHandlers.CreateVersionHandler Handler, IAiSkillCatalog Catalog,
        IOssStorageProvider Provider) CreateEditHandler(
        ISysAiSkillRepository skillRepository, ISysAiSkillVersionRepository versionRepository,
        byte[] sourceZip)
    {
        var (resolver, provider, ossRepository) = CreateStorage(sourceZip);
        ossRepository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 50, FileName = "source.zip", Service = "local"
            }));
        var catalog = Substitute.For<IAiSkillCatalog>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.CountActiveReferencesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(0);
        var handler = new SysAiSkillHandlers.CreateVersionHandler(AiOptionsMonitor(),
            CreatePublisher(skillRepository, versionRepository, resolver, ossRepository, catalog, skillStore));
        return (handler, catalog, provider);
    }

    private static (ISysAiSkillRepository SkillRepository, ISysAiSkillVersionRepository VersionRepository)
        EditRepositories(SysAiSkillVersion baseVersion, SysAiSkillVersion? target = null)
    {
        var skill = new SysAiSkill { Id = baseVersion.SkillId, Name = "data-report" };
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetForUpdateAsync(skill.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(skill));
        skillRepository.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetForUpdateAsync(baseVersion.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        versionRepository.GetAsync(baseVersion.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        versionRepository.GetLatestAsync(baseVersion.SkillId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        versionRepository.GetNextVersionNoAsync(baseVersion.SkillId, Arg.Any<CancellationToken>()).Returns(3);
        versionRepository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<SysAiSkillVersion>().Id = 33;
                return Task.CompletedTask;
            });
        if (target is not null)
        {
            versionRepository.GetForUpdateAsync(target.Id, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<SysAiSkillVersion?>(target));
            versionRepository.GetAsync(target.Id, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<SysAiSkillVersion?>(target));
        }
        return (skillRepository, versionRepository);
    }

    [Fact]
    public async Task 在线编辑生成递增新版本并保留资源条目()
    {
        var (baseVersion, _) = EditFixture();
        var sourceZip = Zip(SkillMd, ("assets/template.csv", "日期,金额\n2026-01-01,1"));
        var (skillRepository, versionRepository) = EditRepositories(baseVersion);
        var (handler, catalog, provider) = CreateEditHandler(skillRepository, versionRepository, sourceZip);

        var result = await handler.Handle(new CreateAiSkillVersionCommand(3, 10, "新描述", "新的正文内容", "调整指令"),
            default);

        Assert.Equal(33, result.Id);
        Assert.Equal(3, result.VersionNo);
        Assert.Equal("新描述", result.Description);
        Assert.Equal("新的正文内容", result.Content);
        Assert.Equal(AiSkillVersionSources.Edit, result.Source);
        Assert.Equal("调整指令", result.Remark);
        Assert.Equal("assets/template.csv", Assert.Single(result.ResourceDetails).Path);
        await versionRepository.Received(1).AddAsync(
            Arg.Is<SysAiSkillVersion>(entity => entity.VersionNo == 3 && entity.Source == AiSkillVersionSources.Edit
                && entity.Description == "新描述" && entity.SkillMd == "新的正文内容"),
            Arg.Any<CancellationToken>());
        await provider.Received(1).PutAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 在线编辑内容未变化时拒绝且不写存储()
    {
        var (baseVersion, _) = EditFixture();
        baseVersion.Description = "旧描述";
        baseVersion.SkillMd = "旧正文";
        var sourceZip = Zip(SkillMd);
        var (skillRepository, versionRepository) = EditRepositories(baseVersion);
        var (handler, _, provider) = CreateEditHandler(skillRepository, versionRepository, sourceZip);

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiSkillVersionCommand(3, 10, "旧描述", "旧正文", null), default).AsTask());

        Assert.Contains("内容未发生变化", exception.Message, StringComparison.Ordinal);
        await provider.DidNotReceiveWithAnyArgs().PutAsync(default!, default!, default, default);
        await versionRepository.DidNotReceive().AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 基准版本过期时拒绝编辑()
    {
        var (baseVersion, _) = EditFixture();
        var newer = SysAiSkillVersion.Create(3, 3, "最新", "最新正文", null, 60,
            new string('c', 64), 1, null, AiSkillVersionSources.Edit);
        newer.Id = 12;
        var (skillRepository, versionRepository) = EditRepositories(baseVersion);
        versionRepository.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(newer));
        var (handler, _, _) = CreateEditHandler(skillRepository, versionRepository, Zip(SkillMd));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiSkillVersionCommand(3, 10, "新描述", "新正文", null), default).AsTask());

        Assert.Contains("技能已被更新", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 在线编辑描述或正文超限时拒绝且不写存储()
    {
        var (baseVersion, _) = EditFixture();
        var (skillRepository, versionRepository) = EditRepositories(baseVersion);
        var (handler, _, provider) = CreateEditHandler(skillRepository, versionRepository, Zip(SkillMd));

        var longDescription = new string('字', SysAiSkillVersion.MaxDescriptionLength + 1);
        var descriptionException = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiSkillVersionCommand(3, 10, longDescription, "新正文", null), default)
                .AsTask());
        Assert.Contains("技能描述不能超过", descriptionException.Message, StringComparison.Ordinal);

        var longContent = new string('字', SysAiSkillVersion.MaxSkillMdChars + 1);
        var contentException = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiSkillVersionCommand(3, 10, "新描述", longContent, null), default)
                .AsTask());
        Assert.Contains("正文不能超过", contentException.Message, StringComparison.Ordinal);

        var newlineException = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new CreateAiSkillVersionCommand(3, 10, "第一行\n第二行", "新正文", null), default)
                .AsTask());
        Assert.Contains("不能包含换行", newlineException.Message, StringComparison.Ordinal);

        await provider.DidNotReceiveWithAnyArgs().PutAsync(default!, default!, default, default);
        await versionRepository.DidNotReceive().AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 回滚把目标历史版本复制为新的最新版本()
    {
        var (baseVersion, target) = EditFixture();
        var targetZip = Zip("---\nname: data-report\ndescription: 更早描述\n---\n更早正文");
        var (skillRepository, versionRepository) = EditRepositories(baseVersion, target);
        var (resolver, provider, ossRepository) = CreateStorage(targetZip, sourceKey: "target.zip");
        ossRepository.GetAsync(target.ZipOssId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = target.ZipOssId, FileName = "target.zip", Service = "local"
            }));
        var catalog = Substitute.For<IAiSkillCatalog>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.CountActiveReferencesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(0);
        var handler = new SysAiSkillHandlers.RollbackHandler(AiOptionsMonitor(),
            CreatePublisher(skillRepository, versionRepository, resolver, ossRepository, catalog, skillStore));

        var result = await handler.Handle(new RollbackAiSkillCommand(3, 10, 8, null), default);

        Assert.Equal(3, result.VersionNo);
        Assert.Equal(AiSkillVersionSources.Rollback, result.Source);
        Assert.Equal("更早描述", result.Description);
        Assert.Equal("更早正文", result.Content);
        Assert.Equal("回滚自 v1", result.Remark);
        await versionRepository.Received(1).AddAsync(
            Arg.Is<SysAiSkillVersion>(entity => entity.Source == AiSkillVersionSources.Rollback
                && entity.VersionNo == 3 && entity.SkillMd == "更早正文"),
            Arg.Any<CancellationToken>());
        await provider.Received(1).PutAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 回滚目标已是当前最新版本时拒绝()
    {
        var (baseVersion, target) = EditFixture();
        var (skillRepository, versionRepository) = EditRepositories(baseVersion, target);
        var (resolver, _, ossRepository) = CreateStorage();
        var handler = new SysAiSkillHandlers.RollbackHandler(AiOptionsMonitor(),
            CreatePublisher(skillRepository, versionRepository, resolver, ossRepository,
                Substitute.For<IAiSkillCatalog>()));

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new RollbackAiSkillCommand(3, 10, 10, null), default).AsTask());

        Assert.Contains("无需回滚", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 在线编辑事务失败后补偿删除本次重建上传的存储对象()
    {
        var (baseVersion, _) = EditFixture();
        var (skillRepository, versionRepository) = EditRepositories(baseVersion);
        versionRepository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("落库失败")));
        var (handler, _, provider) = CreateEditHandler(skillRepository, versionRepository, Zip(SkillMd));
        var command = new CreateAiSkillVersionCommand(3, 10, "新描述", "新的正文内容", null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(command, default).AsTask());
        await provider.Received(1).PutAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await command.CompensateAsync();

        await provider.Received(1).DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------- 存储回收

    private static SysAiSkillVersion DeletedRow(long id, long ossId, int version = 1)
    {
        var row = SysAiSkillVersion.Create(id, version, "描述", "正文", null, ossId,
            new string('a', 64), 1, null, AiSkillVersionSources.Upload);
        row.Id = id;
        row.DeleteTime = DateTime.UtcNow.AddDays(-30);
        row.DelFlag = "1";
        return row;
    }

    private static SysOss Oss(long id, string key)
        => new() { OssId = id, FileName = key, Service = "local" };

    [Fact]
    public async Task 回收跳过仍被引用与对象删除失败的行()
    {
        var rows = new[] { DeletedRow(1, 11), DeletedRow(2, 12), DeletedRow(3, 13) };
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.ListDeletedBeforeAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(rows);
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.CountActiveReferencesAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(0);
        skillStore.CountActiveReferencesAsync(1, Arg.Any<CancellationToken>()).Returns(1);
        var ossRepository = Substitute.For<ISysOssRepository>();
        ossRepository.GetAsync(11, Arg.Any<CancellationToken>()).Returns(Oss(11, "a.zip"));
        ossRepository.GetAsync(12, Arg.Any<CancellationToken>()).Returns(Oss(12, "b.zip"));
        ossRepository.GetAsync(13, Arg.Any<CancellationToken>()).Returns(Oss(13, "c.zip"));
        var provider = Substitute.For<IOssStorageProvider>();
        provider.DeleteAsync("b.zip", Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("存储不可用")));
        var resolver = Substitute.For<IOssProviderResolver>();
        resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(provider);
        var handler = new SysAiSkillHandlers.RecycleStorageHandler(
            versionRepository, ossRepository, resolver, new AiSkillReferenceGuard(skillStore), RetentionMonitor(),
            TimeProvider.System, NullLogger<SysAiSkillHandlers.RecycleStorageHandler>.Instance);

        var result = await handler.Handle(new RecycleAiSkillStorageCommand(100), default);

        Assert.Equal(1, result.Recycled);
        Assert.Equal(1, result.SkippedReferenced);
        Assert.Equal(1, result.ObjectDeleteFailed);
        // 只有成功回收的行写 recycle_time；失败行保留记录与未回收标记，下一轮重试
        await versionRepository.Received(1).MarkRecycledAsync(
            Arg.Is<SysAiSkillVersion>(entity => entity.Id == 3 && entity.RecycleTime != null),
            Arg.Any<CancellationToken>());
        await versionRepository.DidNotReceive().MarkRecycledAsync(
            Arg.Is<SysAiSkillVersion>(entity => entity.Id == 2), Arg.Any<CancellationToken>());
        await ossRepository.Received(1).DeleteAsync(
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Single() == 13), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 回收宽限期关闭时不读取待回收行()
    {
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        var handler = new SysAiSkillHandlers.RecycleStorageHandler(
            versionRepository,
            Substitute.For<ISysOssRepository>(),
            Substitute.For<IOssProviderResolver>(),
            new AiSkillReferenceGuard(Substitute.For<IAiAgentSkillStore>()),
            RetentionMonitor(graceDays: 0),
            TimeProvider.System,
            NullLogger<SysAiSkillHandlers.RecycleStorageHandler>.Instance);

        var result = await handler.Handle(new RecycleAiSkillStorageCommand(100), default);

        Assert.Equal(0, result.Recycled);
        await versionRepository.DidNotReceiveWithAnyArgs().ListDeletedBeforeAsync(default, default, default);
    }

    // ---------------------------------------------------------------- 绑定不变量

    [Fact]
    public void 同一技能只允许绑定一个版本()
    {
        var v1 = SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, new string('a', 64), 1, null,
            AiSkillVersionSources.Upload);
        var v2 = SysAiSkillVersion.Create(1, 2, "d", "m", null, 2, new string('b', 64), 1, null,
            AiSkillVersionSources.Upload);
        var other = SysAiSkillVersion.Create(2, 1, "d", "m", null, 3, new string('c', 64), 1, null,
            AiSkillVersionSources.Upload);

        var exception = Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.EnsureSingleVersionPerSkill([v1, v2]));
        Assert.Contains("1", exception.Message, StringComparison.Ordinal);
        SysAiSkillVersion.EnsureSingleVersionPerSkill([v2, other]);
    }
}
