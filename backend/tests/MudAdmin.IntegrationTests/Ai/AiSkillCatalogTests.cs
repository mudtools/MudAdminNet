using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

using NSubstitute;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 运行时技能目录按版本行 ID 分片缓存（避免每轮对话把全量正文拉进内存），
/// 写操作统一按前缀失效。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiSkillCatalogTests
{
    private static SysAiSkill Skill(long id, string status = SystemConstants.Normal)
        => new() { Id = id, Name = $"skill-{id}", Status = status };

    private static SysAiSkillVersion Version(long id, long skillId, int versionNo = 1)
    {
        var version = SysAiSkillVersion.Create(skillId, versionNo, "描述", "正文", null, id,
            new string('a', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Upload);
        version.Id = id;
        return version;
    }

    private static (AiSkillCatalog Catalog, ISysAiSkillVersionRepository VersionRepository,
        ISysAiSkillRepository SkillRepository) Create(ICacheStore cache)
    {
        var versionRepository = Substitute.For<ISysAiSkillVersionRepository>();
        var skillRepository = Substitute.For<ISysAiSkillRepository>();
        return (new AiSkillCatalog(versionRepository, skillRepository, cache),
            versionRepository, skillRepository);
    }

    [Fact]
    public async Task 按ID读取只回源缺失项并在第二次命中缓存()
    {
        var cache = Substitute.For<ICacheStore>();
        var store = new Dictionary<string, AiPublishedSkill>(StringComparer.Ordinal);
        cache.GetAsync<AiPublishedSkill>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(
                store.TryGetValue(call.ArgAt<string>(0), out var value) ? value : null));
        cache.SetAsync(Arg.Any<string>(), Arg.Any<AiPublishedSkill>(), Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                store[call.ArgAt<string>(0)] = call.ArgAt<AiPublishedSkill>(1);
                return Task.CompletedTask;
            });
        var (catalog, versionRepository, skillRepository) = Create(cache);
        versionRepository.ListEnabledByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<SysAiSkillVersion>>(call
                .Arg<IReadOnlyCollection<long>>().Select(id => Version(id, 100 + id)).ToList()));
        skillRepository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<SysAiSkill>>(call
                .Arg<IReadOnlyCollection<long>>().Select(id => Skill(id)).ToList()));

        var first = await catalog.ListEnabledByIdsAsync([11, 12]);
        var second = await catalog.ListEnabledByIdsAsync([12, 11]);

        Assert.Equal(new long[] { 11, 12 }, first.Select(item => item.Id));
        Assert.Equal(new long[] { 12, 11 }, second.Select(item => item.Id));
        // 第二次全部命中缓存：只有首次回源一次
        await versionRepository.Received(1).ListEnabledByIdsAsync(
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 全量目录只包含启用技能最新版本并缓存()
    {
        var cache = Substitute.For<ICacheStore>();
        List<AiPublishedSkill>? stored = null;
        cache.GetAsync<List<AiPublishedSkill>>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => stored);
        cache.SetAsync(Arg.Any<string>(), Arg.Any<List<AiPublishedSkill>>(), Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                stored = call.ArgAt<List<AiPublishedSkill>>(1);
                return Task.CompletedTask;
            });
        var (catalog, versionRepository, skillRepository) = Create(cache);
        versionRepository.ListEnabledLatestAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkillVersion>>([Version(21, 100), Version(22, 101)]));
        skillRepository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SysAiSkill>>([Skill(100), Skill(101)]));

        var first = await catalog.ListEnabledAsync();
        var second = await catalog.ListEnabledAsync();

        Assert.Equal(["skill-100", "skill-101"], first.Select(item => item.Name));
        Assert.Equal(["skill-100", "skill-101"], second.Select(item => item.Name));
        // 只回源技能名一次：第二次进缓存
        await skillRepository.Received(1).GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 失效目录按前缀清理ID分片与全量键()
    {
        var cache = Substitute.For<ICacheStore>();
        var (catalog, _, _) = Create(cache);

        await catalog.InvalidateAsync();

        await cache.Received(1).RemoveByPatternAsync(
            CacheConstants.AiSkillCatalogKey + "*", Arg.Any<CancellationToken>());
    }
}
