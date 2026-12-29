using System.IO.Compression;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.UnitTests.Testing.TestDoubles;

using MudAdmin.SharedKernel.Domain;
using NSubstitute;

using MudAdmin.Application.AI.Ports;
namespace MudAdmin.UnitTests.AI.Governance;

/// <summary>技能启停 / 删除 / 历史版本删除 / 上传功能开关用例（资产状态口径、活动引用保护、逻辑删除）。</summary>
public sealed class SysAiSkillCommandTests
{
    private const string SkillMd =
        "---\nname: demo-skill\ndescription: 演示技能\n---\n# 标题\n正文";

    private static SysAiSkill CreateSkill(long id = 1, string status = "0", string? name = null)
        => new() { Id = id, Name = name ?? $"skill-{id}", Status = status };

    private static SysAiSkillVersion CreateVersion(long id, long skillId, int versionNo)
    {
        var version = SysAiSkillVersion.Create(skillId, versionNo, "描述", "正文", null, id + 100,
            new string('0', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Upload);
        version.Id = id;
        return version;
    }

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

    private static IOptionsMonitor<AiOptions> EnabledOptions(bool enabled = true)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions { Skill = new AiSkillOptions { Enabled = enabled } });
        return monitor;
    }

    private static IAiAgentSkillStore NoActiveReferences()
    {
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListActiveReferencesBySkillVersionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>([]));
        return skillStore;
    }

    private static IEnumerable<SysAiSkillVersion> Versions(long skillId, params long[] ids)
        => ids.Select((id, index) => CreateVersion(id, skillId, index + 1));

    private static SysAiSkillHandlers.SetStatusHandler StatusHandler(ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository, IAiAgentSkillStore skillStore,
        IOptionsMonitor<AiOptions>? options = null)
        => new(skillRepository, versionRepository, new AiSkillReferenceGuard(skillStore),
            options ?? EnabledOptions(), Substitute.For<IAiSkillCatalog>(),
            NullLogger<SysAiSkillHandlers.SetStatusHandler>.Instance);

    private static AiSkillVersionPublisher CreatePublisher()
    {
        var packageStore = new AiSkillPackageStore(
            Substitute.For<IOssProviderResolver>(),
            Substitute.For<ISysOssRepository>(),
            Substitute.For<ICurrentUser>(),
            Options.Create(new OssOptions()),
            TimeProvider.System,
            NullLogger<AiSkillPackageStore>.Instance);
        var dependencies = new AiSkillDependencyValidatorDouble();
        return new AiSkillVersionPublisher(
            Substitute.For<ISysAiSkillRepository>(),
            Substitute.For<ISysAiSkillVersionRepository>(),
            packageStore,
            Substitute.For<IAiSkillCatalog>(),
            new AiSkillReferenceGuard(Substitute.For<IAiAgentSkillStore>()),
            dependencies.Validator,
            TimeProvider.System);
    }

    [Fact]
    public async Task 非法状态直接拒绝且不读取数据()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var handler = StatusHandler(skillRepository, Substitute.For<ISysAiSkillVersionRepository>(),
            NoActiveReferences());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new SetAiSkillStatusCommand([1], "deleted"), default).AsTask());

        Assert.Contains("只能是启用或停用", exception.Message, StringComparison.Ordinal);
        await skillRepository.DidNotReceiveWithAnyArgs().GetForUpdateAsync(default, default);
    }

    [Fact]
    public async Task 启停写库失败时抛并发冲突()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(CreateSkill()));
        skillRepository.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(false);
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.ListBySkillIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>([]));

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => StatusHandler(skillRepository,
                versionRepository, NoActiveReferences())
            .Handle(new SetAiSkillStatusCommand([1], "1"), default).AsTask());
    }

    [Fact]
    public async Task 功能未启用时拒绝上传()
    {
        var handler = new SysAiSkillHandlers.UploadHandler(EnabledOptions(enabled: false), CreatePublisher());

        var exception = await Assert.ThrowsAsync<ServiceException>(() => handler.Handle(
            new UploadAiSkillCommand("skill.zip", "application/zip", Zip(), null), default).AsTask());

        Assert.Contains("未启用", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 被智能体引用的技能禁止删除且不写库()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(CreateSkill(7)));
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.ListBySkillIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>(Versions(7, 11).ToList()));
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListActiveReferencesBySkillVersionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>
            ([new(9, "客服助手", "agent", 21, 3, SysAiAgentVersion.Published, 11, 1)]));
        var handler = new SysAiSkillHandlers.DeleteSkillHandler(skillRepository, versionRepository,
            new AiSkillReferenceGuard(skillStore), EnabledOptions(), TimeProvider.System,
            Substitute.For<IAiSkillCatalog>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiSkillCommand([7]), default).AsTask());

        Assert.Contains("已被 1 个智能体版本引用", exception.Message, StringComparison.Ordinal);
        Assert.Contains("客服助手", exception.Message, StringComparison.Ordinal);
        await skillRepository.DidNotReceiveWithAnyArgs().SoftDeleteAsync(
            Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无引用时按ID去重删除技能并级联版本()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(CreateSkill(7)));
        skillRepository.SoftDeleteAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>())
            .Returns(1);
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.ListBySkillIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>(Versions(7, 11, 12).ToList()));
        var catalog = Substitute.For<IAiSkillCatalog>();
        var handler = new SysAiSkillHandlers.DeleteSkillHandler(skillRepository, versionRepository,
            new AiSkillReferenceGuard(NoActiveReferences()), EnabledOptions(), TimeProvider.System, catalog);

        await handler.Handle(new DeleteAiSkillCommand([7, 7]), default);

        await skillRepository.Received(1).SoftDeleteAsync(
            Arg.Is<SysAiSkill>(entity => entity.Id == 7 && entity.DelFlag == "1"
                && entity.DeleteTime.HasValue),
            Arg.Any<CancellationToken>());
        await skillRepository.Received(1).SoftDeleteVersionsAsync(7,
            Arg.Is<DateTime>(time => time == DateTime.UnixEpoch || time.Year >= 2000),
            Arg.Any<CancellationToken>());
        await catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 技能停用命中活动引用被拒且不写库()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(CreateSkill(1, name: "shared")));
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.ListBySkillIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>(Versions(1, 11, 12).ToList()));
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListActiveReferencesBySkillVersionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>
            ([new(9, "客服助手", "agent", 21, 1, SysAiAgentVersion.Draft, 12, 2)]));
        var handler = StatusHandler(skillRepository, versionRepository, skillStore);

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new SetAiSkillStatusCommand([1], "1"), default).AsTask());

        Assert.Contains("已被 1 个智能体版本引用", exception.Message, StringComparison.Ordinal);
        await skillRepository.DidNotReceiveWithAnyArgs().UpdateAsync(
            Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 技能停用无引用时写入停用状态并失效目录()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(CreateSkill(1)));
        skillRepository.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.ListBySkillIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>(Versions(1, 11).ToList()));
        var catalog = Substitute.For<IAiSkillCatalog>();
        var handler = new SysAiSkillHandlers.SetStatusHandler(skillRepository, versionRepository,
            new AiSkillReferenceGuard(NoActiveReferences()), EnabledOptions(), catalog,
            NullLogger<SysAiSkillHandlers.SetStatusHandler>.Instance);

        await handler.Handle(new SetAiSkillStatusCommand([1], "1"), default);

        await skillRepository.Received(1).UpdateAsync(
            Arg.Is<SysAiSkill>(entity => entity.Id == 1 && entity.Status == "1"),
            Arg.Any<CancellationToken>());
        await catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 启用被引用技能仍放行且不查引用()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(CreateSkill(1, status: "1", name: "shared")));
        skillRepository.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        var skillStore = NoActiveReferences();
        var handler = StatusHandler(skillRepository, Substitute.For<ISysAiSkillVersionRepository>(), skillStore);

        await handler.Handle(new SetAiSkillStatusCommand([1], "0"), default);

        await skillStore.DidNotReceive().ListActiveReferencesBySkillVersionIdsAsync(
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        await skillRepository.Received(1).UpdateAsync(
            Arg.Is<SysAiSkill>(entity => entity.Id == 1 && entity.Status == "0"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 启用技能时对本轮启用集合做冲突检测并告警()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetForUpdateAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkill?>(CreateSkill(1, status: "1", name: "报表A")));
        skillRepository.UpdateAsync(Arg.Any<SysAiSkill>(), Arg.Any<CancellationToken>()).Returns(true);
        var catalog = Substitute.For<IAiSkillCatalog>();
        catalog.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiPublishedSkill>>(new List<AiPublishedSkill>
            {
                new(201, 1, "报表A", 1, "描述A", "正文", [],
                    Metadata: new AiSkillMetadata { Tags = ["报表", "数据"], Intents = ["生成报告"] }),
                new(202, 2, "报表B", 1, "描述B", "正文", [],
                    Metadata: new AiSkillMetadata { Tags = ["报表", "数据", "导出"], Intents = ["生成报告"] })
            }));
        var logger = new CapturingLogger();
        var handler = new SysAiSkillHandlers.SetStatusHandler(skillRepository,
            Substitute.For<ISysAiSkillVersionRepository>(), new AiSkillReferenceGuard(NoActiveReferences()),
            EnabledOptions(), catalog, logger);

        await handler.Handle(new SetAiSkillStatusCommand([1], "0"), default);

        await catalog.Received(1).ListEnabledAsync(Arg.Any<CancellationToken>());
        Assert.Contains(logger.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("报表A", StringComparison.Ordinal));
    }

    /// <summary>捕获日志的最小实现：记录级别与消息，用于断言诊断口径。</summary>
    private sealed class CapturingLogger : ILogger<SysAiSkillHandlers.SetStatusHandler>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task 最新版本禁止删除()
    {
        var skill = CreateSkill(3, name: "report");
        var latest = CreateVersion(12, 3, 2);
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetAsync(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiSkill?>(skill));
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetForUpdateAsync(12, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(latest));
        versionRepository.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(latest));
        var handler = new SysAiSkillHandlers.DeleteVersionHandler(skillRepository, versionRepository,
            new AiSkillReferenceGuard(NoActiveReferences()), EnabledOptions(), TimeProvider.System,
            Substitute.For<IAiSkillCatalog>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiSkillVersionCommand([12]), default).AsTask());

        Assert.Contains("最新版本，不可删除", exception.Message, StringComparison.Ordinal);
        await versionRepository.DidNotReceiveWithAnyArgs().SoftDeleteAsync(
            Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 历史版本无活动引用时可删除并进入回收()
    {
        var skill = CreateSkill(3, name: "report");
        var old = CreateVersion(11, 3, 1);
        var latest = CreateVersion(12, 3, 2);
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetAsync(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiSkill?>(skill));
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetForUpdateAsync(11, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(old));
        versionRepository.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(latest));
        versionRepository.SoftDeleteAsync(Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>())
            .Returns(1);
        var catalog = Substitute.For<IAiSkillCatalog>();
        var handler = new SysAiSkillHandlers.DeleteVersionHandler(skillRepository, versionRepository,
            new AiSkillReferenceGuard(NoActiveReferences()), EnabledOptions(), TimeProvider.System, catalog);

        await handler.Handle(new DeleteAiSkillVersionCommand([11]), default);

        await versionRepository.Received(1).SoftDeleteAsync(
            Arg.Is<SysAiSkillVersion>(entity => entity.Id == 11 && entity.DelFlag == "1"
                && entity.DeleteTime.HasValue),
            Arg.Any<CancellationToken>());
        await catalog.Received(1).InvalidateAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 历史版本被活动引用时禁止删除()
    {
        var skill = CreateSkill(3, name: "report");
        var old = CreateVersion(11, 3, 1);
        var latest = CreateVersion(12, 3, 2);
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        skillRepository.GetAsync(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SysAiSkill?>(skill));
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetForUpdateAsync(11, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(old));
        versionRepository.GetLatestAsync(3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiSkillVersion?>(latest));
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillStore.ListActiveReferencesBySkillVersionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>
            ([new(9, "客服助手", "agent", 21, 2, SysAiAgentVersion.Published, 11, 1)]));
        var handler = new SysAiSkillHandlers.DeleteVersionHandler(skillRepository, versionRepository,
            new AiSkillReferenceGuard(skillStore), EnabledOptions(), TimeProvider.System,
            Substitute.For<IAiSkillCatalog>());

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new DeleteAiSkillVersionCommand([11]), default).AsTask());

        Assert.Contains("不能删除", exception.Message, StringComparison.Ordinal);
        await versionRepository.DidNotReceiveWithAnyArgs().SoftDeleteAsync(
            Arg.Any<SysAiSkillVersion>(), Arg.Any<CancellationToken>());
    }
}
