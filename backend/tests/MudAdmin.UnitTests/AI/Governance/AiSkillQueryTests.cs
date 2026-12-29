using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

using MudAdmin.Application.AI.Ports;
namespace MudAdmin.UnitTests.AI.Governance;

/// <summary>技能读模型：已绑定版本解析状态矩阵、引用影响面映射与版本历史标记。</summary>
public sealed class AiSkillQueryTests
{
    private const string Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static SysAiSkill Skill(long id, string name, string status = SystemConstants.Normal,
        string delFlag = "0")
        => new() { Id = id, Name = name, Status = status, DelFlag = delFlag };

    private static SysAiSkillVersion Version(long id, long skillId, int versionNo, string delFlag = "0")
    {
        var version = SysAiSkillVersion.Create(skillId, versionNo, $"描述{versionNo}", $"正文{versionNo}", null,
            id, Sha, 10, null, AiSkillVersionSources.Upload);
        version.Id = id;
        version.DelFlag = delFlag;
        return version;
    }

    [Fact]
    public async Task 绑定解析区分最新待升级停用已删除与缺失()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        var v1 = Version(101, 10, 1);
        var v2 = Version(102, 10, 2);
        var v3 = Version(103, 20, 1);
        var v4 = Version(104, 10, 3, delFlag: "1");
        versionRepository.GetByIdsIncludingDeletedAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>([v1, v2, v3, v4]));
        skillRepository.GetByIdsIncludingDeletedAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkill>>(
            [
                Skill(10, "data-report"),
                Skill(20, "disabled-skill", SystemConstants.Disable)
            ]));
        versionRepository.GetLatestAsync(10, Arg.Any<CancellationToken>()).Returns(v2);
        versionRepository.GetLatestAsync(20, Arg.Any<CancellationToken>()).Returns(v3);
        var handler = new GetSysAiSkillBindInfoQueryHandler(skillRepository, versionRepository);

        var result = await handler.Handle(new GetAiSkillBindInfoQuery([101, 102, 103, 104, 105, 101, 0, -1]),
            CancellationToken.None);

        Assert.Equal([101L, 102L, 103L, 104L, 105L], result.Select(item => item.VersionId));

        var outdated = result[0];
        Assert.Equal(("data-report", 1, 102L, 2, "0", false),
            (outdated.SkillName, outdated.VersionNo, outdated.LatestVersionId, outdated.LatestVersionNo,
                outdated.SkillStatus, outdated.Deleted));

        var latest = result[1];
        Assert.Equal((102L, 2, 102L, 2, false),
            (latest.VersionId, latest.VersionNo, latest.LatestVersionId, latest.LatestVersionNo, latest.Deleted));

        var disabled = result[2];
        Assert.Equal(("disabled-skill", 1, 103L, 1, SystemConstants.Disable, false),
            (disabled.SkillName, disabled.VersionNo, disabled.LatestVersionId, disabled.LatestVersionNo,
                disabled.SkillStatus, disabled.Deleted));

        var deleted = result[3];
        Assert.Equal(("data-report", 3, 102L, 2, "0", true),
            (deleted.SkillName, deleted.VersionNo, deleted.LatestVersionId, deleted.LatestVersionNo,
                deleted.SkillStatus, deleted.Deleted));

        var missing = result[4];
        Assert.Equal((105L, 0L, string.Empty, 0, string.Empty, string.Empty, true),
            (missing.VersionId, missing.SkillId, missing.SkillName, missing.VersionNo, missing.SkillStatus,
                missing.Description, missing.Deleted));
        Assert.Null(missing.LatestVersionId);
        Assert.Null(missing.LatestVersionNo);
    }

    [Fact]
    public async Task 绑定解析遇到已删除技能时标记为已删除()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        versionRepository.GetByIdsIncludingDeletedAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>([Version(201, 30, 1)]));
        skillRepository.GetByIdsIncludingDeletedAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkill>>(
                [Skill(30, "gone-skill", delFlag: "1")]));
        var handler = new GetSysAiSkillBindInfoQueryHandler(skillRepository, versionRepository);

        var result = await handler.Handle(new GetAiSkillBindInfoQuery([201]), CancellationToken.None);

        var item = Assert.Single(result);
        Assert.True(item.Deleted);
        Assert.Equal("gone-skill", item.SkillName);
        Assert.Null(item.LatestVersionId);
        Assert.Null(item.LatestVersionNo);
    }

    [Fact]
    public async Task 绑定解析空输入不访问仓储()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        var handler = new GetSysAiSkillBindInfoQueryHandler(skillRepository, versionRepository);

        var result = await handler.Handle(new GetAiSkillBindInfoQuery([0, -3]), CancellationToken.None);

        Assert.Empty(result);
        await versionRepository.DidNotReceiveWithAnyArgs().GetByIdsIncludingDeletedAsync(default!, default);
        await skillRepository.DidNotReceiveWithAnyArgs().GetByIdsIncludingDeletedAsync(default!, default);
    }

    [Fact]
    public async Task 引用影响面包含技能版本号与智能体版本状态()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillRepository.GetAsync(10, Arg.Any<CancellationToken>()).Returns(Skill(10, "data-report"));
        versionRepository.ListBySkillIdAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>([Version(102, 10, 2), Version(101, 10, 1)]));
        skillStore.ListReferencesBySkillVersionIdsAsync(
                Arg.Is<IReadOnlyCollection<long>>(ids => ids.OrderBy(id => id).SequenceEqual(new long[] { 101, 102 })),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>(
            [
                new AiSkillReferenceItem(1, "报表助手", "report-agent", 11, 2, SysAiAgentVersion.Published, 101, 1),
                new AiSkillReferenceItem(1, "报表助手", "report-agent", 12, 3, SysAiAgentVersion.Archived, 102, 2)
            ]));
        var handler = new GetSysAiSkillReferencesQueryHandler(skillRepository, versionRepository, skillStore);

        var result = await handler.Handle(new GetAiSkillReferencesQuery(10), CancellationToken.None);

        Assert.Equal(2, result.Count);
        Assert.Equal(new AiSkillReferenceVo(1, "报表助手", "report-agent", 11, 2, SysAiAgentVersion.Published, 101, 1),
            result[0]);
        Assert.Equal(new AiSkillReferenceVo(1, "报表助手", "report-agent", 12, 3, SysAiAgentVersion.Archived, 102, 2),
            result[1]);
        await skillStore.DidNotReceiveWithAnyArgs().ListActiveReferencesBySkillVersionIdsAsync(default!, default);
    }

    [Fact]
    public async Task 引用影响面技能不存在时抛出业务异常()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillRepository.GetAsync(404, Arg.Any<CancellationToken>()).Returns((SysAiSkill?)null);
        var handler = new GetSysAiSkillReferencesQueryHandler(skillRepository, versionRepository, skillStore);

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new GetAiSkillReferencesQuery(404), CancellationToken.None).AsTask());

        Assert.Contains("技能不存在", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 版本历史首个版本标记为最新并统计活动引用数()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillRepository.GetAsync(10, Arg.Any<CancellationToken>()).Returns(Skill(10, "data-report"));
        versionRepository.ListBySkillIdAsync(10, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>([Version(102, 10, 2), Version(101, 10, 1)]));
        skillStore.ListActiveReferencesBySkillVersionIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiSkillReferenceItem>>(
            [
                new AiSkillReferenceItem(1, "报表助手", "report-agent", 11, 2, SysAiAgentVersion.Draft, 101, 1)
            ]));
        var handler = new GetSysAiSkillVersionsQueryHandler(skillRepository, versionRepository, skillStore);

        var result = await handler.Handle(new GetAiSkillVersionsQuery(10), CancellationToken.None);

        Assert.Equal([102L, 101L], result.Select(item => item.Id));
        Assert.True(result[0].IsLatest);
        Assert.Equal(0, result[0].ActiveReferenceCount);
        Assert.False(result[1].IsLatest);
        Assert.Equal(1, result[1].ActiveReferenceCount);
    }

    [Fact]
    public async Task 版本历史技能不存在时抛出业务异常()
    {
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        var skillStore = Substitute.For<IAiAgentSkillStore>();
        skillRepository.GetAsync(404, Arg.Any<CancellationToken>()).Returns((SysAiSkill?)null);
        var handler = new GetSysAiSkillVersionsQueryHandler(skillRepository, versionRepository, skillStore);

        await Assert.ThrowsAsync<ServiceException>(() =>
            handler.Handle(new GetAiSkillVersionsQuery(404), CancellationToken.None).AsTask());
    }
}
