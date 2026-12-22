using System.IO.Compression;
using System.Reflection;
using System.Text;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiSkills;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.UnitTests.Testing;
using MudAdmin.UnitTests.Testing.TestDoubles;

using MudAdmin.SharedKernel.Domain;
using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>技能命令拆分后的包存储、版本发布器、引用守卫、Handler 依赖与 DI 组合回归。</summary>
public sealed class AiSkillCommandSplitTests
{
    private const string SkillMd =
        "---\nname: data-report\ndescription: 数据报表技能，用于按模板生成报告\n---\n# 报表技能\n正文内容";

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

    private static AiSkillOptions SkillOptions(bool enabled = true)
        => new() { Enabled = enabled };

    private static IOptionsMonitor<AiOptions> AiMonitor(bool enabled = true)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions { Skill = SkillOptions(enabled) });
        return monitor;
    }

    private static IOptionsMonitor<RetentionOptions> RetentionMonitor(int graceDays = 7)
    {
        var monitor = Substitute.For<IOptionsMonitor<RetentionOptions>>();
        monitor.CurrentValue.Returns(new RetentionOptions { SkillGraceDays = graceDays });
        return monitor;
    }

    private static AiSkillVersionPublisher CreatePublisher(ISysAiSkillRepository skills,
        ISysAiSkillVersionRepository versions, AiSkillPackageStore packageStore, IAiSkillCatalog catalog,
        AiSkillReferenceGuard guard, AiSkillDependencyValidator? validator = null)
        => new(skills, versions, packageStore, catalog, guard,
            validator ?? new AiSkillDependencyValidatorDouble().Validator, TimeProvider.System);

    private sealed class Fixture
    {
        public Fixture(byte[]? sourceZip = null, string sourceKey = "source.zip", long uploadedOssId = 7001)
        {
            Provider = new FakeOssStorageProvider { SourceContent = sourceZip, SourceKey = sourceKey };
            Resolver.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IOssStorageProvider>(Provider));
            Resolver.ResolvePrivateAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IOssStorageProvider>(Provider));
            OssRepository.When(repository => repository.AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>()))
                .Do(call =>
                {
                    var entity = call.Arg<SysOss>();
                    entity.OssId = uploadedOssId;
                    entity.FileName ??= "uploaded.zip";
                    entity.Service ??= "local";
                });
            PackageStore = new AiSkillPackageStore(Resolver, OssRepository, Substitute.For<ICurrentUser>(),
                Options.Create(new OssOptions()), TimeProvider.System, NullLogger<AiSkillPackageStore>.Instance);
            Guard = new AiSkillReferenceGuard(SkillStore);
            Dependencies = new AiSkillDependencyValidatorDouble();
            Publisher = CreatePublisher(Skills, Versions, PackageStore, Catalog, Guard, Dependencies.Validator);
        }

        public ISysAiSkillRepository Skills { get; } = Substitute.For<ISysAiSkillRepository>();
        public ISysAiSkillVersionRepository Versions { get; } = Substitute.For<ISysAiSkillVersionRepository>();
        public IAiSkillCatalog Catalog { get; } = Substitute.For<IAiSkillCatalog>();
        public IAiAgentSkillStore SkillStore { get; } = Substitute.For<IAiAgentSkillStore>();
        public ISysOssRepository OssRepository { get; } = Substitute.For<ISysOssRepository>();
        public FakeOssStorageProvider Provider { get; }
        public IOssProviderResolver Resolver { get; } = Substitute.For<IOssProviderResolver>();
        public AiSkillPackageStore PackageStore { get; }
        public AiSkillDependencyValidatorDouble Dependencies { get; }
        public AiSkillReferenceGuard Guard { get; }
        public AiSkillVersionPublisher Publisher { get; }

        public List<Func<Task>> Compensations { get; } = [];

        public Action<Func<Task>> Capture => Compensations.Add;
    }

    private sealed class FakeOssStorageProvider : IOssStorageProvider
    {
        public string ServiceName => "local";

        public byte[]? SourceContent { get; set; }

        public string? SourceKey { get; set; }

        public List<(string Key, string? ContentType, byte[] Bytes)> Puts { get; } = [];

        public List<string> Deletes { get; } = [];

        public Exception? DeleteException { get; set; }

        public Action<string>? OnPut { get; set; }

        public Task<OssPutResult> PutAsync(Stream content, string key, string? contentType, CancellationToken ct = default)
        {
            using var memory = new MemoryStream();
            content.CopyTo(memory);
            var bytes = memory.ToArray();
            Puts.Add((key, contentType, bytes));
            OnPut?.Invoke(key);
            return Task.FromResult(new OssPutResult(key, "http://local/" + key, bytes.LongLength));
        }

        public Task<OssGetResult> GetAsync(string key, CancellationToken ct = default)
            => Task.FromResult(new OssGetResult(
                string.Equals(key, SourceKey, StringComparison.Ordinal) ? SourceContent : null, "application/zip"));

        public Task DeleteAsync(string key, CancellationToken ct = default)
        {
            Deletes.Add(key);
            if (DeleteException is not null)
            {
                throw DeleteException;
            }
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => Task.FromResult(false);

        public string GetUrl(string key) => "http://local/" + key;

        public Task<string> GetPresignedUrlAsync(string key, TimeSpan expiry, CancellationToken ct = default)
            => Task.FromResult("http://local/" + key);
    }

    private static SysAiSkillVersion Version(long id, long skillId, int versionNo, string description = "旧描述",
        string content = "旧正文", long ossId = 50, string? source = null, string? metadataJson = null)
    {
        var version = SysAiSkillVersion.Create(skillId, versionNo, description, content, null, ossId,
            new string('a', SysAiSkillVersion.MaxSha256Length), 1, null, source ?? AiSkillVersionSources.Upload,
            metadataJson);
        version.Id = id;
        return version;
    }

    private static SysAiSkill Skill(long id, string name = "data-report")
    {
        var skill = SysAiSkill.Create(name);
        skill.Id = id;
        return skill;
    }

    [Fact]
    public async Task 包存储_上传带aiSkill前缀并登记补偿删除()
    {
        var fixture = new Fixture();
        var zip = Zip();

        var ossId = await fixture.PackageStore.UploadAsync(
            new AiSkillPackageUpload(zip, "data-report.zip"), fixture.Capture, CancellationToken.None);

        Assert.Equal(7001, ossId);
        var put = Assert.Single(fixture.Provider.Puts);
        Assert.StartsWith("ai-skill/", put.Key, StringComparison.Ordinal);
        Assert.EndsWith(".zip", put.Key, StringComparison.Ordinal);
        Assert.Equal("application/zip", put.ContentType);
        Assert.Equal(zip, put.Bytes);
        await fixture.OssRepository.Received(1).AddAsync(
            Arg.Is<SysOss>(entity => entity.OriginalName == "data-report.zip" && entity.FileName == put.Key),
            Arg.Any<CancellationToken>());

        var compensation = Assert.Single(fixture.Compensations);
        await compensation();
        Assert.Equal([put.Key], fixture.Provider.Deletes);
    }

    [Fact]
    public async Task 包存储_补偿删除异常只记录日志不重抛()
    {
        var fixture = new Fixture();
        fixture.Provider.DeleteException = new IOException("存储不可用");
        await fixture.PackageStore.UploadAsync(new AiSkillPackageUpload(Zip(), "data-report.zip"),
            fixture.Capture, CancellationToken.None);

        var compensation = Assert.Single(fixture.Compensations);
        await compensation();

        Assert.Single(fixture.Provider.Deletes);
    }

    [Fact]
    public async Task 包存储_落库失败时清理已上传对象并上抛()
    {
        var fixture = new Fixture();
        fixture.OssRepository.AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("落库失败")));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.PackageStore.UploadAsync(new AiSkillPackageUpload(Zip(), "data-report.zip"),
                _ => { }, CancellationToken.None));

        Assert.Equal("落库失败", exception.Message);
        Assert.Single(fixture.Provider.Deletes);
    }

    [Fact]
    public async Task 包存储_读取不存在或内容为空给出可读错误()
    {
        var fixture = new Fixture();
        fixture.OssRepository.GetAsync(55, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(null));

        var missing = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.PackageStore.ReadZipAsync(55, CancellationToken.None));
        Assert.Equal("技能源文件不存在或已被回收", missing.Message);

        fixture.OssRepository.GetAsync(55, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss { OssId = 55, FileName = "source.zip", Service = "local" }));
        fixture.Provider.SourceKey = "source.zip";
        fixture.Provider.SourceContent = null;
        var empty = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.PackageStore.ReadZipAsync(55, CancellationToken.None));
        Assert.Equal("读取技能源文件失败，请稍后重试", empty.Message);

        var expected = Zip();
        fixture.Provider.SourceContent = expected;
        Assert.Equal(expected, await fixture.PackageStore.ReadZipAsync(55, CancellationToken.None));
    }

    [Fact]
    public async Task 发布器_上传新技能按顺序落库并返回成功消息()
    {
        var fixture = new Fixture();
        var order = new List<string>();
        fixture.Skills.GetByNameAsync("data-report", true, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                order.Add("name");
                return Task.FromResult<SysAiSkill?>(null);
            });
        fixture.Skills.When(repository => repository.AddAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                order.Add("add-skill");
                call.Arg<SysAiSkill>().Id = 500;
            });
        fixture.Versions.GetNextVersionNoAsync(500, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                order.Add("next-version");
                return Task.FromResult(1);
            });
        fixture.Provider.OnPut = _ => order.Add("put");
        fixture.OssRepository.When(repository => repository.AddAsync(Arg.Any<SysOss>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                order.Add("oss-add");
                var entity = call.Arg<SysOss>();
                entity.OssId = 7001;
                entity.FileName ??= "uploaded.zip";
                entity.Service ??= "local";
            });
        fixture.Versions.When(repository => repository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                order.Add("add-version");
                call.Arg<SysAiSkillVersion>().Id = 33;
            });
        fixture.Catalog.When(catalog => catalog.InvalidateAsync(Arg.Any<CancellationToken>()))
            .Do(_ => order.Add("invalidate"));

        var result = await fixture.Publisher.UploadAsync(SkillOptions(), Zip(), "初版", fixture.Capture,
            CancellationToken.None);

        Assert.Equal(
            ["name", "add-skill", "next-version", "put", "oss-add", "add-version", "invalidate"],
            order);
        Assert.True(result.Created);
        Assert.Equal(500, result.SkillId);
        Assert.Equal(33, result.VersionId);
        Assert.Equal(1, result.VersionNo);
        Assert.Equal("技能上传成功（v1）", result.Message);
        await fixture.Catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
        Assert.Single(fixture.Compensations);
    }

    [Fact]
    public async Task 发布器_上传同内容幂等与墓碑名称拒绝()
    {
        var fixture = new Fixture();
        var existing = Skill(9);
        fixture.Skills.GetByNameAsync("data-report", true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(existing));
        var existingVersion = Version(91, 9, 2, "描述", "正文");
        fixture.Versions.FindBySkillAndShaAsync(9, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(existingVersion));

        var duplicate = await fixture.Publisher.UploadAsync(SkillOptions(), Zip(), null, _ => { },
            CancellationToken.None);

        Assert.False(duplicate.Created);
        Assert.Equal(91, duplicate.VersionId);
        Assert.Equal("内容与现有版本 v2 一致，未创建新版本", duplicate.Message);
        Assert.Empty(fixture.Provider.Puts);
        await fixture.Catalog.DidNotReceiveWithAnyArgs().InvalidateAsync(default);

        var tombstone = Skill(10);
        tombstone.DelFlag = "1";
        fixture.Skills.GetByNameAsync("data-report", true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(tombstone));
        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.UploadAsync(SkillOptions(), Zip(), null, _ => { }, CancellationToken.None));
        Assert.Contains("名称不可复用", exception.Message, StringComparison.Ordinal);
        Assert.Empty(fixture.Provider.Puts);
    }

    [Fact]
    public async Task 发布器_上传唯一冲突与并发失败给出对应异常()
    {
        var fixture = new Fixture();
        fixture.Skills.GetByNameAsync("data-report", true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(null));
        fixture.Skills.AddAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException(
                "Duplicate entry 'data-report' for key 'uk_sys_ai_skill_name'")));

        var conflict = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.UploadAsync(SkillOptions(), Zip(), null, _ => { }, CancellationToken.None));
        Assert.Equal("同名技能正在被并发上传，请刷新后重试", conflict.Message);

        fixture.Skills.GetByNameAsync("data-report", true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Versions.FindBySkillAndShaAsync(3, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        fixture.Versions.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException(
                "Duplicate entry '3-3' for key 'uk_sys_ai_skill_version_skill_no'")));
        var versionConflict = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.UploadAsync(SkillOptions(), Zip(), null, _ => { }, CancellationToken.None));
        Assert.Equal("同名技能正在被并发上传，请刷新后重试", versionConflict.Message);
    }

    [Fact]
    public async Task 发布器_上传旧技能更新CAS失败抛并发冲突()
    {
        var fixture = new Fixture();
        fixture.Skills.GetByNameAsync("data-report", true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Versions.FindBySkillAndShaAsync(3, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        fixture.Versions.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>())
            .Returns(false);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => fixture.Publisher.UploadAsync(SkillOptions(), Zip(), null, _ => { }, CancellationToken.None));
    }

    [Fact]
    public async Task 发布器_在线编辑校验基准内容未变按最新版本与来源落库()
    {
        var fixture = new Fixture(Zip(), "source.zip");
        fixture.OssRepository.GetAsync(50, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 50, FileName = "source.zip", Service = "local"
            }));
        var baseVersion = Version(10, 3, 2);
        var skill = Skill(3);
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(skill));
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        SysAiSkillVersion? added = null;
        fixture.Versions.When(repository => repository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                added = call.Arg<SysAiSkillVersion>();
                added.Id = 33;
            });
        fixture.SkillStore.CountActiveReferencesAsync(33, Arg.Any<CancellationToken>()).Returns(2);

        var result = await fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
            new AiSkillEditInput(" 新描述 ", " 新正文 \n", " 调整指令 "), fixture.Capture,
            CancellationToken.None);

        Assert.NotNull(added);
        Assert.Equal(3, added!.VersionNo);
        Assert.Equal("新描述", added.Description);
        Assert.Equal("新正文", added.SkillMd);
        Assert.Equal(AiSkillVersionSources.Edit, added.Source);
        Assert.Equal("调整指令", added.Remark);
        Assert.Equal(33, result.Id);
        Assert.Equal(3, result.VersionNo);
        Assert.Equal("新描述", result.Description);
        Assert.Equal("新正文", result.Content);
        Assert.Equal(AiSkillVersionSources.Edit, result.Source);
        Assert.Equal("调整指令", result.Remark);
        Assert.True(result.IsLatest);
        Assert.Equal(2, result.ActiveReferenceCount);
        Assert.NotEqual(DateTime.MinValue, result.CreateTime);
        Assert.Single(fixture.Provider.Puts);
        await fixture.OssRepository.Received(1).AddAsync(
            Arg.Is<SysOss>(entity => entity.OriginalName == "data-report.zip"),
            Arg.Any<CancellationToken>());
        await fixture.Catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
        await fixture.SkillStore.Received(1).CountActiveReferencesAsync(33, Arg.Any<CancellationToken>());
        Assert.Single(fixture.Compensations);
    }

    [Fact]
    public async Task 发布器_在线编辑含引号与反斜杠的描述重建成功并逐字落库()
    {
        var fixture = new Fixture(Zip(), "source.zip");
        fixture.OssRepository.GetAsync(50, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 50, FileName = "source.zip", Service = "local"
            }));
        var baseVersion = Version(10, 3, 2);
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        SysAiSkillVersion? added = null;
        fixture.Versions.When(repository => repository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                added = call.Arg<SysAiSkillVersion>();
                added.Id = 33;
            });
        fixture.SkillStore.CountActiveReferencesAsync(33, Arg.Any<CancellationToken>()).Returns(2);

        const string description = "\"带引号\" 与 \\ 反斜杠";
        var result = await fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
            new AiSkillEditInput(description, "新正文", null), _ => { }, CancellationToken.None);

        Assert.NotNull(added);
        Assert.Equal(description, added!.Description);
        Assert.Equal("新正文", added.SkillMd);
        Assert.Equal(AiSkillVersionSources.Edit, added.Source);
        Assert.Equal(3, result.VersionNo);
        Assert.Single(fixture.Provider.Puts);
    }

    [Fact]
    public async Task 发布器_在线编辑拒绝内容未变基准过期与技能缺失()
    {
        var fixture = new Fixture(Zip(), "source.zip");
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(Version(10, 3, 2)));
        fixture.Versions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(Version(10, 3, 2)));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(Version(10, 3, 2)));

        var unchanged = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
                new AiSkillEditInput("旧描述", "旧正文", null), _ => { }, CancellationToken.None));
        Assert.Equal("内容未发生变化，未生成新版本", unchanged.Message);

        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(Version(12, 3, 3)));
        var stale = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
                new AiSkillEditInput("新描述", "新正文", null), _ => { }, CancellationToken.None));
        Assert.Equal("技能已被更新，请刷新后重试", stale.Message);

        fixture.Skills.GetForUpdateAsync(4, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(null));
        var missing = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.CreateVersionAsync(SkillOptions(), 4, 10,
                new AiSkillEditInput("新描述", "新正文", null), _ => { }, CancellationToken.None));
        Assert.Equal("技能不存在或已删除", missing.Message);
        Assert.Empty(fixture.Provider.Puts);
    }

    [Fact]
    public async Task 发布器_在线编辑唯一冲突与并发失败()
    {
        var fixture = new Fixture(Zip(), "source.zip");
        fixture.OssRepository.GetAsync(50, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 50, FileName = "source.zip", Service = "local"
            }));
        var baseVersion = Version(10, 3, 2);
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(false);
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        fixture.Versions.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException(
                "Duplicate entry '3-3' for key 'uk_sys_ai_skill_version_skill_no'")));

        var conflict = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
                new AiSkillEditInput("新描述", "新正文", null), _ => { }, CancellationToken.None));
        Assert.Equal("技能已被更新，请刷新后重试", conflict.Message);

        fixture.Versions.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
                new AiSkillEditInput("新描述", "新正文", null), _ => { }, CancellationToken.None));
    }

    [Fact]
    public async Task 发布器_回滚复制旧ZIP并写入默认备注与来源()
    {
        var targetZip = Zip("---\nname: data-report\ndescription: 更早描述\n---\n更早正文");
        var fixture = new Fixture(targetZip, "target.zip");
        fixture.OssRepository.GetAsync(48, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 48, FileName = "target.zip", Service = "local"
            }));
        var baseVersion = Version(10, 3, 2, "旧描述", "旧正文", 50);
        var target = Version(8, 3, 1, "更早描述", "更早正文", 48);
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(8, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(target));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        SysAiSkillVersion? added = null;
        fixture.Versions.When(repository => repository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                added = call.Arg<SysAiSkillVersion>();
                added.Id = 33;
            });
        fixture.SkillStore.CountActiveReferencesAsync(33, Arg.Any<CancellationToken>()).Returns(1);

        var result = await fixture.Publisher.RollbackAsync(SkillOptions(),
            new AiSkillRollbackInput(3, 10, 8, null), fixture.Capture, CancellationToken.None);

        Assert.NotNull(added);
        Assert.Equal(3, added!.VersionNo);
        Assert.Equal(AiSkillVersionSources.Rollback, added.Source);
        Assert.Equal("更早描述", added.Description);
        Assert.Equal("更早正文", added.SkillMd);
        Assert.Equal("回滚自 v1", added.Remark);
        Assert.Equal(AiSkillVersionSources.Rollback, result.Source);
        Assert.Equal("回滚自 v1", result.Remark);
        Assert.Equal(1, result.ActiveReferenceCount);
        Assert.NotEqual(DateTime.MinValue, result.CreateTime);
        var put = Assert.Single(fixture.Provider.Puts);
        Assert.Equal(targetZip, put.Bytes);
        Assert.StartsWith("ai-skill/", put.Key, StringComparison.Ordinal);
        await fixture.OssRepository.Received(1).AddAsync(
            Arg.Is<SysOss>(entity => entity.OriginalName == "data-report-v1.zip"
                && entity.FileName == put.Key),
            Arg.Any<CancellationToken>());
        await fixture.Catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
        Assert.Single(fixture.Compensations);
    }

    [Fact]
    public async Task 发布器_回滚目标校验与失败分支()
    {
        var fixture = new Fixture();
        var baseVersion = Version(10, 3, 2);
        var skill = Skill(3);
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(skill));
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));

        fixture.Versions.GetAsync(8, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(null));
        var missing = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.RollbackAsync(SkillOptions(),
                new AiSkillRollbackInput(3, 10, 8, null), _ => { }, CancellationToken.None));
        Assert.Equal("目标版本不存在或已删除", missing.Message);

        fixture.Versions.GetAsync(8, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(Version(8, 99, 1)));
        var wrongSkill = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.RollbackAsync(SkillOptions(),
                new AiSkillRollbackInput(3, 10, 8, null), _ => { }, CancellationToken.None));
        Assert.Equal("目标版本不属于该技能", wrongSkill.Message);

        fixture.Versions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        var latest = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.RollbackAsync(SkillOptions(),
                new AiSkillRollbackInput(3, 10, 10, null), _ => { }, CancellationToken.None));
        Assert.Equal("目标版本已是当前最新版本，无需回滚", latest.Message);

        var targetZip = Zip();
        fixture.Provider.SourceKey = "target.zip";
        fixture.Provider.SourceContent = targetZip;
        fixture.OssRepository.GetAsync(48, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 48, FileName = "target.zip", Service = "local"
            }));
        fixture.Versions.GetAsync(8, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(Version(8, 3, 1, "更早描述", "更早正文", 48)));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        fixture.Versions.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException(
                "Duplicate entry '3-3' for key 'uk_sys_ai_skill_version_skill_no'")));
        var conflict = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.RollbackAsync(SkillOptions(),
                new AiSkillRollbackInput(3, 10, 8, "自定义备注"), _ => { }, CancellationToken.None));
        Assert.Equal("技能已被更新，请刷新后重试", conflict.Message);

        fixture.Versions.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(false);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => fixture.Publisher.RollbackAsync(SkillOptions(),
                new AiSkillRollbackInput(3, 10, 8, "自定义备注"), _ => { }, CancellationToken.None));
    }

    [Fact]
    public async Task 引用守卫_空集合零查询无引用放行并透传计数()
    {
        var store = Substitute.For<IAiAgentSkillStore>();
        var guard = new AiSkillReferenceGuard(store);

        await guard.GuardActiveReferencesAsync([], "删除", CancellationToken.None);
        await store.DidNotReceiveWithAnyArgs().ListActiveReferencesBySkillVersionIdsAsync(default!, default);

        store.ListActiveReferencesBySkillVersionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([]));
        await guard.GuardActiveReferencesAsync([1, 2], "删除", CancellationToken.None);
        await store.Received(1).ListActiveReferencesBySkillVersionIdsAsync(
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.SequenceEqual(new long[] { 1, 2 })),
            Arg.Any<CancellationToken>());

        store.CountActiveReferencesAsync(7, Arg.Any<CancellationToken>()).Returns(3);
        Assert.Equal(3, await guard.CountActiveReferencesAsync(7, CancellationToken.None));
    }

    [Fact]
    public async Task 引用守卫_单引用与多条引用聚合预览文案()
    {
        var store = Substitute.For<IAiAgentSkillStore>();
        var guard = new AiSkillReferenceGuard(store);
        store.ListActiveReferencesBySkillVersionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>(
            [
                new(1, "助手A", "a", 11, 1, SysAiAgentVersion.Published, 5, 1),
            ]));
        var single = await Assert.ThrowsAsync<ServiceException>(
            () => guard.GuardActiveReferencesAsync([5], "停用", CancellationToken.None));
        Assert.Equal("技能已被 1 个智能体版本引用（助手A v1），不能停用；请先在对应智能体的编排配置中移除",
            single.Message);

        store.ListActiveReferencesBySkillVersionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>(
            [
                new(1, "助手A", "a", 11, 1, SysAiAgentVersion.Published, 5, 1),
                new(1, "助手A", "a", 12, 1, SysAiAgentVersion.Draft, 5, 1),
                new(2, "助手B", "b", 21, 2, SysAiAgentVersion.Published, 5, 1),
                new(3, "助手C", "c", 31, 3, SysAiAgentVersion.Published, 5, 1),
                new(4, "助手D", "d", 41, 4, SysAiAgentVersion.Published, 5, 1),
            ]));
        var many = await Assert.ThrowsAsync<ServiceException>(
            () => guard.GuardActiveReferencesAsync([5], "删除", CancellationToken.None));
        Assert.Equal(
            "技能已被 5 个智能体版本引用（助手A v1、助手B v2、助手C v3 等），不能删除；请先在对应智能体的编排配置中移除",
            many.Message);
    }

    [Fact]
    public void 发布Handler仅依赖选项与版本发布器()
    {
        Type[] handlers =
        [
            typeof(SysAiSkillHandlers.UploadHandler),
            typeof(SysAiSkillHandlers.CreateVersionHandler),
            typeof(SysAiSkillHandlers.RollbackHandler),
        ];
        Type[] expected = [typeof(IOptionsMonitor<AiOptions>), typeof(AiSkillVersionPublisher)];
        var nullability = new NullabilityInfoContext();

        foreach (var handler in handlers)
        {
            var constructor = Assert.Single(handler.GetConstructors());
            var parameters = constructor.GetParameters();
            Assert.Equal(expected, parameters.Select(parameter => parameter.ParameterType));
            foreach (var parameter in parameters)
            {
                Assert.False(parameter.HasDefaultValue);
                Assert.Equal(NullabilityState.NotNull, nullability.Create(parameter).ReadState);
            }
        }

        Assert.Equal(typeof(AiSkillReferenceGuard),
            typeof(SysAiSkillHandlers.SetStatusHandler).GetConstructors().Single()
                .GetParameters()[2].ParameterType);
        Assert.Equal(typeof(AiSkillReferenceGuard),
            typeof(SysAiSkillHandlers.DeleteSkillHandler).GetConstructors().Single()
                .GetParameters()[2].ParameterType);
        Assert.Equal(typeof(AiSkillReferenceGuard),
            typeof(SysAiSkillHandlers.DeleteVersionHandler).GetConstructors().Single()
                .GetParameters()[2].ParameterType);
        Assert.Equal(typeof(AiSkillReferenceGuard),
            typeof(AiSkillStorageRecycler).GetConstructors().Single()
                .GetParameters()[3].ParameterType);
    }

    [Fact]
    public async Task 功能关闭时三个发布Handler拒绝且不触达发布器()
    {
        var fixture = new Fixture();
        var options = AiMonitor(enabled: false);
        var upload = new SysAiSkillHandlers.UploadHandler(options, fixture.Publisher);
        var create = new SysAiSkillHandlers.CreateVersionHandler(options, fixture.Publisher);
        var rollback = new SysAiSkillHandlers.RollbackHandler(options, fixture.Publisher);

        var uploadError = await Assert.ThrowsAsync<ServiceException>(
            () => upload.Handle(new UploadAiSkillCommand("SKILL.md", "application/zip", Zip(), null), default).AsTask());
        var createError = await Assert.ThrowsAsync<ServiceException>(
            () => create.Handle(new CreateAiSkillVersionCommand(3, 10, "描述", "正文", null), default).AsTask());
        var rollbackError = await Assert.ThrowsAsync<ServiceException>(
            () => rollback.Handle(new RollbackAiSkillCommand(3, 10, 8, null), default).AsTask());

        Assert.Equal("技能功能未启用", uploadError.Message);
        Assert.Equal("技能功能未启用", createError.Message);
        Assert.Equal("技能功能未启用", rollbackError.Message);
        await fixture.Skills.DidNotReceiveWithAnyArgs().GetByNameAsync(default!, default, default);
        await fixture.Skills.DidNotReceiveWithAnyArgs().GetForUpdateAsync(default, default);
        await fixture.Versions.DidNotReceiveWithAnyArgs().GetForUpdateAsync(default, default);
        Assert.Empty(fixture.Provider.Puts);
    }

    [Fact]
    public async Task 依赖注入_技能组件为Scoped且全部Handler可解析()
    {
        var services = new ServiceCollection();
        services.AddRequiredPorts();
        services.AddSingleton(AiMonitor());
        services.AddSingleton(RetentionMonitor());
        services.AddMudAdminApplication();
        using var provider = ApplicationDiTestHost.BuildProvider(services);

        Assert.Equal(ServiceLifetime.Scoped,
            services.Single(descriptor => descriptor.ServiceType == typeof(AiSkillPackageStore)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped,
            services.Single(descriptor => descriptor.ServiceType == typeof(AiSkillReferenceGuard)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped,
            services.Single(descriptor => descriptor.ServiceType == typeof(AiSkillVersionPublisher)).Lifetime);

        using var scope = provider.CreateScope();
        var packageStore = scope.ServiceProvider.GetRequiredService<AiSkillPackageStore>();
        Assert.Same(packageStore, scope.ServiceProvider.GetRequiredService<AiSkillPackageStore>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AiSkillReferenceGuard>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AiSkillVersionPublisher>());
        using (var other = provider.CreateScope())
        {
            Assert.NotSame(packageStore, other.ServiceProvider.GetRequiredService<AiSkillPackageStore>());
        }

        Assert.NotNull(ActivatorUtilities.CreateInstance<SysAiSkillHandlers.UploadHandler>(scope.ServiceProvider));
        Assert.NotNull(ActivatorUtilities.CreateInstance<SysAiSkillHandlers.CreateVersionHandler>(scope.ServiceProvider));
        Assert.NotNull(ActivatorUtilities.CreateInstance<SysAiSkillHandlers.RollbackHandler>(scope.ServiceProvider));
        Assert.NotNull(ActivatorUtilities.CreateInstance<SysAiSkillHandlers.SetStatusHandler>(scope.ServiceProvider));
        Assert.NotNull(ActivatorUtilities.CreateInstance<SysAiSkillHandlers.DeleteSkillHandler>(scope.ServiceProvider));
        Assert.NotNull(ActivatorUtilities.CreateInstance<SysAiSkillHandlers.DeleteVersionHandler>(scope.ServiceProvider));
        Assert.NotNull(ActivatorUtilities.CreateInstance<AiSkillStorageRecycler>(scope.ServiceProvider));

        var skill = Skill(3);
        var version = Version(8, 3, 2, "描述", "正文");
        var detail = SysAiSkillHandlers.ToVersionDetail(skill, version, isLatest: true, activeReferenceCount: 2);
        Assert.Equal(8, detail.Id);
        Assert.Equal("data-report", detail.SkillName);
        Assert.True(detail.IsLatest);
        Assert.Equal(2, detail.ActiveReferenceCount);
        Assert.NotNull(detail.Metadata);
        Assert.Empty(detail.Metadata!.Tags);
    }

    private const string MetaSkillMd =
        "---\nname: data-report\ndescription: 数据报表技能\nversion: 1.0.0\ntags: [报表, 数据]\n" +
        "priority: 10\nbound_tools: [\"business:query_contract\"]\n---\n# 报表技能\n正文内容";

    private static AiSkillMetadata Meta() => new()
    {
        Version = "1.0.0",
        Tags = ["报表", "数据"],
        Priority = 10,
        BoundTools = ["business:query_contract"]
    };

    private static AiToolDescriptor Tool(string key)
        => new(key, key, "测试工具", "test", key, true);

    private static void EnableTool(AiSkillDependencyValidatorDouble dependencies, params string[] keys)
        => dependencies.ToolCatalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolDescriptor>>(keys.Select(Tool).ToArray()));

    [Fact]
    public async Task 发布器_上传含元数据的技能随快照落库并在详情回显()
    {
        var fixture = new Fixture();
        EnableTool(fixture.Dependencies, "business:query_contract");
        fixture.Skills.GetByNameAsync("data-report", true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(null));
        fixture.Skills.When(repository => repository.AddAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()))
            .Do(call => call.Arg<SysAiSkill>().Id = 500);
        fixture.Versions.GetNextVersionNoAsync(500, Arg.Any<CancellationToken>()).Returns(1);
        SysAiSkillVersion? added = null;
        fixture.Versions.When(repository => repository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                added = call.Arg<SysAiSkillVersion>();
                added.Id = 33;
            });

        var result = await fixture.Publisher.UploadAsync(SkillOptions(), Zip(MetaSkillMd), null,
            fixture.Capture, CancellationToken.None);

        Assert.True(result.Created);
        Assert.Equal(33, result.VersionId);
        Assert.NotNull(added);
        var metadata = added!.GetMetadata();
        Assert.Equal("1.0.0", metadata.Version);
        Assert.Equal(["报表", "数据"], metadata.Tags);
        Assert.Equal(10, metadata.Priority);
        Assert.Equal(["business:query_contract"], metadata.BoundTools);
    }

    [Fact]
    public async Task 发布器_上传声明不存在工具的技能被拒绝且不触达仓储与存储()
    {
        var fixture = new Fixture();

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.UploadAsync(SkillOptions(), Zip(MetaSkillMd), null,
                fixture.Capture, CancellationToken.None));

        Assert.Contains("技能声明的工具不存在：business:query_contract", exception.Message, StringComparison.Ordinal);
        await fixture.Skills.DidNotReceiveWithAnyArgs().GetByNameAsync(default!, default, default);
        Assert.Empty(fixture.Provider.Puts);
    }

    [Fact]
    public async Task 发布器_在线编辑未传元数据时继承基准版本声明()
    {
        var fixture = new Fixture(Zip(MetaSkillMd), "source.zip");
        EnableTool(fixture.Dependencies, "business:query_contract");
        fixture.OssRepository.GetAsync(50, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 50, FileName = "source.zip", Service = "local"
            }));
        var metadataJson = Meta().Serialize();
        var baseVersion = Version(10, 3, 2, "旧描述", "旧正文", 50, metadataJson: metadataJson);
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        SysAiSkillVersion? added = null;
        fixture.Versions.When(repository => repository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                added = call.Arg<SysAiSkillVersion>();
                added.Id = 33;
            });
        fixture.SkillStore.CountActiveReferencesAsync(33, Arg.Any<CancellationToken>()).Returns(0);

        var result = await fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
            new AiSkillEditInput("新描述", "新正文", null), fixture.Capture, CancellationToken.None);

        Assert.NotNull(added);
        Assert.Equal(metadataJson, added!.MetadataJson);
        Assert.Equal(["business:query_contract"], added.GetMetadata().BoundTools);
        Assert.Equal(["business:query_contract"], result.Metadata?.BoundTools);
    }

    [Fact]
    public async Task 发布器_在线编辑以新入参元数据重建frontmatter()
    {
        var fixture = new Fixture(Zip(MetaSkillMd), "source.zip");
        fixture.OssRepository.GetAsync(50, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 50, FileName = "source.zip", Service = "local"
            }));
        var baseVersion = Version(10, 3, 2, "旧描述", "旧正文", 50, metadataJson: Meta().Serialize());
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        SysAiSkillVersion? added = null;
        fixture.Versions.When(repository => repository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                added = call.Arg<SysAiSkillVersion>();
                added.Id = 33;
            });
        fixture.SkillStore.CountActiveReferencesAsync(33, Arg.Any<CancellationToken>()).Returns(0);

        var replacement = new AiSkillMetadata { Tags = ["新标签"], Priority = 3 };
        var result = await fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
            new AiSkillEditInput("新描述", "新正文", null, replacement), fixture.Capture, CancellationToken.None);

        Assert.NotNull(added);
        Assert.Equal(["新标签"], added!.GetMetadata().Tags);
        Assert.Equal(3, added.GetMetadata().Priority);
        var rebuilt = await AiSkillZipValidator.ValidateAsync(
            new MemoryStream(fixture.Provider.Puts.Single().Bytes, writable: false),
            fixture.Provider.Puts.Single().Bytes.LongLength, SkillOptions());
        Assert.Equal(["新标签"], rebuilt.Model.Metadata.Tags);
        Assert.Equal(["新标签"], result.Metadata?.Tags);
    }

    [Fact]
    public async Task 发布器_内容与元数据均未变化时拒绝生成新版本()
    {
        var fixture = new Fixture(Zip(MetaSkillMd), "source.zip");
        var metadataJson = Meta().Serialize();
        var baseVersion = Version(10, 3, 2, "旧描述", "旧正文", 50, metadataJson: metadataJson);
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.CreateVersionAsync(SkillOptions(), 3, 10,
                new AiSkillEditInput("旧描述", "旧正文", null, Meta()), _ => { }, CancellationToken.None));

        Assert.Equal("内容未发生变化，未生成新版本", exception.Message);
        Assert.Empty(fixture.Provider.Puts);
    }

    [Fact]
    public async Task 发布器_回滚复制目标版本元数据并复核依赖()
    {
        var targetZip = Zip(MetaSkillMd);
        var fixture = new Fixture(targetZip, "target.zip");
        EnableTool(fixture.Dependencies, "business:query_contract");
        fixture.OssRepository.GetAsync(48, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 48, FileName = "target.zip", Service = "local"
            }));
        var metadataJson = Meta().Serialize();
        var baseVersion = Version(10, 3, 2, "旧描述", "旧正文", 50);
        var target = Version(8, 3, 1, "更早描述", "更早正文", 48, metadataJson: metadataJson);
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Skills.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(8, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(target));
        fixture.Versions.GetNextVersionNoAsync(3, Arg.Any<CancellationToken>()).Returns(3);
        SysAiSkillVersion? added = null;
        fixture.Versions.When(repository => repository.AddAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                added = call.Arg<SysAiSkillVersion>();
                added.Id = 33;
            });
        fixture.SkillStore.CountActiveReferencesAsync(33, Arg.Any<CancellationToken>()).Returns(0);

        var result = await fixture.Publisher.RollbackAsync(SkillOptions(),
            new AiSkillRollbackInput(3, 10, 8, null), fixture.Capture, CancellationToken.None);

        Assert.NotNull(added);
        Assert.Equal(metadataJson, added!.MetadataJson);
        Assert.Equal(["business:query_contract"], result.Metadata?.BoundTools);
    }

    [Fact]
    public async Task 发布器_回滚时工具依赖已失效则拒绝且不写存储()
    {
        var targetZip = Zip(MetaSkillMd);
        var fixture = new Fixture(targetZip, "target.zip");
        fixture.OssRepository.GetAsync(48, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysOss?>(new SysOss
            {
                OssId = 48, FileName = "target.zip", Service = "local"
            }));
        var baseVersion = Version(10, 3, 2, "旧描述", "旧正文", 50);
        var target = Version(8, 3, 1, "更早描述", "更早正文", 48, metadataJson: Meta().Serialize());
        fixture.Skills.GetForUpdateAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(Skill(3)));
        fixture.Versions.GetForUpdateAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(baseVersion));
        fixture.Versions.GetAsync(8, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(target));

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => fixture.Publisher.RollbackAsync(SkillOptions(),
                new AiSkillRollbackInput(3, 10, 8, null), _ => { }, CancellationToken.None));

        Assert.Contains("技能声明的工具不存在：business:query_contract", exception.Message, StringComparison.Ordinal);
        Assert.Empty(fixture.Provider.Puts);
        await fixture.Versions.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }
}
